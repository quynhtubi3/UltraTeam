#pragma once
#include "network/ice.h"
#include "route_gap.h"
#include <array>
#include <random>

namespace nova::net {
// Compiled only into the separate, attended route diagnostic. One process
// owns one session. Never export session IDs, nonces, SDP or endpoints.
class RouteTrial {
    std::string session_;
    std::array<std::string,3> nonces_;
    int64_t lastSend_=0,acceptedAt_=0,cutAt_=0,firstFrame_=0;
    bool selected_=false,peerReady_=false,complete_=false,recovered_=false;
    bool diagnosticPeer_=false,receivedPong_=false;
    bool hostProbe_=false;
    unsigned stage_=0;
    // Non-secret, independent correlation number for matching the two reports.
    // Never derive this from a device, credential or server-side session ID.
    uint32_t trial_=0;
    void report(const char* status,int64_t elapsed=0)const{
        publishDesktop({{"type","route-trial"},{"step",stage_},{"status",status},{"ms",elapsed},{"trial",trial_}});
    }
    void require(bool valid,const char* status)const{
        if(valid)return;
        report(status);
        throw std::runtime_error("Route diagnostic incomplete");
    }
public:
    unsigned stage()const noexcept{return stage_;}
    void useHostProbe(){
        if(!session_.empty())throw std::logic_error("Trial already started");
        hostProbe_=true;
    }
    void grant(const Json& approved,bool resumed,bool host){
        require(!hostProbe_ || host,"permission");
        require(approved.at("permission")=="view-only" && approved.value("renewable",false) &&
                !approved.value("chatAllowed",false),"permission");
        const auto id=approved.at("sessionId").get<std::string>();
        const auto nonce=approved.at("nonce").get<std::string>();
        require(!id.empty() && !nonce.empty() && !approved.value("relayOnly",false),"policy");
        require(approved.contains("turnTlsServers") && !approved.at("turnTlsServers").empty(),"no-tls");
        if(!resumed){
            require(session_.empty(),"new-session");
            session_=id;
            if(!host)trial_=std::random_device{}()|1u;
        }else{
            require(session_==id && stage_<2 && complete_ && recovered_,"resume");
            require((host && !hostProbe_) || (cutAt_ && route_check::discarded.load()>0),"no-loss");
            ++stage_;
        }
        for(const auto& old:nonces_)require(nonce!=old,"nonce");
        nonces_[stage_]=nonce;
        selected_=peerReady_=complete_=recovered_=diagnosticPeer_=receivedPong_=false;
        lastSend_=acceptedAt_=firstFrame_=0;
        report("negotiating");
    }
    // Each stage has exactly one possible class of relay transport. libjuice
    // advertises UDP candidates for TLS allocations too. A candidate's wire
    // protocol alone is therefore insufficient evidence.
    void restrictIce(rtc::Configuration& cfg,const Json& grant)const{
        require(cfg.iceTransportPolicy!=rtc::TransportPolicy::Relay,"policy");
        auto& servers=cfg.iceServers;
        const auto udp=[](const auto& s){return s.type==rtc::IceServer::Type::Turn &&
                                              s.relayType==rtc::IceServer::RelayType::TurnUdp;};
        require(std::any_of(servers.begin(),servers.end(),udp),"no-udp");
        auto tls=cfg;
        pilotIce(tls,RelayPilot::TlsOnly,grant,stage_!=0);
        require(!tls.iceServers.empty() && std::all_of(tls.iceServers.begin(),tls.iceServers.end(),[](const auto& s){
            return s.type==rtc::IceServer::Type::Turn && s.relayType==rtc::IceServer::RelayType::TurnTls;
        }),"no-tls");
        if(stage_==0){
            std::erase_if(servers,[](const auto& s){return s.type==rtc::IceServer::Type::Turn;});
        }else if(stage_==1){
            std::erase_if(servers,[&](const auto& s){return !udp(s);});
            cfg.iceTransportPolicy=rtc::TransportPolicy::Relay;
        }else cfg=std::move(tls);
    }
    void suspended(bool host,const std::string& cause) {
        require(stage_<2 && complete_ && (host ? cause=="relay-peer-silent" :
                cause=="host-request" && cutAt_>0 && route_check::discarded.load()>0),"unexpected-stop");
        recovered_=true;
        report("detected");
    }
    void observePong(const Json& m){
        receivedPong_=true;
        if(!hostProbe_ && !diagnosticPeer_ && m.contains("routeProbeV1") && m.at("routeProbeV1")==1){
            diagnosticPeer_=true;
            report("peer-tool");
        }
    }
    void receive(const Json& m,bool host){
        require(!hostProbe_,"peer");
        require(m.value("step",99u)==stage_ && m.value("sessionId","")==session_ &&
                m.value("nonce","")==nonces_[stage_] && m.contains("viewer") && m.at("viewer")==host &&
                m.contains("trial") && m.at("trial").is_number_unsigned() &&
                m.at("trial")>0 && m.at("trial")<=UINT32_MAX,"peer");
        if(host && !stage_ && !trial_)trial_=m.at("trial").get<uint32_t>();
        require(trial_!=0 && m.at("trial")==trial_,"peer");
        if(!peerReady_)report("received");
        peerReady_=true;
    }
    template<class Send> void tick(bool host,int64_t now,int64_t connected,int64_t shown,
                                  rtc::Candidate::Type local,rtc::Candidate::Type remote,Send send,
                                  bool sentVideo=false,uint64_t feedback=0){
        using T=rtc::Candidate::Type;
        if(cutAt_ && complete_ && stage_<2 && (!host || hostProbe_)){
            require(now-cutAt_<25000000,"no-detection");
            return;
        }
        if(!host && !firstFrame_ && shown>=connected && shown>0){
            firstFrame_=shown;
            report("presented");
        }
        // Both peers attest their own selected local candidate over the newly
        // authenticated channel. A peer-reflexive remote is not proof by itself.
        const bool pair=local!=T::Unknown && remote!=T::Unknown &&
            (!stage_ ? local!=T::Relayed && remote!=T::Relayed :
                       local==T::Relayed && (hostProbe_ || remote==T::Relayed || remote==T::PeerReflexive));
        if(!pair){
            require(!selected_ && now-connected<4000000,"wrong-route");
            return;
        }
        if(!selected_)report("selected");
        selected_=true;
        if(hostProbe_){
            // A normal Viewer cannot attest D3D presentation. Require fresh
            // RTCP and an authenticated return path on every new peer and
            // report a distinct, explicitly transport-only result.
            if(!complete_){
                require(now-connected<22000000,"no-feedback");
                if(!sentVideo || !feedback || !receivedPong_)return;
                complete_=true;acceptedAt_=now;
                report("rtcp",stage_?(now-cutAt_)/1000:0);
                cutAt_=0;
            }
            if(stage_<2 && now-acceptedAt_>=7000000)interrupt(now);
            return;
        }
        if(!complete_ && now-connected>=22000000){
            if(host && receivedPong_ && !diagnosticPeer_ && !peerReady_)require(false,"no-peer-marker");
            if(!host && !firstFrame_)require(false,"no-frame");
            if(!host && !lastSend_)require(false,"no-channel");
            require(false,"no-proof");
        }
        if(!host && !firstFrame_)return;
        if(host && !peerReady_)return;
        if(!lastSend_ || now-lastSend_>=500000){
            if(!send(Json{{"type","route-check-v1"},{"viewer",!host},{"step",stage_},
                          {"sessionId",session_},{"nonce",nonces_[stage_]},{"trial",trial_}}))return;
            if(!lastSend_)report("sent");
            lastSend_=now;
        }
        if(!complete_ && peerReady_){
            complete_=true;acceptedAt_=now;
            report("verified",!host && stage_ ? (firstFrame_-cutAt_)/1000 : 0);
            cutAt_=0;
        }
        if(!host && complete_ && stage_<2 && now-acceptedAt_>=7000000)interrupt(now);
    }
private:
    void interrupt(int64_t now){
        cutAt_=now;
        report("loss");
        route_check::discarded=0;
        route_check::blocked=true;
    }
};
}
