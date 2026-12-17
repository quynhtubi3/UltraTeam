#pragma once
#include "shared.h"
#include <limits>
namespace nova::net {
// Per-peer wire authority. Separate from owner IPC inputEpoch/focusEpoch and
// RemoteInput's local callback generation. Never log or export token contents.
class InputControlScope {
    mutable std::mutex mutex_;
    bool initialized_=false,negotiated_=false;
    uint64_t epoch_=0;std::string token_;
    static bool valid(const std::string& token){return token.size()==64 && token.find_first_not_of("0123456789abcdefABCDEF")==std::string::npos;}
    static bool equal(const std::string& a,const std::string& b){
        if(a.size()!=64 || b.size()!=64)return false;
        unsigned difference=0;for(size_t i=0;i<64;++i)difference|=static_cast<unsigned char>(a[i])^static_cast<unsigned char>(b[i]);return difference==0;
    }
public:
    void initialize(bool negotiated,const std::string& token,uint64_t epoch,bool control){
        std::lock_guard lock(mutex_);
        if(initialized_ || epoch>INT64_MAX || (negotiated && (control?!valid(token):!token.empty())) || (!negotiated && !token.empty()))throw std::runtime_error("Initial wire control scope rejected");
        initialized_=true;negotiated_=negotiated;epoch_=epoch;token_=token;
    }
    bool negotiated()const{std::lock_guard lock(mutex_);return initialized_ && negotiated_;}
    uint64_t epoch()const{std::lock_guard lock(mutex_);return epoch_;}
    bool disable(){std::lock_guard lock(mutex_);if(!initialized_ || !negotiated_)return false;token_.clear();return true;}
    bool revoke(uint64_t epoch){std::lock_guard lock(mutex_);
        if(!initialized_ || !negotiated_ || !epoch || epoch>INT64_MAX || epoch<epoch_)return false;
        epoch_=epoch;token_.clear();return true;
    }
    void commit(const std::string& token,uint64_t epoch){std::lock_guard lock(mutex_);
        if(!initialized_ || !negotiated_ || !valid(token) || epoch<=epoch_ || epoch>INT64_MAX)throw std::runtime_error("Live wire control grant rejected");
        epoch_=epoch;token_=token;
    }
    bool accepts(const Json& packet)const{std::lock_guard lock(mutex_);
        if(!initialized_)return false;if(!negotiated_)return true;
        auto token=packet.find("controlToken"),epoch=packet.find("controlEpoch");
        return !token_.empty() && token!=packet.end() && token->is_string() && epoch!=packet.end() && epoch->is_number_unsigned() &&
            epoch->get<uint64_t>()==epoch_ && equal(token_,token->get_ref<const std::string&>());
    }
    bool stamp(Json& packet)const{std::lock_guard lock(mutex_);
        if(!initialized_)return false;if(!negotiated_)return true;if(token_.empty())return false;
        packet["controlToken"]=token_;packet["controlEpoch"]=epoch_;return true;
    }
};
}
