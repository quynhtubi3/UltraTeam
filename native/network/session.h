#pragma once
#include "shared.h"
#include "session_lease.h"
#include "video_startup.h"
#ifdef NOVA_ROUTE_CHECK
#include "route_trial.h"
#endif
namespace nova::net {
// For a resumed stream only. The absolute negotiation deadline still wins
// even if remote candidates keep arriving. The caller must also pass retryIce.
class ResumeIceProgress {
    int64_t checkingSince_=0,firstCheck_=0;
    bool receivedCandidate_=false;
public:
    void candidate() noexcept {receivedCandidate_=true;checkingSince_=0;}
    bool stalled(int64_t now,bool alternate,bool checking,bool gathered) noexcept {
        if(!alternate || !checking || !gathered || !receivedCandidate_){
            firstCheck_=checkingSince_=0;
            return false;
        }
        if(!checkingSince_ || now<checkingSince_)checkingSince_=now;
        // Late trickle candidates can restart the quiet timer but must not
        // indefinitely postpone trying the other signed TURN endpoint.
        if(!firstCheck_ || now<firstCheck_)firstCheck_=now;
        return now-checkingSince_>=12000000 || now-firstCheck_>=18000000;
    }
};
enum class SessionState {Connecting,Authenticating,AwaitingApproval,Negotiating,Streaming,Suspended,Backoff,Terminated};
struct SessionRun {
#ifdef NOVA_ROUTE_CHECK
    RouteTrial routeTrial;
#endif
    std::wstring selectedOutput;
    int64_t lastOutputChange=0;
    SessionLease lease;
    RenewedVideoRetry renewedVideoRetry;
    PresentationRetries presentationRetries;
    uint64_t controlIntentSequence=0;
    Json grant;int64_t deadline=0,lastPresentationUs=0;unsigned attempts=0,connections=0,generation=0;uint64_t delivered=0;
    bool retry=false,revoked=false,cleanRestart=false;unsigned injected=0;
    SessionState state=SessionState::Connecting;
    int64_t recoveryUntil=0;
    bool streamEstablished=false;
    unsigned iceRetries=0;
    // Count actual ICE builds, not signaling retries. Keep unrelated sessions
    // and in-place lease renewals out of the route selection state.
    unsigned resumeRoutes=0;
    bool preferRelayOnce=false;
    bool retryIce(int64_t now){
        // A new ICE attempt must share the original recovery and lease deadlines.
        if(!streamEstablished || revoked || !grant.is_object() || iceRetries>=2 ||
           now>=recoveryUntil || now>=lease.until() || (deadline && now>=deadline))return false;
        ++iceRetries;
        return true;
    }
    bool canRetryRegistration(bool stayOnline) const {
        return !revoked && (stayOnline || !grant.is_null());
    }
    bool heartbeatExpired(int64_t ageUs,bool idleListener) const {
        // Only an empty listener can tolerate jitter without a media/input grant.
        return ageUs>(idleListener && grant.is_null() && !revoked ? 12000000 : 3000000);
    }
    unsigned backoff(int64_t now,unsigned worker=0){
        if(revoked)throw std::runtime_error("Reconnect stopped: authorization revoked");
        if(grant.is_null() && attempts>=6)throw std::runtime_error("Registration retry budget exhausted");
        if(!grant.is_null() && !recoveryUntil){
            recoveryUntil=std::min<int64_t>(now+90000000,lease.until());
            if(deadline)recoveryUntil=std::min(recoveryUntil,deadline);
        }
        unsigned delay=250u<<std::min(attempts,4u);
        // Spread retries across per-session workers without extending the deadline.
        if(worker && streamEstablished && !grant.is_null()){
            auto mix=(worker ^ (attempts*0x9e3779b9u))*2654435761u;
            delay=delay*3/4+(mix>>16)%(delay/4+1);
        }
        ++attempts;
        if(recoveryUntil){
            if(now>=recoveryUntil)throw std::runtime_error("Reconnect window expired");
            delay=static_cast<unsigned>(std::min<int64_t>(delay,(recoveryUntil-now+999)/1000));
        }
        return delay;
    }
    void transition(SessionState next){static const char* names[]{"Connecting","Authenticating","AwaitingApproval","Negotiating","Streaming","Suspended","Backoff","Terminated"};state=next;std::cout<<"SESSION_STATE "<<names[static_cast<unsigned>(next)]<<'\n';publishDesktop({{"type","state"},{"state",names[static_cast<unsigned>(next)]},{"nativeQpcUs",microseconds()}});}
    void terminate(){if(revoked)return;retry=false;revoked=true;grant=Json{};transition(SessionState::Terminated);}
};
}
