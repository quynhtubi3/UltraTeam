#pragma once
#include "shared.h"
#include "input.h"
#include "chat.h"
#include "file_transfer.h"
#include "pipe_io.h"
#include "control_commands.h"
namespace nova::net {
// Local IPC only. No arbitrary commands, frames, file operations or input injection.
class DesktopPipe {
    static constexpr int Version=3; // Required focus fencing; reject pre-M2 owners.
    HANDLE pipe_=INVALID_HANDLE_VALUE;
    std::atomic_bool& stop_;
    std::atomic_bool closing_=false;
    std::atomic_int failureReason_=0;
    std::thread reader_,writer_;
    std::mutex mutex_;std::condition_variable wake_;std::deque<Json> outbound_;bool inflight_=false;
    bool transfer(void* data,DWORD length,bool writing,DWORD timeout) {
        DWORD done=0;
        while(done<length && !closing_) {
            OVERLAPPED operation{};operation.hEvent=CreateEventW(nullptr,TRUE,FALSE,nullptr);
            if(!operation.hEvent)throw std::runtime_error("IPC event unavailable");
            DWORD count=0;BOOL ok=writing?WriteFile(pipe_,static_cast<BYTE*>(data)+done,length-done,&count,&operation):ReadFile(pipe_,static_cast<BYTE*>(data)+done,length-done,&count,&operation);
            if(!ok && GetLastError()==ERROR_IO_PENDING) {
                auto result=WaitForSingleObject(operation.hEvent,timeout);
                try{auto completed=completePipeIo(pipe_,operation,result,writing,done==0);if(completed.idle){CloseHandle(operation.hEvent);return false;}count=completed.bytes;ok=TRUE;}
                catch(...){CloseHandle(operation.hEvent);throw;}
            }
            CloseHandle(operation.hEvent);
            if(!ok || !count)throw PipeIoError(ok?ERROR_BROKEN_PIPE:GetLastError());done+=count;
        }
        return done==length;
    }
    std::optional<Json> read(DWORD timeout) {
        uint32_t length=0;if(!transfer(&length,sizeof(length),false,timeout))return {};
        if(!length || length>16384)throw std::runtime_error("IPC message size rejected");
        std::string bytes(length,'\0');if(!transfer(bytes.data(),length,false,3000))throw std::runtime_error("IPC body incomplete");
        Json value;try{value=Json::parse(bytes,[](int depth,Json::parse_event_t,Json&){if(depth>16)throw std::runtime_error("IPC nesting rejected");return true;});}catch(...){throw std::runtime_error("IPC JSON rejected (content omitted)");}
        if(!value.is_object() || value.value("v",0)!=Version)throw std::runtime_error("IPC version rejected");return value;
    }
    void write(const Json& value) {
        auto bytes=value.dump();if(bytes.empty() || bytes.size()>16384)throw std::runtime_error("IPC output size rejected");
        auto length=static_cast<uint32_t>(bytes.size());
        if(!transfer(&length,sizeof(length),true,3000) || !transfer(bytes.data(),length,true,3000))throw std::runtime_error("IPC write incomplete");
    }
public:
    DesktopPipe(const std::wstring& name,DWORD owner,std::atomic_bool& stop):stop_(stop) {
        if(name.empty() || name.size()>100 || name.find_first_not_of(L"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-")!=std::wstring::npos)throw std::runtime_error("Invalid desktop pipe name");
        pipe_=CreateFileW((L"\\\\.\\pipe\\"+name).c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,FILE_FLAG_OVERLAPPED|SECURITY_SQOS_PRESENT|SECURITY_IDENTIFICATION,nullptr);
        if(pipe_==INVALID_HANDLE_VALUE)throw std::runtime_error("Cannot open desktop control pipe");
        ULONG server=0;if(!GetNamedPipeServerProcessId(pipe_,&server) || server!=owner){CloseHandle(pipe_);pipe_=INVALID_HANDLE_VALUE;throw std::runtime_error("Desktop pipe owner mismatch");}
    }
    ~DesktopPipe(){closing_=true;wake_.notify_all();if(pipe_!=INVALID_HANDLE_VALUE)CancelIoEx(pipe_,nullptr);if(reader_.joinable())reader_.join();if(writer_.joinable())writer_.join();if(pipe_!=INVALID_HANDLE_VALUE)CloseHandle(pipe_);}
    Json initialize() {auto value=read(10000);if(!value || value->value("type",std::string{})!="initialize" || !value->at("config").is_object())throw std::runtime_error("Desktop initialization rejected");return value->at("config");}
    void publish(Json event) {
        event["v"]=Version;std::lock_guard lock(mutex_);
        if(event.value("type","")=="camera-frame"){
            const auto packet=event.find("packet");
            const bool voice=packet!=event.end() && packet->is_string() &&
                RoomMediaQueue::speaker(packet->get_ref<const std::string&>())>=0;
            const bool stopVoice=voice && packet->get_ref<const std::string&>().size()<=5;
            if(outbound_.size()>=(stopVoice?24u:voice?12u:3u))return;
        }
        if(closing_)return;if(outbound_.size()>=64){failureReason_=103;stop_=true;return;}outbound_.push_back(std::move(event));wake_.notify_one();
    }
    // A malformed or outdated owner command is a UI race, not pipe corruption.
    // Reporting it keeps the session (video/chat/file) alive; only framing
    // errors from read()/write() remain fatal because the stream is unusable.
    void reject(const char* reason){publish({{"type","ipc-rejected"},{"reason",reason}});}
    int failureReason()const{return failureReason_.load();}
    void flush(){std::unique_lock lock(mutex_);wake_.wait_for(lock,std::chrono::milliseconds(500),[&]{return outbound_.empty()&&!inflight_;});}
    void start(HWND window) {
        reader_=std::thread([this,window]{nameThread(L"desktop-pipe-read");try{while(!closing_ && !stop_){auto value=read(500);if(!value)continue;auto type=value->value("type",std::string{});
            if(type=="disconnect"){publish({{"type","session-ended"},{"reason","local-disconnect"}});stop_=true;break;}
            if(type=="select-display"){
                if(!value->contains("index") || !value->at("index").is_number_unsigned() ||
                   value->at("index").get<uint64_t>()>=32 || !value->contains("displayEpoch") ||
                   !value->at("displayEpoch").is_number_unsigned() || !ui.displayRequests.push(std::move(*value)))
                    reject("invalid-display");
                continue;
            }
            if(type=="role-join"){
                if(!ui.roleInvitations.push(std::move(*value)))reject("role-invitation-busy");
                continue;
            }
            if(type=="role-invite" || type=="role-answer"){
                if(!value->contains("roleEpoch") || !value->at("roleEpoch").is_number_unsigned() ||
                   (type=="role-answer" && (!value->contains("inviteId") || !value->at("inviteId").is_string() ||
                    value->at("inviteId").get_ref<const std::string&>().size()!=32 ||
                    !value->contains("accepted") || !value->at("accepted").is_boolean()))){
                    reject("invalid-role-invitation");continue;
                }
                if(!ui.roleInvitations.push(std::move(*value)))reject("role-invitation-busy");
                continue;
            }
            if(type=="audio-route"){
                if(!value->contains("chatEpoch")||!value->at("chatEpoch").is_number_unsigned()||
                   !value->contains("active")||!value->at("active").is_boolean())continue;
                ui.audioRoute=value->at("active").get<bool>()?value->at("chatEpoch").get<uint64_t>():0;
                ui.mediaPackets.clearVoice();
                ui.sessionTools.discard([](const Json& v){return v.at("signal")=="sys:start";});
                continue;
            }
            if(type=="media-packet"){
                if(value->contains("chatEpoch")&&value->at("chatEpoch").is_number_unsigned()&&
                   value->contains("packet")&&value->at("packet").is_string()&&value->at("packet").get_ref<const std::string&>().size()<=14000)
                    ui.mediaPackets.push(std::move(value->at("packet").get_ref<std::string&>()),
                        value->at("chatEpoch").get<uint64_t>(),microseconds());
                continue;
            }
            if(type=="session-tool"){
                if(!value->contains("chatEpoch") || !value->at("chatEpoch").is_number_unsigned() ||
                   !value->contains("signal") || !value->at("signal").is_string() ||
                   value->at("signal").get_ref<const std::string&>().size()>8192 ||
                   !ui.sessionTools.push(std::move(*value)))reject("invalid-session-tool");
                continue;
            }
            if(type=="playback"){
                if(!value->contains("enabled") || !value->at("enabled").is_boolean()){reject("invalid-playback");continue;}
                ui.playbackEnabled=value->at("enabled").get<bool>();
                ui.cameraSelected=value->value("selected",ui.playbackEnabled.load());
                continue;
            }
            if(type=="focus") {
                if(!value->contains("focused") || !value->at("focused").is_boolean() ||
                   !value->contains("focusEpoch") || !value->at("focusEpoch").is_number_unsigned() ||
                   !value->at("focusEpoch").get<uint64_t>() || value->at("focusEpoch").get<uint64_t>()>INT64_MAX){reject("invalid-focus");continue;}
                const bool focused=value->at("focused").get<bool>();
                const uint64_t epoch=value->at("focusEpoch").get<uint64_t>();
                if(!setViewerFocused(focused,epoch)) {
                    // A duplicate/outdated transition must converge instead of
                    // leaving the owner waiting for an acknowledgement.
                    publish({{"type","focus-result"},{"focusEpoch",epoch},{"focused",viewerFocused.load()}});
                    continue;
                }
                // Capture belongs to the window thread, not the pipe reader. Post
                // every loss even if a following command has already refocused us.
                if(!focused && !PostMessageW(window,ViewerFocusLostMessage,0,0))reject("focus-notify-failed");
                publish({{"type","focus-result"},{"focusEpoch",epoch},{"focused",focused}});
                continue;
            }
            if(type=="chat") {
                if(!value->contains("chatEpoch") || !value->at("chatEpoch").is_number_unsigned() || !value->contains("text") || !value->at("text").is_string()){reject("invalid-chat");continue;}
                bool copy=value->contains("roomSender");
                if(!chatBridge.submit(value->at("chatEpoch").get<uint64_t>(),value->at("text").get<std::string>(),microseconds(),copy,value->value("roomSender",std::string{})))publish({{"type","chat-error"},{"code","not-accepted"},{"roomCopy",copy},{"chatEpoch",value->at("chatEpoch")}});
                continue;
            }
            if(type=="control"){
                if(!value->contains("action") || !value->at("action").is_string() || !value->contains("ownerControlEpoch") || !value->at("ownerControlEpoch").is_number_unsigned()){reject("invalid-control");continue;}
                auto action=controlAction(value->at("action").get<std::string>());auto epoch=value->at("ownerControlEpoch").get<uint64_t>();
                if(!action || !epoch || epoch>INT64_MAX){reject("invalid-control");continue;}
                if(!controlCommands.submit(epoch,*action))publish({{"type","control-command-result"},{"accepted",false}});
                continue;
            }
            if(type=="input") {
                if(!value->contains("input") || !value->at("input").is_object() || !parseInput(value->at("input"))){reject("invalid-input");continue;}
                if(!value->contains("inputEpoch") || !value->at("inputEpoch").is_number_unsigned()){reject("invalid-input-generation");continue;}
                if(!value->contains("focusEpoch") || !value->at("focusEpoch").is_number_unsigned()){reject("invalid-input-generation");continue;}
                const auto& input=value->at("input");
                bool accepted=queueViewerInput(input,InputGate::clockMs(),value->at("inputEpoch").get<uint64_t>(),value->at("focusEpoch").get<uint64_t>());
                if(!accepted && input.value("t",std::string{})=="text" && input.contains("request") && input.at("request").is_number_unsigned())publish({{"type","input-text-result"},{"request",input.at("request")},{"inputEpoch",value->at("inputEpoch")},{"applied",false}});
                continue;
            }
            if(type=="file") {
                if(!value->contains("fileEpoch") || !value->at("fileEpoch").is_number_unsigned()){reject("invalid-file-generation");continue;}
                if(!value->contains("action") || !value->at("action").is_string()){reject("invalid-file");continue;}
                const auto action=value->at("action").get<std::string>();
                if(action!="offer" && action!="accept" && action!="reject" && action!="cancel"){reject("invalid-file");continue;}
                bool valid=true;
                for(const auto* key:{"path","directory"})if(value->contains(key) && (!value->at(key).is_string() || value->at(key).get_ref<const std::string&>().size()>1024))valid=false;
                if(value->contains("transferId") && (!value->at("transferId").is_string() || value->at("transferId").get_ref<const std::string&>().size()>32))valid=false;
                if(value->contains("overwrite") && !value->at("overwrite").is_boolean())valid=false;
                if(value->contains("inGroup") && !value->at("inGroup").is_boolean())valid=false;
                if(!valid){reject("invalid-file");continue;}
                if(!fileBridge.command(*value))publish({{"type","file-error"},{"transferId",""},{"direction",""},{"code","not-ready"},{"fileEpoch",value->at("fileEpoch")}});
                continue;
            }
            if(type!="decision" || !value->contains("approve") || !value->at("approve").is_boolean() || !value->contains("sessionId") || !value->at("sessionId").is_string()){reject("unsupported-command");continue;}
            auto permission=std::string{"view-only"};
            if(value->contains("permission")) {
                if(!value->at("permission").is_string()){reject("invalid-decision");continue;}
                permission=value->at("permission").get<std::string>();
                if(permission!="view-only" && permission!="view-control"){reject("invalid-decision");continue;}
            }
            auto session=value->at("sessionId").get<std::string>();
            if(session.size()!=32 || session.find_first_not_of("0123456789ABCDEF")!=std::string::npos || !ui.decide(session,value->at("approve").get<bool>(),permission,value->value("chatAllowed",false),value->value("renewable",false))){reject("stale-decision");continue;}
            publish({{"type","consent-progress"},{"stage","native-accepted"},{"approved",value->at("approve").get<bool>()},{"control",permission=="view-control"},{"renewable",value->value("renewable",false)}});
        }}catch(...){failureReason_=101;stop_=true;}});
        writer_=std::thread([this]{nameThread(L"desktop-pipe-write");try{while(!closing_){Json value;{std::unique_lock lock(mutex_);wake_.wait(lock,[&]{return closing_ || !outbound_.empty();});if(closing_)break;value=std::move(outbound_.front());outbound_.pop_front();inflight_=true;}write(value);{std::lock_guard lock(mutex_);inflight_=false;}wake_.notify_all();}}catch(const PipeIoError& error){failureReason_=0x10000000|(error.code&0xffff);stop_=true;}catch(...){failureReason_=102;stop_=true;}});
    }
};
}
