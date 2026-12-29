#include "network/signaling.h"
#include "network/registration.h"
#include "network/pipe_io.h"

// Windows 7 has no WinHTTP WebSocket API. The authenticated WPF owner
// opens a fresh, pinned wss connection per instance, including lease proofs.
namespace nova::net {
namespace {
std::wstring path;
DWORD owner=0;
constexpr DWORD Max=65536;
}
void Signaling::bindOwner(const std::wstring& name,DWORD pid) {
    if(!pid || !path.empty() || name.size()!=43 || name.rfind(L"ThreeTView-",0)!=0 ||
       name.find_first_not_of(L"0123456789abcdef",11)!=std::wstring::npos)
        throw std::runtime_error("Invalid signaling owner");
    owner=pid;
    path=L"\\\\.\\pipe\\"+name+L"-wss";
}
void Signaling::transfer(void* payload,DWORD bytes,bool write,DWORD timeout) {
    const auto start=GetTickCount64();
    while(bytes && !stopping_){
        OVERLAPPED op{};
        op.hEvent=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        if(!op.hEvent)throw PipeIoError(GetLastError());
        struct Guard{HANDLE h;~Guard(){CloseHandle(h);}} guard{op.hEvent};
        DWORD count=0;
        BOOL ok=write?WriteFile(stream_,payload,bytes,&count,&op):ReadFile(stream_,payload,bytes,&count,&op);
        if(!ok){
            auto err=GetLastError();
            if(err!=ERROR_IO_PENDING)throw PipeIoError(err);
            const auto elapsed=GetTickCount64()-start;
            DWORD wait=timeout==INFINITE ? INFINITE : elapsed>=timeout ? 0 : timeout-static_cast<DWORD>(elapsed);
            HANDLE handles[]={op.hEvent,cancel_};
            auto result=WaitForMultipleObjects(2,handles,FALSE,wait);
            count=completePipeIo(stream_,op,result,write,false).bytes;
        }
        if(!count || count>bytes)throw PipeIoError(ERROR_BROKEN_PIPE);
        payload=static_cast<BYTE*>(payload)+count;
        bytes-=count;
    }
    if(bytes || stopping_)throw PipeIoError(ERROR_OPERATION_ABORTED);
}

Signaling::Signaling(const Json& config,ResourceAudit*,const Json* proof) {
    try{
        if(path.empty() || !owner || config.at("url").get<std::string>().rfind("wss://",0)!=0)
            throw std::runtime_error("Authenticated owner required");
        cancel_=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        if(!cancel_)throw PipeIoError(GetLastError());
        for(int i=0;i<50;++i){
            stream_=CreateFileW(path.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,
                FILE_FLAG_OVERLAPPED|SECURITY_SQOS_PRESENT|SECURITY_IDENTIFICATION,nullptr);
            if(stream_!=INVALID_HANDLE_VALUE)break;
            const auto error=GetLastError();
            if(error!=ERROR_PIPE_BUSY && error!=ERROR_FILE_NOT_FOUND)throw PipeIoError(error);
            Sleep(20);
        }
        ULONG other=0;
        if(stream_==INVALID_HANDLE_VALUE || !GetNamedPipeServerProcessId(stream_,&other) || owner!=other)
            throw std::runtime_error("Signaling pipe owner mismatch");
        DWORD ready=0;
        transfer(&ready,sizeof(ready),false,15000);
        if(ready!=0x374B534F)throw std::runtime_error("WSS upgrade failed");
        open=true;lastHeartbeatUs=microseconds();
        reader_=std::thread([this]{
            try {
                while(!stopping_){
                    DWORD length=0;
                    transfer(&length,4,false,INFINITE);
                    if(!length || length>Max)throw PipeIoError(ERROR_INVALID_DATA);
                    std::string text(length,0);
                    transfer(text.data(),length,false,5000);
                    auto value=Json::parse(text);
                    if(!value.is_object())throw PipeIoError(ERROR_INVALID_DATA);
                    if(value.value("type",std::string{})=="heartbeat")lastHeartbeatUs=microseconds();
                    else if(!messages.push(std::move(value)))throw PipeIoError(ERROR_BUFFER_OVERFLOW);
                }
            }catch(const PipeIoError& ex){if(!stopping_)receiveError=ex.code;}
             catch(...){receiveError=ERROR_INVALID_DATA;}
            interrupt();
        });
        send(registrationMessage(config,proof));
    }catch(...){finish();throw;}
}
void Signaling::send(const Json& message){
    auto text=message.dump();
    if(text.empty() || text.size()>Max)throw std::runtime_error("Signaling size limit");
    const std::lock_guard lock(sendMutex_);
    if(!open || stopping_)throw std::runtime_error("Signaling closed");
    DWORD size=static_cast<DWORD>(text.size());
    try{transfer(&size,4,true,5000);transfer(text.data(),size,true,5000);}
    catch(...){interrupt();throw;}
}
void Signaling::interrupt(){
    stopping_=true;open=false;
    if(cancel_)SetEvent(cancel_);
}
void Signaling::finish() noexcept{
    interrupt();
    if(reader_.joinable())reader_.join();
    const std::lock_guard lock(sendMutex_);
    if(stream_!=INVALID_HANDLE_VALUE)CloseHandle(stream_);
    if(cancel_)CloseHandle(cancel_);
}
Signaling::~Signaling(){finish();}
}
