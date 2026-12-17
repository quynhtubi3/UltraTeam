#pragma once
#include "shared.h"
namespace nova::net {
struct LocalStopReceipt {
    bool sent=false,confirmed=false,confirmationTimedOut=false,connectionClosed=false;
    int64_t confirmationWaitUs=0;
};
// Declare BEFORE input/peer cleanup guards, so those fence and release first
// during stack unwinding. This also runs when media throws Cancelled. A server
// ended message proves server revocation, never OS key-up completion.
template<class Signal> class LocalStopNotice {
    Signal& signal_;std::atomic_bool& stop_;const Json& approval_;const Json& pending_;LocalStopReceipt& receipt_;
public:
    LocalStopNotice(Signal& signal,std::atomic_bool& stop,const Json& approval,const Json& pending,LocalStopReceipt& receipt):signal_(signal),stop_(stop),approval_(approval),pending_(pending),receipt_(receipt){}
    ~LocalStopNotice()noexcept{
        if(!stop_ || receipt_.sent || !signal_.open)return;
        try{
            const auto& grant=pending_.is_null()?approval_:pending_;
            if(!grant.is_object() || !grant.contains("sessionId") || !grant.contains("nonce"))return;
            signal_.send(Json{{"type","disconnect"},{"sessionId",grant.at("sessionId")},{"nonce",grant.at("nonce")}});receipt_.sent=true;
            const auto began=std::chrono::steady_clock::now(),until=began+std::chrono::milliseconds(250);
            for(;;){
                if(std::chrono::steady_clock::now()>=until){receipt_.confirmationTimedOut=true;break;}
                // A complete authenticated ended message can already be queued
                // when the receive thread observes EOF. Drain before checking
                // open, without interpreting EOF itself as confirmation.
                auto message=signal_.messages.pop();
                if(message && message->value("type",std::string{})=="ended" && message->contains("sessionId") && message->at("sessionId")==grant.at("sessionId")){receipt_.confirmed=true;break;}
                if(!message && !signal_.open){receipt_.connectionClosed=true;break;}
                std::this_thread::sleep_for(std::chrono::milliseconds(1));
            }
            receipt_.confirmationWaitUs=std::chrono::duration_cast<std::chrono::microseconds>(std::chrono::steady_clock::now()-began).count();
            publishDesktop({{"type","local-stop"},{"disconnectSent",receipt_.sent},{"serverConfirmed",receipt_.confirmed},{"nativeQpcUs",microseconds()}});
        }catch(...){} // Local input has already been fenced/released independently.
    }
};
}
