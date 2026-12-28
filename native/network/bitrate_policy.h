#pragma once
#include "../profiles.h"
namespace nova::net {
inline uint32_t clampFeedbackBitrate(uint32_t target,uint32_t configuredCeiling) {
    if(configuredCeiling<100000 || configuredCeiling>100000000)throw std::invalid_argument("Invalid bitrate ceiling");
    return std::clamp(target,std::min<uint32_t>(250000,configuredCeiling),configuredCeiling);
}
// Per-peer RTT history. A single spike does not trigger throttling.
class PathPressure {
    double floorMs=0;
    unsigned rising=0;
    int64_t until=0,last=0;
public:
    bool congested(int64_t now)const{return now<until;}
    void observe(double ms,int64_t now){
        if(!(ms>0 && ms<60000) || now<=last)return;
        if(!floorMs || now-last>4000000){floorMs=ms;rising=0;}
        last=now;
        // Track the local route, not a fixed threshold for all countries.
        floorMs=std::min(ms,floorMs+0.5);
        if(ms>floorMs+std::max(45.0,floorMs*0.5)){
            if(++rising>=2){until=now+2500000;rising=2;}
        }else rising=0;
    }
};
// One sample per receiver statistics interval (~1 s). Recovery needs
// three healthy intervals with traffic.
class ReceiverBitrate {
    uint32_t ceiling_,target_;uint64_t received_=0,lost_=0,overflows_=0,aged_=0;unsigned healthy_=0;bool pressure_=false;
public:
    explicit ReceiverBitrate(uint32_t ceiling):ceiling_(ceiling),target_(clampFeedbackBitrate(ceiling,ceiling)){}
    uint32_t target()const{return target_;}
    uint32_t sample(uint64_t received,uint64_t lost,uint64_t overflows,uint64_t aged=0,bool delayed=false,bool decoderFault=false) {
        if(received<received_ || overflows<overflows_ || aged<aged_){
            received_=received;lost_=lost;overflows_=overflows;aged_=aged;healthy_=0;pressure_=false;return target_;
        }
        const auto stale=aged-aged_;aged_=aged;
        const auto packets=received-received_,missing=lost>lost_?lost-lost_:0,overflow=overflows-overflows_;
        received_=received;lost_=lost;overflows_=overflows;
        const long double total=static_cast<long double>(packets)+missing;
        // A single late packet on a sparse desktop or a one-off scheduling
        // hiccup is weak evidence. Require two adjacent intervals for these.
        const bool loss=total>0 && static_cast<long double>(missing)/total>0.02L;
        // Queue pressure caused by decoder recovery is not proof of network loss.
        // Keep responding to actual loss, and let healthy packet flow restore quality.
        const bool pressure=loss || (!decoderFault && (stale || (delayed && packets>=50)));
        const bool reduce=(!decoderFault && (overflow || stale>=2)) ||
                          (loss && (total>=50 || missing>=3)) || (pressure && pressure_);
        pressure_=pressure && !reduce;
        if(reduce) {
            // A higher baseline RTT alone must not collapse image quality.
            auto next=static_cast<uint32_t>(uint64_t(target_)*3/4);
            if(!loss)next=std::max(next,std::min(target_,ceiling_/2));
            healthy_=0;target_=clampFeedbackBitrate(next,ceiling_);
        }else if(packets>0 && !pressure) {
            if(++healthy_>=3){target_=static_cast<uint32_t>(std::min<uint64_t>(ceiling_,uint64_t(target_)+std::max<uint32_t>(250000,target_/8)));healthy_=0;}
        }else healthy_=0;
        return target_;
    }
};
}
