#pragma once
#include "concurrent_input.h"
#include "input_object_security.h"
#include <sddl.h>
#include <memory>

namespace nova::net {
// A SID-scoped, paging-file-backed ledger, retained by the WPF owner across
// worker replacement. Every OS injection and ownership mutation is serialized
// by the existing HostControl mutex. No pixels or credentials enter this map.
class SharedHostInput:public std::enable_shared_from_this<SharedHostInput> {
    using State=ConcurrentInputStorage;
    static_assert(sizeof(State)<=4096);
    HANDLE mutex_=nullptr,poison_=nullptr,mapping_=nullptr;
    State* state_=nullptr;unsigned slot_;
    std::unique_ptr<ConcurrentInputParticipant> participant_;
    struct Process {HANDLE handle=nullptr;DWORD pid=0;uint64_t created=0;} processes_[4];
    static constexpr uint64_t Magic=ConcurrentInputMagic;
    static uint64_t created(HANDLE process){FILETIME c{},e{},k{},u{};if(!GetProcessTimes(process,&c,&e,&k,&u))return 0;return(uint64_t(c.dwHighDateTime)<<32)|c.dwLowDateTime;}
    void poison(){SetEvent(poison_);if(state_)state_->ledger.poisoned=true;}
    bool lock(unsigned timeoutMs=250){
        DWORD result=WaitForSingleObject(mutex_,timeoutMs);
        if(result==WAIT_ABANDONED){poison();ReleaseMutex(mutex_);return false;}
        return result==WAIT_OBJECT_0;
    }
    static bool idle(const ConcurrentInputLedger::Participant& participant){
        if(participant.unicode)return false;
        for(auto held:participant.buttons)if(held)return false;
        for(auto held:participant.keys)if(held)return false;
        return true;
    }
    // A departed worker that holds no key/button cannot leave input stuck, so
    // its slot is reclaimed. Held state still poisons every participant.
    bool retire(unsigned slot){
        if(!idle(state_->ledger.participants[slot])){poison();return false;}
        state_->ledger.participants[slot]={};state_->owners[slot]={};
        if(processes_[slot].handle)CloseHandle(processes_[slot].handle);
        processes_[slot]={};return true;
    }
    bool liveOwners(){
        for(unsigned i=0;i<4;++i){
            if(!state_->ledger.participants[i].generation)continue;
            auto& owner=state_->owners[i];auto& cached=processes_[i];
            if(cached.pid!=owner.pid || cached.created!=owner.created){
                if(cached.handle)CloseHandle(cached.handle);cached={};
                if(owner.pid)cached.handle=OpenProcess(SYNCHRONIZE|PROCESS_QUERY_LIMITED_INFORMATION,FALSE,owner.pid);
                cached.pid=owner.pid;cached.created=owner.created;
                if(!cached.handle || created(cached.handle)!=owner.created){if(!retire(i))return false;continue;}
            }
            if(!cached.handle || WaitForSingleObject(cached.handle,0)!=WAIT_TIMEOUT){if(!retire(i))return false;}
        }return true;
    }
    void close()noexcept{
        participant_.reset();for(auto& process:processes_)if(process.handle)CloseHandle(process.handle);
        if(state_)UnmapViewOfFile(state_);if(mapping_)CloseHandle(mapping_);if(poison_)CloseHandle(poison_);if(mutex_)CloseHandle(mutex_);
        state_=nullptr;mapping_=poison_=mutex_=nullptr;
    }
public:
    explicit SharedHostInput(const std::string& host,unsigned slot,InputInjector os={}):slot_(slot){
        if(slot>3 || host.empty() || host.size()>64 || host.find_first_not_of("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_-:")!=std::string::npos)throw std::invalid_argument("Invalid concurrent Host slot/identity");
        HANDLE token=nullptr;if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token))throw std::runtime_error("Cannot identify input owner");
        DWORD bytes=0;GetTokenInformation(token,TokenUser,nullptr,0,&bytes);std::vector<BYTE> data(bytes);
        if(!GetTokenInformation(token,TokenUser,data.data(),bytes,&bytes)){CloseHandle(token);throw std::runtime_error("Cannot read input owner");}CloseHandle(token);
        LPWSTR rawSid=nullptr;if(!ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(data.data())->User.Sid,&rawSid))throw std::runtime_error("Cannot scope input ledger");
        std::wstring sid(rawSid);LocalFree(rawSid);auto name=L"Local\\3TView.HostControl."+sid+L"."+std::wstring(host.begin(),host.end());
        auto sddl=L"D:P(A;;GA;;;SY)(A;;GA;;;"+sid+L")";PSECURITY_DESCRIPTOR descriptor=nullptr;
        if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(),SDDL_REVISION_1,&descriptor,nullptr))throw std::runtime_error("Cannot protect input ledger");
        SECURITY_ATTRIBUTES attributes{sizeof(SECURITY_ATTRIBUTES),descriptor,FALSE};
        mutex_=CreateMutexW(&attributes,FALSE,name.c_str());poison_=CreateEventW(&attributes,TRUE,FALSE,(name+L".poison").c_str());
        mapping_=CreateFileMappingW(INVALID_HANDLE_VALUE,&attributes,PAGE_READWRITE,0,4096,(name+L".shared-input-v1").c_str());LocalFree(descriptor);
        try{
            if(!mutex_ || !poison_ || !mapping_)throw std::runtime_error("Cannot open protected input ledger");
            auto user=reinterpret_cast<TOKEN_USER*>(data.data())->User.Sid;
            verifyInputObject(mutex_,user);verifyInputObject(poison_,user);verifyInputObject(mapping_,user);
            state_=static_cast<State*>(MapViewOfFile(mapping_,FILE_MAP_READ|FILE_MAP_WRITE,0,0,4096));if(!state_)throw std::runtime_error("Cannot map input ownership");
            if(!lock(2000))throw std::runtime_error("Input ownership barrier unavailable");
            const auto magic=state_->magic;
            if(!magic){*state_=State{};state_->magic=Magic;}
            ReleaseMutex(mutex_);if(magic && magic!=Magic)throw std::runtime_error("Input ledger version mismatch");
            participant_=std::make_unique<ConcurrentInputParticipant>(state_->ledger,slot,std::move(os));
        }catch(...){close();throw;}
    }
    bool acquire(){
        if(!lock(2000))return false;
        bool ready=WaitForSingleObject(poison_,0)==WAIT_TIMEOUT && liveOwners() && participant_->acquire();
        if(ready)state_->owners[slot_]={GetCurrentProcessId(),created(GetCurrentProcess())};
        ReleaseMutex(mutex_);return ready;
    }
    bool owns()const{return participant_->owns();} // Calling worker; mutation is under the shared mutex.
    bool healthy()const{return WaitForSingleObject(poison_,0)==WAIT_TIMEOUT;}
    void release(bool clean){
        if(!lock(2000)){SetEvent(poison_);return;}
        if(!clean || !participant_->release())poison();
        if(!participant_->owns())state_->owners[slot_]={};
        ReleaseMutex(mutex_);
    }
    InputInjector injector(){
        auto self=shared_from_this();InputInjector value;
        value.begin=[self](bool cleanup){
            // Ordinary contention is absorbed by the wider window; a hold this
            // long still means ownership cannot be verified, so it fails closed.
            if(!self->lock()){SetEvent(self->poison_);return false;}
            bool healthy=self->liveOwners() && WaitForSingleObject(self->poison_,0)==WAIT_TIMEOUT && !self->state_->ledger.poisoned;
            if(self->participant_->owns() && (healthy || cleanup))return true;
            ReleaseMutex(self->mutex_);return false;
        };
        value.end=[self]{if(self->state_->ledger.poisoned)self->poison();if(!ReleaseMutex(self->mutex_))SetEvent(self->poison_);};
        value.key=[self](WORD vk,bool down){return self->participant_->key(vk,down);};
        value.button=[self](int b,bool down){return self->participant_->button(b,down);};
        value.move=[self](POINT p){return self->participant_->move(p);};
        value.wheel=[self](int delta){return self->participant_->wheel(delta);};
        value.unicodePair=[self](WORD unit){return self->participant_->unicodePair(unit);};
        value.unicodeUp=[self](WORD unit){return self->participant_->unicodeUp(unit);};return value;
    }
    ~SharedHostInput(){if(participant_ && participant_->owns()){SetEvent(poison_);}close();}
};
}
