#pragma once
#include "../common.h"
#include <nlohmann/json.hpp>
#include <deque>
#include <condition_variable>
#include <map>
#include "room_media.h"
namespace nova::net {
using Json=nlohmann::json;
inline int64_t microseconds() { return static_cast<int64_t>(static_cast<long double>(ticks())*1000000.0L/frequency()); }
// Names are diagnostic only: they let an external probe attribute idle CPU to a role.
inline void nameThread(const wchar_t* name){
#ifdef NOVA_WIN7
    (void)name;
#else
    SetThreadDescription(GetCurrentThread(),name);
#endif
}
// A pointer-only duplication update carries no desktop change. When the viewer
// draws its own cursor, encoding that unchanged surface only adds encoder time,
// bandwidth and queue pressure. Never skip a forced frame: recovery and keyframe
// requests must stay satisfied even while the desktop is static.
inline bool skipPointerOnlyFrame(bool localCursor,bool pointerOnly,bool forced,bool haveFrame){
    return localCursor && pointerOnly && !forced && haveFrame;
}
template<class T,size_t Limit> class Queue {
    std::mutex mutex_;std::deque<T> data_;
public:
    bool push(T value) {std::lock_guard lock(mutex_);if(data_.size()>=Limit)return false;data_.push_back(std::move(value));return true;}
    std::optional<T> pop() {std::lock_guard lock(mutex_);if(data_.empty())return {};auto value=std::move(data_.front());data_.pop_front();return value;}
    void clear() {std::lock_guard lock(mutex_);data_.clear();}
    template<class F> void discard(F predicate){std::lock_guard lock(mutex_);std::erase_if(data_,predicate);}
};
struct Decision {std::string session;bool approve;std::string permission;bool chatAllowed=false,renewable=false;};
inline std::function<void(Json)> desktopEvent;
inline void publishDesktop(Json value){if(desktopEvent)desktopEvent(std::move(value));}
struct Ui {
    std::mutex mutex;std::string pendingSession,pendingViewer,displayedSession;
    bool decisionSent=false;
    Queue<Decision,4> decisions;
    Queue<Json,2> displayRequests;
    std::atomic_bool playbackEnabled=false,cameraSelected=false;
    std::atomic<uint64_t> audioRoute{0};
    Queue<Json,8> sessionTools;
    RoomMediaQueue mediaPackets;
    Queue<Json,4> roleInvitations;
    void request(HWND window,const std::string& session,const std::string& viewer,bool renewableAvailable=false,bool passwordAccessAuthorized=false) {
        {std::lock_guard lock(mutex);pendingSession=session;pendingViewer=viewer;decisionSent=false;}
        if(desktopEvent)publishDesktop({{"type","approval-request"},{"sessionId",session},{"viewerId",viewer},{"renewableAvailable",renewableAvailable},{"passwordAccessAuthorized",passwordAccessAuthorized}});
        else PostMessageW(window,WM_APP+2,0,0);
    }
    bool decide(const std::string& session,bool approve,const std::string& permission="view-only",bool chatAllowed=false,bool renewable=false){std::lock_guard lock(mutex);if(session.empty() || session!=pendingSession || decisionSent || (permission!="view-only" && permission!="view-control"))return false;decisionSent=true;return decisions.push({session,approve,permission,approve && chatAllowed,approve && renewable});}
    // The server already verified the 8-digit ID + temporary password for a
    // product Host before it forwards the request. There is no second consent
    // step: request the strongest permission immediately.
    bool autoDecide(const std::string& session,const std::string& permission,bool chatAllowed,bool renewable){std::lock_guard lock(mutex);if(session.empty() || (permission!="view-only" && permission!="view-control"))return false;pendingSession=session;decisionSent=true;return decisions.push({session,true,permission,chatAllowed,renewable});}
    void retryDecision(const std::string& session){std::lock_guard lock(mutex);if(session==pendingSession)decisionSent=false;}
};
inline Ui ui;
inline std::wstring wide(const std::string& value) {
    int count=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,value.data(),static_cast<int>(value.size()),nullptr,0);
    if(!count && !value.empty())throw std::runtime_error("Invalid UTF8");
    std::wstring result(static_cast<size_t>(count),L'\0');MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,value.data(),static_cast<int>(value.size()),result.data(),count);return result;
}
}
