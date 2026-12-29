#pragma once
#include "shared.h"
#include <winhttp.h>
#include <memory>
namespace nova::net {
class ResourceAudit;
struct AsyncHttpState;
class Signaling {
#ifdef NOVA_WIN7
    HANDLE stream_=INVALID_HANDLE_VALUE;
    HANDLE cancel_=nullptr;
    std::thread reader_;
    std::mutex sendMutex_;
    std::atomic_bool stopping_=false;
    void transfer(void* payload,DWORD bytes,bool write,DWORD timeout);
    void finish() noexcept;
#else
    HINTERNET session_=nullptr,connection_=nullptr,request_=nullptr,socket_=nullptr;
    std::thread reader_;std::mutex sendMutex_;std::atomic_bool stopping_=false;ResourceAudit* audit_=nullptr;
    std::mutex apiMutex_;std::shared_ptr<AsyncHttpState> requestIo_,socketIo_;
    std::atomic<int64_t> interruptUs_=0;bool host_=false;int hostSlot_=-1;
#endif
public:
#ifdef NOVA_WIN7
    static void bindOwner(const std::wstring& pipe,DWORD pid);
#endif
    std::atomic_bool open=false;
    std::atomic<int64_t> lastHeartbeatUs=0;
    std::atomic<DWORD> receiveError=0;std::atomic<USHORT> remoteCloseStatus=0;
    Queue<Json,64> messages;
    explicit Signaling(const Json& config,ResourceAudit* audit=nullptr,const Json* proof=nullptr);
    ~Signaling();
    void send(const Json& message);
    void interrupt();
};
}
