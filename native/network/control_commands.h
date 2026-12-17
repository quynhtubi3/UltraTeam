#pragma once
#include "shared.h"
#include <bcrypt.h>
#include <array>
namespace nova::net {
enum class ControlAction {Request,Grant,Revoke};
inline std::optional<ControlAction> controlAction(const std::string& action){
    if(action=="request")return ControlAction::Request;if(action=="grant")return ControlAction::Grant;if(action=="revoke")return ControlAction::Revoke;return {};
}
struct ControlCommand {uint64_t ownerEpoch;ControlAction action;};
class ControlCommandBridge {
    std::mutex mutex_;uint64_t serial_=0,active_=0;std::deque<ControlCommand> commands_;
public:
    uint64_t enable(){std::lock_guard lock(mutex_);commands_.clear();if(serial_>=INT64_MAX){active_=0;throw std::runtime_error("Control owner epoch exhausted");}return active_=++serial_;}
    void disable(){std::lock_guard lock(mutex_);active_=0;commands_.clear();}
    uint64_t epoch(){std::lock_guard lock(mutex_);return active_;}
    bool submit(uint64_t epoch,ControlAction action){std::lock_guard lock(mutex_);if(!epoch || epoch!=active_ || commands_.size()>=4)return false;commands_.push_back({epoch,action});return true;}
    std::optional<ControlCommand> pop(){std::lock_guard lock(mutex_);if(commands_.empty())return {};auto command=commands_.front();commands_.pop_front();return command;}
};
inline ControlCommandBridge controlCommands;
inline bool controlHex(const std::string& text,size_t size){return text.size()==size && text.find_first_not_of("0123456789abcdefABCDEF")==std::string::npos;}
inline std::string controlIntent(){
    std::array<unsigned char,16> bytes{};
    if(!BCRYPT_SUCCESS(BCryptGenRandom(nullptr,bytes.data(),static_cast<ULONG>(bytes.size()),BCRYPT_USE_SYSTEM_PREFERRED_RNG)))throw std::runtime_error("Control intent randomness unavailable");
    static constexpr char hex[]="0123456789ABCDEF";std::string result;result.reserve(32);for(auto byte:bytes){result+=hex[byte>>4];result+=hex[byte&15];}return result;
}
}
