#pragma once
#include "../profiles.h"
namespace nova::net {
inline uint32_t clampFeedbackBitrate(uint32_t target,uint32_t configuredCeiling) {
    if(configuredCeiling<100000 || configuredCeiling>100000000)throw std::invalid_argument("Invalid bitrate ceiling");
    return std::clamp(target,std::min<uint32_t>(250000,configuredCeiling),configuredCeiling);
}
// One sample per receiver statistics interval (~1 s), not a GCC/TWCC estimator.
// Only recent loss/overflow affects the next target; historic totals never latch
// a permanent quality reduction. Recovery needs three intervals with traffic.
class ReceiverBitrate {
    uint32_t ceiling_,target_;uint64_t received_=0,lost_=0,overflows_=0,aged_=0;unsigned healthy_=0;bool pressure_=false;
public:
    explicit ReceiverBitrate(uint32_t ceiling):ceiling_(ceiling),target_(clampFeedbackBitrate(ceiling,ceiling)){}
    uint32_t target()const{return target_;}
    uint32_t sample(uint64_t received,uint64_t lost,uint64_t overflows,uint64_t aged=0) {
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
        const bool pressure=stale || loss;
        const bool reduce=overflow || (loss && (total>=50 || missing>=3)) ||
                          stale>=2 || (pressure && pressure_);
        pressure_=pressure && !reduce;
        if(reduce) {
            healthy_=0;target_=clampFeedbackBitrate(static_cast<uint32_t>(uint64_t(target_)*3/4),ceiling_);
        }else if(packets>0 && !pressure) {
            if(++healthy_>=3){target_=static_cast<uint32_t>(std::min<uint64_t>(ceiling_,uint64_t(target_)+std::max<uint32_t>(250000,target_/8)));healthy_=0;}
        }else healthy_=0;
        return target_;
    }
};
}
