#pragma once
#include "shared.h"
#include <bcrypt.h>
#include <array>
#include <cwctype>
#include <filesystem>
#include <thread>
#include <list>
namespace nova::net {
// Session-bound file transfer. Every message carries the approval session and
// nonce; data frames carry a transfer id and absolute offset, and a file only
// becomes visible in the receiver's chosen directory after size + SHA-256 match.
class FileBridge {
public:
    static constexpr uint64_t MaximumBytes=8ull*1024*1024*1024;
    static constexpr size_t ChunkBytes=48*1024,MaximumQueuedText=64,MaximumQueuedData=128,MaximumControlBytes=4096;
    // Enough queued bytes to fill a high-RTT path (about 200 ms at 10 MiB/s)
    // without letting a stalled peer grow memory without bound.
    static constexpr size_t BufferedGateBytes=2*1024*1024;
    static constexpr int64_t ResultTimeoutUs=120000000,HandshakeRetryUs=300000;
    // Large files are bounded by progress, not by an absolute deadline: a
    // multi-GB transfer is fine as long as bytes keep moving.
    static constexpr int64_t StallTimeoutUs=180000000;
    using Publish=std::function<void(Json)>;
private:
    struct Sha256 {
        BCRYPT_ALG_HANDLE alg=nullptr;BCRYPT_HASH_HANDLE hash=nullptr;std::vector<BYTE> object;bool ready=false,done=false;
        bool begin(){
            if(!BCRYPT_SUCCESS(BCryptOpenAlgorithmProvider(&alg,BCRYPT_SHA256_ALGORITHM,nullptr,0)))return false;
            DWORD length=0,count=0;
            if(!BCRYPT_SUCCESS(BCryptGetProperty(alg,BCRYPT_OBJECT_LENGTH,reinterpret_cast<PUCHAR>(&length),sizeof(length),&count,0)))return false;
            object.resize(length);
            if(!BCRYPT_SUCCESS(BCryptCreateHash(alg,&hash,object.data(),static_cast<ULONG>(object.size()),nullptr,0,0)))return false;
            ready=true;return true;
        }
        bool update(const void* data,size_t size){return ready && !done && BCRYPT_SUCCESS(BCryptHashData(hash,static_cast<PUCHAR>(const_cast<void*>(data)),static_cast<ULONG>(size),0));}
        std::string finish(){
            if(!ready || done)return {};done=true;std::array<BYTE,32> digest{};
            if(!BCRYPT_SUCCESS(BCryptFinishHash(hash,digest.data(),static_cast<ULONG>(digest.size()),0)))return {};
            static constexpr char digits[]="0123456789ABCDEF";std::string text;text.reserve(64);
            for(BYTE value:digest){text.push_back(digits[value>>4]);text.push_back(digits[value&15]);}
            return text;
        }
        void reset(){
            if(hash)BCryptDestroyHash(hash);
            if(alg)BCryptCloseAlgorithmProvider(alg,0);
            hash=nullptr;alg=nullptr;ready=false;done=false;
        }
        ~Sha256(){reset();}
    };
    struct Transfer {
        std::string id,name;uint64_t size=0,transferred=0;int state=0;HANDLE file=INVALID_HANDLE_VALUE;
        Sha256 hash;std::wstring staging,final;bool overwrite=false;
        int64_t started=0,lastEvent=0,lastBytes=0,lastActivity=0;double rate=0;
    };
    enum State{Idle=0,Sending=2,AwaitingResult=3,Offered=4,Receiving=5};
    mutable std::mutex mutex_;
    std::thread worker_;std::atomic_bool threaded_{false};std::condition_variable wake_;bool closing_=false;
    bool active_=false,attached_=false,peerReady_=false;
    uint64_t epoch_=0,peerMaxBytes_=0;int64_t expiresUs_=0,lastHelloUs_=0;
    std::string session_,nonce_;
    Publish publish_;
    std::function<bool(const std::string&)> sendText_;
    std::function<bool(const std::vector<uint8_t>&)> sendBinary_;
    std::function<size_t()> buffered_;
    std::function<bool()> channelOpen_;
    std::deque<std::string> textIn_;std::deque<std::vector<uint8_t>> dataIn_;std::deque<Json> commands_;
    std::vector<std::string> outText_;std::vector<std::vector<uint8_t>> outData_;std::vector<Json> outEvents_;
    Transfer in_,out_;
    // Only one body per direction. Pending offers retain the exact source
    // handle, never a path to reopen after the recipient has chosen a file.
    static constexpr size_t OfferLimit=32;
    struct Pending {
        std::string id,name,directory;
        uint64_t size=0;
        HANDLE source=INVALID_HANDLE_VALUE;
        bool overwrite=false;
        Pending()=default;
        Pending(const Pending&)=delete;
        ~Pending(){if(source!=INVALID_HANDLE_VALUE)CloseHandle(source);}
    };
    std::list<Pending> incoming_,outgoing_,accepted_;
    bool multi_=false;
    static auto lookup(std::list<Pending>& items,const std::string& id){
        return std::find_if(items.begin(),items.end(),[&](const Pending& item){return item.id==id;});
    }
    bool dropPending(const std::string& id,bool incoming,const char* code=nullptr){
        auto& items=incoming?incoming_:outgoing_;
        if(auto it=lookup(items,id);it!=items.end())items.erase(it);
        else if(incoming){
            auto queued=lookup(accepted_,id);
            if(queued==accepted_.end())return false;
            accepted_.erase(queued);
        }else return false;
        event({{"type",code?"file-error":"file-cancelled"},{"transferId",id},{"direction",incoming?"in":"out"},{"code",code?code:""}});
        return true;
    }
    static std::wstring widen(const std::string& text){
        if(text.empty())return {};
        int count=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,text.data(),static_cast<int>(text.size()),nullptr,0);
        if(count<=0)return {};
        std::wstring result(static_cast<size_t>(count),L'\0');
        MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,text.data(),static_cast<int>(text.size()),result.data(),count);
        return result;
    }
    static std::string narrow(const std::wstring& text){
        if(text.empty())return {};
        int count=WideCharToMultiByte(CP_UTF8,0,text.data(),static_cast<int>(text.size()),nullptr,0,nullptr,nullptr);
        if(count<=0)return {};
        std::string result(static_cast<size_t>(count),'\0');
        WideCharToMultiByte(CP_UTF8,0,text.data(),static_cast<int>(text.size()),result.data(),count,nullptr,nullptr);
        return result;
    }
    static std::string hex(const uint8_t* data,size_t size){
        static constexpr char digits[]="0123456789ABCDEF";std::string text;text.reserve(size*2);
        for(size_t i=0;i<size;++i){text.push_back(digits[data[i]>>4]);text.push_back(digits[data[i]&15]);}
        return text;
    }
    static std::string randomId(){
        std::array<uint8_t,16> bytes{};if(!BCRYPT_SUCCESS(BCryptGenRandom(nullptr,bytes.data(),static_cast<ULONG>(bytes.size()),BCRYPT_USE_SYSTEM_PREFERRED_RNG)))return {};
        return hex(bytes.data(),bytes.size());
    }
    static bool equalDigest(const std::string& left,const std::string& right){
        if(left.size()!=64 || right.size()!=64)return false;
        unsigned difference=0;for(size_t i=0;i<64;++i)difference|=static_cast<unsigned>(left[i])^static_cast<unsigned>(right[i]);
        return difference==0;
    }
    void event(Json value){value["fileEpoch"]=epoch_;outEvents_.push_back(std::move(value));}
    void control(const std::string& type,Json fields={}){
        fields["v"]=1;fields["type"]=type;fields["sessionId"]=session_;fields["nonce"]=nonce_;
        outText_.push_back(fields.dump());
    }
    void progress(Transfer& transfer,bool incoming,int64_t now){
        if(!transfer.started)transfer.started=now;
        transfer.lastActivity=now;
        if(now-transfer.lastEvent<250000 && transfer.transferred!=transfer.size)return;
        const auto elapsed=now-transfer.lastEvent;const auto delta=transfer.transferred-transfer.lastBytes;
        if(elapsed>0 && delta>0){const double sample=static_cast<double>(delta)*1000000.0/static_cast<double>(elapsed);transfer.rate=transfer.rate<=0?sample:transfer.rate*0.7+sample*0.3;}
        transfer.lastEvent=now;transfer.lastBytes=transfer.transferred;
        event({{"type","file-progress"},{"transferId",transfer.id},{"direction",incoming?"in":"out"},{"transferred",transfer.transferred},{"size",transfer.size},{"rate",static_cast<uint64_t>(transfer.rate)}});
    }
    static bool validId(const std::string& id){
        if(id.size()!=32)return false;
        for(char c:id)if(!((c>='0' && c<='9') || (c>='A' && c<='F')))return false;
        return true;
    }
    static bool validDirectory(const std::wstring& path){
        if(path.empty() || path.size()>240)return false;
        if(!std::filesystem::path(path).is_absolute())return false;
        const auto attributes=GetFileAttributesW(path.c_str());
        return attributes!=INVALID_FILE_ATTRIBUTES && (attributes&FILE_ATTRIBUTE_DIRECTORY) && !(attributes&FILE_ATTRIBUTE_REPARSE_POINT);
    }
    static bool openSource(const std::wstring& path,uint64_t& size,HANDLE& handle){
        if(path.empty() || path.size()>32767 || !std::filesystem::path(path).is_absolute())return false;
        handle=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL|FILE_FLAG_SEQUENTIAL_SCAN,nullptr);
        if(handle==INVALID_HANDLE_VALUE)return false;
        BY_HANDLE_FILE_INFORMATION info{};
        if(!GetFileInformationByHandle(handle,&info) || (info.dwFileAttributes&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_DEVICE|FILE_ATTRIBUTE_REPARSE_POINT))){CloseHandle(handle);handle=INVALID_HANDLE_VALUE;return false;}
        size=(static_cast<uint64_t>(info.nFileSizeHigh)<<32)|info.nFileSizeLow;
        if(size>MaximumBytes){CloseHandle(handle);handle=INVALID_HANDLE_VALUE;return false;}
        return true;
    }
    static void closeTransfer(Transfer& transfer,bool removeStaging){
        if(transfer.file!=INVALID_HANDLE_VALUE){CloseHandle(transfer.file);transfer.file=INVALID_HANDLE_VALUE;}
        if(removeStaging && !transfer.staging.empty())DeleteFileW(transfer.staging.c_str());
        transfer.hash.reset();transfer=Transfer{};
    }
    void failIncoming(const char* code){
        if(in_.state==Idle)return;
        const auto id=in_.id;control("FILE_ERROR",{{"transferId",id},{"code",code}});
        closeTransfer(in_,true);event({{"type","file-error"},{"transferId",id},{"direction","in"},{"code",code}});
    }
    void failOutgoing(const char* code){
        if(out_.state==Idle)return;
        const auto id=out_.id;control("FILE_CANCEL",{{"transferId",id},{"reason",code}});
        closeTransfer(out_,false);event({{"type","file-error"},{"transferId",id},{"direction","out"},{"code",code}});
    }
    void failAll(const char* code){
        failIncoming(code);failOutgoing(code);
        for(auto* items:{&incoming_,&accepted_,&outgoing_}){
            for(auto& item:*items)event({{"type","file-error"},{"transferId",item.id},{"direction",items==&outgoing_?"out":"in"},{"code",code}});
            items->clear();
        }
    }
    void handleOffer(const Json& message){
        const auto id=message.value("transferId",std::string{});
        const auto raw=message.value("name",std::string{});
        const auto name=sanitizeName(raw);
        const bool sizeOk=message.contains("size") && message.at("size").is_number_unsigned();
        const auto size=sizeOk?message.at("size").get<uint64_t>():0;
        if(!validId(id) || name.empty() || !sizeOk || size>MaximumBytes){control("FILE_REJECT",{{"transferId",validId(id)?id:""},{"code","invalid-offer"}});return;}
        if(id==in_.id || id==out_.id || lookup(incoming_,id)!=incoming_.end() ||
           lookup(accepted_,id)!=accepted_.end() || lookup(outgoing_,id)!=outgoing_.end())return;
        if(incoming_.size()+accepted_.size()+(in_.state!=Idle)>=(multi_?OfferLimit:1)){control("FILE_REJECT",{{"transferId",id},{"code","busy"}});return;}
        auto& item=incoming_.emplace_back();
        item.id=id;item.name=name;item.size=size;
        event({{"type","file-offer"},{"transferId",id},{"name",name},{"size",size},{"direction","in"},{"inGroup",message.contains("inGroup") && message.at("inGroup")==true}});
    }
    void handleAccept(const Json& message,int64_t now){
        const auto id=message.value("transferId",std::string{});
        auto item=lookup(outgoing_,id);
        if(out_.state!=Idle || item==outgoing_.end())return;
        out_.id=id;out_.name=item->name;out_.size=item->size;out_.file=item->source;
        item->source=INVALID_HANDLE_VALUE;outgoing_.erase(item);
        out_.state=Sending;
        if(!out_.hash.begin()){failOutgoing("hash");return;}
        out_.started=now;out_.lastEvent=0;out_.lastActivity=now;
        event({{"type","file-status"},{"transferId",id},{"direction","out"},{"status","sending"}});
    }
    void handleReject(const Json& message){
        const auto id=message.value("transferId",std::string{});
        if(lookup(outgoing_,id)==outgoing_.end())return;
        const auto code=message.value("code",std::string{"declined"});const auto safe=code.size()<=32 && code.find_first_not_of("abcdefghijklmnopqrstuvwxyz-")==std::string::npos?code:"declined";
        dropPending(id,false,safe.c_str());
    }
    void handleCancel(const Json& message){
        const auto id=message.value("transferId",std::string{});
        if(dropPending(id,false)||dropPending(id,true))return;
        if(out_.state!=Idle && id==out_.id){closeTransfer(out_,false);event({{"type","file-cancelled"},{"transferId",id},{"direction","out"}});}
        if(in_.state==Offered || in_.state==Receiving){if(id==in_.id){closeTransfer(in_,true);event({{"type","file-cancelled"},{"transferId",id},{"direction","in"}});}}
    }
    void handleComplete(const Json& message,int64_t now){
        const auto id=message.value("transferId",std::string{});
        if(in_.state!=Receiving || id!=in_.id)return;
        if(!message.contains("size") || !message.at("size").is_number_unsigned() || message.at("size").get<uint64_t>()!=in_.size ||
           !message.contains("sha256") || !message.at("sha256").is_string()){failIncoming("invalid-complete");return;}
        const auto expected=message.at("sha256").get<std::string>();
        if(expected.size()!=64){failIncoming("invalid-complete");return;}
        if(!dataIn_.empty()){failIncoming("incomplete-body");return;}
        const auto actual=in_.hash.finish();
        if(in_.transferred!=in_.size || !equalDigest(actual,expected)){failIncoming("checksum");return;}
        const auto idText=in_.id;const auto size=in_.size;const auto staging=in_.staging;const auto final=in_.final;const bool overwrite=in_.overwrite;
        if(in_.file!=INVALID_HANDLE_VALUE){FlushFileBuffers(in_.file);CloseHandle(in_.file);in_.file=INVALID_HANDLE_VALUE;}
        const DWORD flags=MOVEFILE_WRITE_THROUGH|(overwrite?MOVEFILE_REPLACE_EXISTING:0);
        if(!MoveFileExW(staging.c_str(),final.c_str(),flags)){DeleteFileW(staging.c_str());const auto error=GetLastError();closeTransfer(in_,false);control("FILE_RESULT",{{"transferId",idText},{"ok",false},{"code",error==ERROR_ALREADY_EXISTS||error==ERROR_FILE_EXISTS?"exists":"finalize"}});event({{"type","file-error"},{"transferId",idText},{"direction","in"},{"code",error==ERROR_ALREADY_EXISTS||error==ERROR_FILE_EXISTS?"exists":"finalize"}});return;}
        control("FILE_RESULT",{{"transferId",idText},{"ok",true},{"size",size},{"sha256",actual}});
        closeTransfer(in_,false);event({{"type","file-complete"},{"transferId",idText},{"direction","in"},{"path",narrow(final)},{"size",size},{"sha256",actual}});
        (void)now;
    }
    void handleResult(const Json& message){
        const auto id=message.value("transferId",std::string{});
        if(out_.state!=AwaitingResult || id!=out_.id)return;
        const bool ok=message.value("ok",false);
        const auto sha=out_.hash.finish();
        if(ok){const auto size=out_.size;closeTransfer(out_,false);event({{"type","file-complete"},{"transferId",id},{"direction","out"},{"size",size},{"sha256",sha},{"verified",true}});}
        else{closeTransfer(out_,false);event({{"type","file-error"},{"transferId",id},{"direction","out"},{"code","receiver-rejected"}});}
    }
    void handleText(std::string bytes,int64_t now){
        if(bytes.size()>MaximumControlBytes)return;
        try{handleTextParsed(std::move(bytes),now);}catch(const std::exception&){}
    }
    void handleTextParsed(std::string bytes,int64_t now){
        Json message=Json::parse(bytes,[](int depth,Json::parse_event_t,Json&){if(depth>4)throw std::runtime_error("File depth");return true;});
        if(!message.is_object() || message.value("v",0)!=1 || message.value("sessionId",std::string{})!=session_ || message.value("nonce",std::string{})!=nonce_)return;
        const auto type=message.value("type",std::string{});
        if(type=="FILE_HELLO" || type=="FILE_READY"){
            // An older peer advertises its own smaller limit; honour it instead
            // of starting an offer it is guaranteed to reject.
            if(message.contains("maxBytes") && message.at("maxBytes").is_number_unsigned())peerMaxBytes_=std::min<uint64_t>(message.at("maxBytes").get<uint64_t>(),MaximumBytes);
            if(type=="FILE_HELLO")control("FILE_READY",{{"maxBytes",MaximumBytes},{"chunkBytes",ChunkBytes},{"multiOffer",true}});
            if(!peerReady_){multi_=message.contains("multiOffer") && message.at("multiOffer")==true;peerReady_=true;event({{"type","file-state"},{"ready",true},{"multiOffer",multi_},{"maxBytes",MaximumBytes}});}
            return;
        }
        if(type=="FILE_OFFER")handleOffer(message);
        else if(type=="FILE_ACCEPT")handleAccept(message,now);
        else if(type=="FILE_REJECT")handleReject(message);
        else if(type=="FILE_CANCEL")handleCancel(message);
        else if(type=="FILE_COMPLETE")handleComplete(message,now);
        else if(type=="FILE_RESULT")handleResult(message);
        else if(type=="FILE_ERROR"){
            // The receiver rejected a chunk or could not finalize; the sender must
            // stop and surface the failure instead of waiting for a result.
            const auto id=message.value("transferId",std::string{});
            if(dropPending(id,false,"peer-error"))return;
            if(out_.state!=Idle && id==out_.id){
                const auto code=message.value("code",std::string{"peer-error"});
                const auto safe=code.size()<=32 && code.find_first_not_of("abcdefghijklmnopqrstuvwxyz-")==std::string::npos?code:"peer-error";
                closeTransfer(out_,false);event({{"type","file-error"},{"transferId",id},{"direction","out"},{"code",safe}});
            }
        }
    }
    void handleBinary(std::vector<uint8_t> frame,int64_t now){
        static constexpr size_t Header=43;
        if(frame.size()<=Header || frame.size()>Header+ChunkBytes)return;
        const std::string id(reinterpret_cast<const char*>(frame.data()+3),32);
        uint64_t offset=0;for(int i=0;i<8;++i)offset|=static_cast<uint64_t>(frame[35+i])<<(i*8);
        if(in_.state!=Receiving || id!=in_.id)return; // late chunks of a cancelled file
        if(frame[0]!=0xF7 || frame[1]!=1 || frame[2]!=0){failIncoming("invalid-chunk");return;}
        if(offset!=in_.transferred || offset+frame.size()-Header>in_.size){failIncoming("invalid-offset");return;}
        const auto bytes=frame.size()-Header;
        DWORD written=0;
        if(!WriteFile(in_.file,frame.data()+Header,static_cast<DWORD>(bytes),&written,nullptr) || written!=bytes || !in_.hash.update(frame.data()+Header,bytes)){failIncoming("write");return;}
        in_.transferred+=bytes;progress(in_,true,now);
    }
    void startIncoming(const std::string& directory,bool overwrite,int64_t now){
        const auto path=widen(directory);
        if(in_.state!=Offered || !validDirectory(path)){failIncoming("invalid-destination");return;}
        const auto name=widen(in_.name);if(name.empty()){failIncoming("invalid-name");return;}
        auto final=std::filesystem::path(path)/std::filesystem::path(name);const auto finalText=final.wstring();
        if(finalText.size()>260){failIncoming("path-too-long");return;}
        const auto attributes=GetFileAttributesW(finalText.c_str());
        if(attributes!=INVALID_FILE_ATTRIBUTES){
            if(attributes&FILE_ATTRIBUTE_DIRECTORY){failIncoming("exists");return;}
            if(!overwrite){failIncoming("exists");return;}
            if(attributes&FILE_ATTRIBUTE_REPARSE_POINT){failIncoming("reparse-target");return;}
        }
        auto staging=(std::filesystem::path(path)/std::filesystem::path(L".3tview-"+std::wstring(in_.id.begin(),in_.id.end())+L".part")).wstring();
        HANDLE handle=CreateFileW(staging.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL|FILE_FLAG_SEQUENTIAL_SCAN,nullptr);
        if(handle==INVALID_HANDLE_VALUE){failIncoming("staging");return;}
        if(!in_.hash.begin()){CloseHandle(handle);DeleteFileW(staging.c_str());failIncoming("hash");return;}
        in_.file=handle;in_.staging=staging;in_.final=finalText;in_.overwrite=overwrite;in_.state=Receiving;in_.started=now;in_.lastEvent=0;in_.lastActivity=now;
        control("FILE_ACCEPT",{{"transferId",in_.id}});
        event({{"type","file-status"},{"transferId",in_.id},{"direction","in"},{"status","receiving"}});
    }
    void startOutgoing(const std::string& path,bool inGroup){
        const auto source=widen(path);uint64_t size=0;HANDLE handle=INVALID_HANDLE_VALUE;
        if(!openSource(source,size,handle)){event({{"type","file-error"},{"transferId",""},{"direction","out"},{"code","invalid-file"}});return;}
        if(peerMaxBytes_ && size>peerMaxBytes_){CloseHandle(handle);event({{"type","file-error"},{"transferId",""},{"direction","out"},{"code","peer-limit"}});return;}
        const auto name=narrow(std::filesystem::path(source).filename().wstring());
        if(sanitizeName(name).empty()){CloseHandle(handle);event({{"type","file-error"},{"transferId",""},{"direction","out"},{"code","invalid-name"}});return;}
        const auto id=randomId();if(!validId(id)){CloseHandle(handle);event({{"type","file-error"},{"transferId",""},{"direction","out"},{"code","internal"}});return;}
        auto& item=outgoing_.emplace_back();
        item.source=handle;item.id=id;item.name=name;item.size=size;
        control("FILE_OFFER",{{"transferId",id},{"name",name},{"size",size},{"inGroup",inGroup}});
        event({{"type","file-offer"},{"transferId",id},{"name",name},{"size",size},{"direction","out"},{"inGroup",inGroup},{"status","offering"}});
    }
    std::atomic<int64_t> easeUntil_{0};
    void pumpOutgoing(int64_t now){
        if(out_.state!=Sending || !attached_ || !channelOpen_ || !channelOpen_())return;
        size_t sentThisPump=0;
        const bool ease=now<easeUntil_.load();
        const auto gate=ease?ChunkBytes*2:BufferedGateBytes;
        // Flush runs later. Reserve space for the next whole frame including
        // its header, in addition to earlier full chunks staged in this pass.
        while(out_.transferred<out_.size && sentThisPump<(ease?1u:16u) && buffered_){
            const auto want=static_cast<DWORD>(std::min<uint64_t>(uint64_t{ChunkBytes},out_.size-out_.transferred));
            const auto staged=sentThisPump*(ChunkBytes+43)+43+want;
            if(staged>gate || buffered_()>gate-staged)break;
            std::vector<uint8_t> frame(43+want);
            DWORD read=0;
            if(!ReadFile(out_.file,frame.data()+43,want,&read,nullptr) || read!=want){failOutgoing("read");return;}
            frame[0]=0xF7;frame[1]=1;frame[2]=0;
            std::copy(out_.id.begin(),out_.id.end(),frame.begin()+3);
            for(int i=0;i<8;++i)frame[35+i]=static_cast<uint8_t>((out_.transferred>>(i*8))&0xFF);
            if(!out_.hash.update(frame.data()+43,read)){failOutgoing("hash");return;}
            out_.transferred+=read;++sentThisPump;outData_.push_back(std::move(frame));progress(out_,false,now);
        }
        if(out_.transferred==out_.size){
            const auto sha=out_.hash.finish();
            control("FILE_COMPLETE",{{"transferId",out_.id},{"size",out_.size},{"sha256",sha}});
            out_.state=AwaitingResult;out_.started=now;out_.lastEvent=now;
            event({{"type","file-status"},{"transferId",out_.id},{"direction","out"},{"status","verifying"}});
        }
    }
    void drainCommands(){
        for(int i=0;i<4 && !commands_.empty();++i){
            auto command=std::move(commands_.front());commands_.pop_front();
            if(!command.is_object() || command.value("fileEpoch",uint64_t{0})!=epoch_)continue;
            const auto action=command.value("action",std::string{});
            if(action=="offer"){
                if(outgoing_.size()+(out_.state!=Idle)>=(multi_?OfferLimit:1)){event({{"type","file-error"},{"transferId",""},{"direction","out"},{"code","busy"}});continue;}
                startOutgoing(command.value("path",std::string{}),command.value("inGroup",false));
            }else if(action=="accept"){
                const auto id=command.value("transferId",std::string{});
                auto item=lookup(incoming_,id);
                if(item==incoming_.end())continue;
                item->directory=command.value("directory",std::string{});
                item->overwrite=command.value("overwrite",false);
                accepted_.splice(accepted_.end(),incoming_,item);
            }else if(action=="reject"){
                const auto id=command.value("transferId",std::string{});
                if(lookup(incoming_,id)!=incoming_.end() && dropPending(id,true))control("FILE_REJECT",{{"transferId",id},{"code","declined"}});
            }else if(action=="cancel"){
                const auto id=command.value("transferId",std::string{});
                if(dropPending(id,true)||dropPending(id,false)){
                    control("FILE_CANCEL",{{"transferId",id},{"reason","local-cancel"}});continue;
                }
                if((out_.state==Sending || out_.state==AwaitingResult) && id==out_.id){control("FILE_CANCEL",{{"transferId",id},{"reason","local-cancel"}});closeTransfer(out_,false);event({{"type","file-cancelled"},{"transferId",id},{"direction","out"}});}
                if((in_.state==Receiving || in_.state==Offered) && id==in_.id){control("FILE_CANCEL",{{"transferId",id},{"reason","local-cancel"}});closeTransfer(in_,true);event({{"type","file-cancelled"},{"transferId",id},{"direction","in"}});}
            }
        }
    }
    void timeouts(int64_t now){
        // An unanswered offer is bounded by OfferLimit and the live session.
        // Only an active body or a pending verification has a progress deadline.
        if(out_.state==AwaitingResult && now-out_.started>ResultTimeoutUs)failOutgoing("verify-timeout");
        // A peer that stops reading can no longer hold a transfer open forever,
        // but a slow link may legitimately take hours for a multi-GB file.
        if(out_.state==Sending && now-out_.lastActivity>StallTimeoutUs)failOutgoing("transfer-stalled");
        if(in_.state==Receiving && now-in_.lastActivity>StallTimeoutUs)failIncoming("transfer-stalled");
    }
    void pumpLocked(int64_t now){
        if(!active_)return;
        if(expiresUs_ && now>=expiresUs_){failAll("authorization-expired");active_=false;return;}
        if(attached_ && !peerReady_ && now-lastHelloUs_>=HandshakeRetryUs){lastHelloUs_=now;control("FILE_HELLO",{{"multiOffer",true},{"maxBytes",MaximumBytes}});}
        drainCommands();
        // Body frames precede any completion text that followed them on the same
        // ordered channel. Draining text first would make FILE_COMPLETE observe
        // queued data and reject an otherwise valid transfer.
        for(int i=0;i<128 && !dataIn_.empty();++i){auto frame=std::move(dataIn_.front());dataIn_.pop_front();handleBinary(std::move(frame),now);}
        for(int i=0;i<8 && !textIn_.empty();++i){auto text=std::move(textIn_.front());textIn_.pop_front();handleText(std::move(text),now);}
        if(in_.state==Idle && !accepted_.empty()){
            auto& next=accepted_.front();
            in_.id=next.id;in_.name=next.name;in_.size=next.size;in_.state=Offered;
            startIncoming(next.directory,next.overwrite,now);
            accepted_.pop_front();
        }
        pumpOutgoing(now);timeouts(now);
    }
    void flush(){
        std::vector<std::string> texts;std::vector<std::vector<uint8_t>> data;
        std::function<bool(const std::string&)> sendText;std::function<bool(const std::vector<uint8_t>&)> sendBinary;
        {std::lock_guard lock(mutex_);texts.swap(outText_);data.swap(outData_);sendText=sendText_;sendBinary=sendBinary_;}
        bool failed=false;
        // Body frames leave before any control text queued in the same pump, so
        // FILE_COMPLETE can never overtake the chunks it describes on the wire.
        if(sendBinary)for(auto& frame:data){if(!sendBinary(frame)){failed=true;break;}}
        if(!failed && sendText)for(auto& text:texts){if(!sendText(text)){failed=true;break;}}
        {std::lock_guard lock(mutex_);if(failed && active_)failAll("channel-closed");}
        std::vector<Json> events;Publish publish;
        {std::lock_guard lock(mutex_);events.swap(outEvents_);publish=publish_;}
        if(publish)for(auto& value:events)publish(std::move(value));
    }
    void runWorker(){
        // File data is encrypted on this thread. While a session also encodes
        // video, a normal-priority refill can be starved and the SCTP gate runs
        // empty; a mild boost keeps large transfers moving without displacing
        // capture outright.
        SetThreadPriority(GetCurrentThread(),THREAD_PRIORITY_ABOVE_NORMAL);
        while(true){
            {std::unique_lock lock(mutex_);wake_.wait_for(lock,std::chrono::milliseconds(10),[&]{return closing_;});if(closing_)break;}
            pump(microseconds());flush();
        }
    }
public:
    FileBridge()=default;
    FileBridge(const FileBridge&)=delete;FileBridge& operator=(const FileBridge&)=delete;
    ~FileBridge(){close();}
    // Strict UTF-8 filename sanitizer. Returns empty for traversal, absolute
    // paths, alternate data streams, device names and unsafe characters.
    static std::string sanitizeName(const std::string& raw){
        if(raw.empty() || raw.size()>768)return {};
        const auto wide=widen(raw);if(wide.empty() || wide.size()>200)return {};
        for(wchar_t c:wide)if(c<32 || c==127 || wcschr(L"\\/:*?\"<>|",c))return {};
        if(wide.front()==L'.' && (wide.size()==1 || (wide.size()==2 && wide[1]==L'.')))return {};
        if(wide.back()==L'.' || wide.back()==L' ')return {};
        auto base=wide.substr(0,std::min(wide.find(L'.'),wide.size()));
        if(base.empty())return {};
        for(auto& c:base)c=static_cast<wchar_t>(towupper(c));
        static const wchar_t* reserved[]={L"CON",L"PRN",L"AUX",L"NUL",L"COM1",L"COM2",L"COM3",L"COM4",L"COM5",L"COM6",L"COM7",L"COM8",L"COM9",L"LPT1",L"LPT2",L"LPT3",L"LPT4",L"LPT5",L"LPT6",L"LPT7",L"LPT8",L"LPT9"};
        for(auto name:reserved)if(base==name)return {};
        return raw;
    }
    uint64_t epoch()const{std::lock_guard lock(mutex_);return epoch_;}
    bool active(){std::lock_guard lock(mutex_);return active_;}
    void easeTraffic(int64_t now){easeUntil_=now+2500000;}
    bool busyForDisplaySwitch()const{
        std::lock_guard lock(mutex_);
        return in_.state!=Idle || out_.state!=Idle || !incoming_.empty() || !outgoing_.empty() ||
               !accepted_.empty() || !commands_.empty() || !textIn_.empty() || !dataIn_.empty();
    }
    void renew(uint64_t epoch,int64_t oldUntil,int64_t next){
        std::lock_guard lock(mutex_);
        if(active_ && epoch && epoch==epoch_ && expiresUs_==oldUntil && microseconds()<oldUntil && next>oldUntil)
            expiresUs_=next;
    }
    uint64_t open(std::string session,std::string nonce,int64_t expiresUs,Publish publish,bool threaded=true){
        close();
        easeUntil_=0;
        uint64_t opened=0;
        {
            std::lock_guard lock(mutex_);
            ++epoch_;opened=epoch_;session_=std::move(session);nonce_=std::move(nonce);expiresUs_=expiresUs;publish_=std::move(publish);
            active_=true;peerReady_=false;attached_=false;closing_=false;multi_=false;peerMaxBytes_=0;textIn_.clear();dataIn_.clear();commands_.clear();
            in_=Transfer{};out_=Transfer{};outText_.clear();outData_.clear();outEvents_.clear();lastHelloUs_=0;
            event({{"type","file-state"},{"ready",false},{"maxBytes",MaximumBytes}});
            if(threaded){threaded_=true;worker_=std::thread([this]{runWorker();});}
        }
        flush();
        return opened;
    }
    void attach(std::function<bool(const std::string&)> sendText,std::function<bool(const std::vector<uint8_t>&)> sendBinary,std::function<size_t()> buffered,std::function<bool()> open){
        std::lock_guard lock(mutex_);sendText_=std::move(sendText);sendBinary_=std::move(sendBinary);buffered_=std::move(buffered);channelOpen_=std::move(open);
        attached_=true;peerReady_=false;multi_=false;peerMaxBytes_=0;lastHelloUs_=0;
    }
    void detach(){
        detach(0);
    }
    // A stale channel close must not detach a newer session's bridge.
    void detach(uint64_t expected){
        {std::lock_guard lock(mutex_);if(expected && expected!=epoch_)return;attached_=false;peerReady_=false;sendText_={};sendBinary_={};buffered_={};channelOpen_={};if(active_)failAll("channel-closed");}
        flush();
    }
    void close(){
        bool joined=false;
        {std::lock_guard lock(mutex_);if(!active_ && !threaded_)return;active_=false;closing_=true;peerReady_=false;attached_=false;
         if(in_.state!=Idle || out_.state!=Idle){if(in_.state!=Idle)closeTransfer(in_,true);if(out_.state!=Idle)closeTransfer(out_,false);}
         incoming_.clear();accepted_.clear();outgoing_.clear();
         sendText_={};sendBinary_={};buffered_={};channelOpen_={};}
        wake_.notify_all();
        if(threaded_ && worker_.joinable() && std::this_thread::get_id()!=worker_.get_id()){worker_.join();joined=true;}
        threaded_=false;
        std::vector<Json> events;Publish publish;
        {std::lock_guard lock(mutex_);events.swap(outEvents_);outText_.clear();outData_.clear();publish=publish_;}
        if(publish)for(auto& value:events)publish(std::move(value));
        (void)joined;
    }
    bool command(const Json& value){
        std::lock_guard lock(mutex_);if(!active_ || commands_.size()>=MaximumQueuedText)return false;
        if(value.value("fileEpoch",uint64_t{0})!=epoch_)return false;
        const auto action=value.value("action",std::string{});
        if(action!="offer" && action!="accept" && action!="reject" && action!="cancel")return false;
        commands_.push_back(value);wake_.notify_one();return true;
    }
    void receiveText(std::string text){
        std::lock_guard lock(mutex_);
        if(active_ && text.size()<=MaximumControlBytes && textIn_.size()<MaximumQueuedText){textIn_.push_back(std::move(text));wake_.notify_one();}
    }
    void receiveBinary(std::vector<uint8_t> frame){
        std::lock_guard lock(mutex_);
        if(active_ && frame.size()<=43+ChunkBytes && dataIn_.size()<MaximumQueuedData){dataIn_.push_back(std::move(frame));wake_.notify_one();}
    }
    void pump(int64_t now){
        {std::lock_guard lock(mutex_);pumpLocked(now);}
        flush();
    }
};
inline FileBridge fileBridge;
struct FileSessionScope {
    FileSessionScope(){fileBridge.close();}
    ~FileSessionScope(){fileBridge.close();publishDesktop({{"type","file-state"},{"ready",false},{"fileEpoch",0}});}
};
}
