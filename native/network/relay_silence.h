#pragma once
#include "shared.h"
#include <rtc/rtc.hpp>
namespace nova::net {
// Observe authenticated receiver reports without changing the media chain.
// These are liveness evidence only, never input or lease authorization.
class ReceiverReports final:public rtc::MediaHandler {
public:
    std::atomic<uint64_t> count{0};
    void incoming(rtc::message_vector& messages,const rtc::message_callback&) override {
        for(const auto& m:messages) {
            if(!m || m->type!=rtc::Message::Control || m->size()<8)continue;
            auto p=reinterpret_cast<const unsigned char*>(m->data());
            const size_t length=4u*(1u+256u*p[2]+p[3]);
            if((p[0]>>6)==2 && p[1]==201 && length>=8u+24u*(p[0]&31u) && length<=m->size())
                ++count;
        }
    }
};
// Sample the authenticated SCTP receive counter at the existing Host ping
// cadence. A local stall, a blocked send or any inbound data resets evidence.
class RelaySilence {
    int64_t since=0,last=0;
    size_t received=0;
    uint64_t reports=0;
    unsigned probes=0,healthy=0,fastReplies=0;
    bool promptReply=false,nearReply=false;
    unsigned nearStreak=0;
    int64_t lastReport=0;
    // Freeze the evidence at the last inbound sample. A silent interval
    // cannot make a route healthier. Only consecutive samples qualify.
    unsigned requiredSeconds=8;
public:
    struct Evidence {
        unsigned required,consecutiveReplies,nearReplies;
        int64_t silentUs;
    };
    Evidence evidence()const noexcept{
        return {requiredSeconds,fastReplies,nearStreak,last>since?last-since:0};
    }
    // Use only local send/receive times for the matching outstanding ping.
    // Unrelated data and a stale RTT cannot qualify a connection for 2s/3s.
    void pong(int64_t echoed,int64_t arrived) {
        if(last && echoed==last && arrived>=last && arrived-last<=150000){
            promptReply=true;
            nearReply=arrived-last<=40000;
        }
    }
    bool missed(int64_t now,size_t bytes,bool sent,uint64_t feedback=0,bool lowLatency=false) {
        const bool reset=!sent || !last || now<=last || now-last>2000000;
        const bool timely=last && now>last && now-last>=900000 && now-last<=1250000;
        if(reset || !lowLatency){healthy=fastReplies=0;lastReport=0;requiredSeconds=8;}
        if(!timely){fastReplies=0;if(requiredSeconds<=3)requiredSeconds=4;}
        if(sent && lowLatency && feedback>reports)lastReport=now;
        if(reset || bytes!=received || feedback!=reports) {
            // Accelerate only after sustained bidirectional progress. Either
            // kind of incoming traffic still vetoes a loss decision.
            if(!reset && probes==1 && lowLatency && bytes>received && feedback>=reports && lastReport && now-lastReport<=2000000)
                healthy=std::min(healthy+1,3u);
            else healthy=0;
            fastReplies=healthy && timely && promptReply ? std::min(fastReplies+1,10u) : 0u;
            // Fast local routes still require fresh RTCP and matching replies.
            nearStreak=healthy && timely && nearReply && feedback>reports ?
                std::min(nearStreak+1,4u) : 0u;
            // Four consecutive <=40 ms replies with new RTCP on every tick
            // qualify for the existing 2 s floor even on a young route.
            if(nearStreak==4 || (fastReplies==10 && now-lastReport<=1250000))requiredSeconds=2;
            else if(fastReplies>=8)requiredSeconds=3;
            else requiredSeconds=healthy==3 ? 4u : healthy==2 ? 6u : 8u;
            since=now;
            probes=0;
        }
        promptReply=nearReply=false;
        reports=feedback;
        received=bytes;
        last=sent?now:0;
        if(!sent)return false;
        ++probes;
        return probes>requiredSeconds && now-since>=int64_t(requiredSeconds)*1000000;
    }
};
// A suspension is never a new grant. Ignore unconfirmed routes and
// transitions in which suspending could interrupt a lease or role exchange.
inline bool canProbeRelay(bool relay,bool renewable,bool transition,double rtt) {
    return relay && renewable && !transition && std::isfinite(rtt) && rtt>=0;
}
}
