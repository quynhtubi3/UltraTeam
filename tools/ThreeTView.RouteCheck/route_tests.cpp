#include "route_trial.h"
#include <iostream>
using namespace nova::net;
namespace {
void check(bool ok){if(!ok)throw std::runtime_error("route check failed");}
template<class F> void rejected(F tryIt){
    try{tryIt();}catch(const std::runtime_error&){return;}
    throw std::runtime_error("accepted invalid proof");
}
Json grant(unsigned step){
    auto turn=[](const char* url){return Json{{"url",url},{"username","test"},{"password","fixture"}};};
    return Json{{"permission","view-only"},{"renewable",true},{"sessionId","testid"},
        {"nonce","n"+std::to_string(step)},{"iceServers",Json::array({"stun:example.invalid",turn("turn:example.invalid:3478")})},
        {"turnTlsServers",Json::array({turn("turns:turn.cloudflare.com:443?transport=tcp")})}};
}
void routes(){
    unsigned verified=0;
    desktopEvent=[&](Json report){
        check(report.size()==5 && !report.contains("nonce") && !report.contains("sessionId"));
        if(report.at("status")=="verified"){
            check(report.at("trial")!=0 && report.at("step")==verified/2);
            ++verified;
        }
    };
    for(auto key:{"renewable","relayOnly","permission","turnTlsServers","chatAllowed"}){
        auto invalid=grant(0);
        invalid[key]=true;
        if(std::string(key)=="turnTlsServers")invalid.erase(key);
        if(std::string(key)=="renewable")invalid[key]=false;
        rejected([&]{RouteTrial{}.grant(invalid,false,false);});
    }
    RouteTrial a,b;
    using T=rtc::Candidate::Type;
    for(unsigned i=0;i<3;++i){
        auto g=grant(i);
        if(i){
            for(auto key:{"sessionId","nonce"}){
                auto replay=g;
                replay[key]=std::string(key)=="nonce"?"n0":"unrelated";
                rejected([&]{auto tmp=a;tmp.grant(replay,true,false);});
            }
        }
        a.grant(g,i!=0,false);b.grant(g,i!=0,true);
        rejected([&]{auto tmp=a;tmp.grant(g,false,false);});
        rejected([&]{auto tmp=a;tmp.grant(grant(i+1),true,false);});
        rtc::Configuration cfg;
        rejected([&]{a.restrictIce(cfg,g);});
        cfg.iceServers=configuredIceServers(g);
        a.restrictIce(cfg,g);
        check(cfg.iceServers.size()==1 && (cfg.iceTransportPolicy==rtc::TransportPolicy::Relay)==(i>0));
        const auto& selected=cfg.iceServers.front();
        check(!i ? selected.type==rtc::IceServer::Type::Stun :
            selected.type==rtc::IceServer::Type::Turn && selected.relayType==(i==1?
                rtc::IceServer::RelayType::TurnUdp:rtc::IceServer::RelayType::TurnTls));
        const auto t=1000000LL+20000000LL*i;
        const auto pair=i?T::Relayed:T::Host;
        const auto other=i?T::Host:T::Relayed;
        Json request,reply;
        auto sendA=[&](Json m){request=m;return true;};
        auto sendB=[&](Json m){reply=m;return true;};
        rejected([&]{auto tmp=a;tmp.tick(false,t+5000000,t,t+1,other,other,sendA);});
        a.tick(false,t,t,t-1,pair,pair,sendA);
        b.tick(true,t,t,0,pair,pair,sendB);
        check(request.is_null() && reply.is_null() && verified==2*i);
        a.tick(false,t+2,t,t+1,pair,pair,sendA);
        b.receive(request,true);
        b.tick(true,t+3,t,0,pair,pair,sendB);
        for(auto key:{"sessionId","nonce","trial","step","viewer"}){
            auto stale=reply;stale.erase(key);
            rejected([&]{auto tmp=a;tmp.receive(stale,false);});
        }
        a.receive(reply,false);
        a.tick(false,t+4,t,t+1,pair,pair,sendA);
        check(verified==2*i+2);
        a.tick(false,t+8000000,t,t+1,pair,pair,sendA);
        if(i==2){check(!route_check::blocked);break;}
        check(route_check::blocked);
        rejected([&]{auto tmp=a;tmp.suspended(false,"host-request");});
        check(route_check::discard());
        rejected([&]{auto tmp=a;tmp.suspended(false,"host-signal-lost");});
        a.suspended(false,"host-request");b.suspended(true,"relay-peer-silent");
        route_check::blocked=false;
    }
    desktopEvent=nullptr;
    std::cout<<"SESSION_PROOFS_OK stages=3 peers=2\n";
}
template<class F> void waitFor(F ready){
    for(int i=0;i<1000;++i){
        if(ready())return;
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    throw std::runtime_error("local peer timeout");
}
void hostRoutes(){
    RouteTrial b;
    b.useHostProbe();
    unsigned paths=0;
    desktopEvent=[&](Json report){
        check(report.at("status")!="verified");
        if(report.at("status")=="rtcp")++paths;
    };
    using T=rtc::Candidate::Type;
    rejected([&]{auto tmp=b;tmp.grant(grant(0),false,false);});
    for(unsigned i=0;i<3;++i){
        b.grant(grant(i),i!=0,true);
        const auto t=1000000LL+20000000LL*i;
        auto step=[&](int delta,bool video,unsigned rr){
            b.tick(true,t+delta,t,0,i?T::Relayed:T::Host,T::Host,[](const Json&){return false;},video,rr);
        };
        step(1,true,1);check(paths==i);
        b.observePong(Json::object());
        step(2,false,1);step(3,true,0);check(paths==i);
        step(4,true,1);check(paths==i+1);
        step(8000000,true,1);
        if(i==2){check(!route_check::blocked);break;}
        check(route_check::blocked && route_check::discard());
        b.suspended(true,"relay-peer-silent");
        route_check::blocked=false;
    }
    desktopEvent=nullptr;
    std::cout<<"HOST_TRANSPORT_ONLY_OK stages=3 presentation_claims=0\n";
}
void localIce(){
    // Two local peers, no STUN/TURN, signaling service, screen or input.
    rtc::Configuration cfg;cfg.disableAutoNegotiation=true;
    rtc::PeerConnection left(cfg),right(cfg);
    rtc::DataChannelInit ch;ch.negotiated=true;ch.id=0;
    auto a=left.createDataChannel("nova.telemetry",ch),b=right.createDataChannel("nova.telemetry",ch);
    auto count=std::make_shared<std::atomic<unsigned>>(0);
    auto reply=std::make_shared<std::atomic<bool>>(false);
    auto request=std::make_shared<std::atomic<bool>>(false);
    auto leftMessage=std::make_shared<std::string>(),rightMessage=std::make_shared<std::string>();
    b->onMessage(nullptr,[count,request,rightMessage](rtc::string s){
        if(s=="ping")++*count;
        else{*rightMessage=s;request->store(true);}
    });
    a->onMessage(nullptr,[reply,leftMessage](rtc::string s){*leftMessage=s;reply->store(true);});
    left.setLocalDescription(rtc::Description::Type::Offer);
    waitFor([&]{return left.gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    right.setRemoteDescription(*left.localDescription());
    right.setLocalDescription(rtc::Description::Type::Answer);
    waitFor([&]{return right.gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    left.setRemoteDescription(*right.localDescription());
    waitFor([&]{return a->isOpen() && b->isOpen();});
    RouteTrial viewer,host;
    viewer.grant(grant(0),false,false);host.grant(grant(0),false,true);
    unsigned proofs=0;
    desktopEvent=[&](Json j){if(j.at("status")=="verified")++proofs;};
    rtc::Candidate here,there;
    const auto t=microseconds();
    check(left.getSelectedCandidatePair(&here,&there));
    viewer.tick(false,t+1,t,t+1,here.type(),there.type(),[&](Json m){a->send(m.dump());return true;});
    waitFor([&]{return request->load();});
    host.receive(Json::parse(*rightMessage),true);
    check(right.getSelectedCandidatePair(&here,&there));
    host.tick(true,microseconds(),t,0,here.type(),there.type(),[&](Json m){b->send(m.dump());return true;});
    waitFor([&]{return reply->load();});
    viewer.receive(Json::parse(*leftMessage),false);
    viewer.tick(false,microseconds(),t,t+1,here.type(),there.type(),[](Json){return true;});
    check(proofs==2);
    desktopEvent=nullptr;
    std::cout<<"LOCAL_DIAGNOSTIC_WIRE_OK peers=2 simulated_frame=1\n";
    a->send("ping");waitFor([&]{return *count==1;});
    route_check::discarded=0;route_check::blocked=true;
    a->send("ping");waitFor([]{return route_check::discarded.load()>0;});
    std::this_thread::sleep_for(std::chrono::milliseconds(400));
    check(*count==1);
    route_check::blocked=false;
    waitFor([&]{return *count==2;});
    a->close();b->close();left.close();right.close();
    std::cout<<"LOCAL_ICE_GAP_OK delivered=1 blocked=1 recovered=1\n";
}
}
int main(){
    try{routes();hostRoutes();localIce();return 0;}
    catch(...){std::cerr<<"ROUTE_CHECK_TEST_FAILURE\n";return 1;}
}
