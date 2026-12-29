#pragma once
#include <algorithm>
#include <cstdint>
#include <limits>
#include <stdexcept>
namespace nova::net {
inline bool hostConsentAllows(bool approved,bool control,bool chat,bool renewable,bool grantedControl,bool grantedChat,bool grantedRenewable){
    return approved && (!grantedControl || control) && (!grantedChat || chat) && (!grantedRenewable || renewable);
}
// Monotonic authorization, independent of run-duration and media buffering.
// A server-confirmation request timestamp gives a conservative lease bound.
class SessionLease {
    bool initialized_=false,renewable_=false;uint64_t generation_=0;
    int64_t until_=0,renewAt_=0;
public:
    bool renewable()const{return renewable_;}
    uint64_t generation()const{return generation_;}
    int64_t until()const{return until_;}
    bool renewDue(int64_t now)const{return initialized_ && renewable_ && now>=renewAt_ && now<until_;}
    int64_t accept(bool renewable,uint64_t generation,bool resumed,int64_t requestUs,int64_t now,int64_t validMs){
        if(validMs<=0 || validMs>18000000 || requestUs<0 || now<requestUs || requestUs>std::numeric_limits<int64_t>::max()-validMs*1000)
            throw std::runtime_error("Invalid lease duration/clock");
        auto next=requestUs+validMs*1000;
        const bool sameGeneration=initialized_ && generation==generation_;
        if(initialized_){
            if(!resumed || now>=until_ || renewable!=renewable_)throw std::runtime_error("Expired or changed lease mode");
            if(sameGeneration)next=std::min(next,until_);
            else if(!renewable_ || generation_==std::numeric_limits<uint64_t>::max() || generation!=generation_+1)
                throw std::runtime_error("Lease generation rejected");
        }else if(generation!=0 || resumed)throw std::runtime_error("Initial lease generation rejected");
        if(next<=now)throw std::runtime_error("Lease expired before confirmation");
        initialized_=true;renewable_=renewable;generation_=generation;until_=next;
        // A resume confirms the remainder, not a new lease. Reapplying the
        // final-third rule to that remainder can push renewal past the
        // server's in-place proof window and immediately force another ICE run.
        const auto scheduled=until_-std::min<int64_t>(30000000,std::max<int64_t>(1000000,validMs*1000/3-2000000));
        renewAt_=sameGeneration?std::min(renewAt_,scheduled):scheduled;
        return until_;
    }
};
}
