#pragma once
#include <windows.h>
#include <sddl.h>
#include <string>
#include <vector>
#include <stdexcept>
#include "concurrent_input_state.h"
namespace nova::net {
// Inter-process gate for isolated host workers on the same interactive user.
// The shared poison event makes abandonment/rejected key-up fail closed.
class HostControlLease {
    HANDLE mutex_=nullptr,poison_=nullptr;bool owned_=false;
    std::wstring name_;
    bool sharedQuiescent(){
        HANDLE map=OpenFileMappingW(FILE_MAP_READ,FALSE,(name_+L".shared-input-v1").c_str());
        if(!map)return GetLastError()==ERROR_FILE_NOT_FOUND;
        auto* state=static_cast<const ConcurrentInputStorage*>(MapViewOfFile(map,FILE_MAP_READ,0,0,4096));bool idle=false;
        if(state){idle=state->magic==0 || state->magic==ConcurrentInputMagic;if(idle && state->magic)for(const auto& p:state->ledger.participants)if(p.generation)idle=false;UnmapViewOfFile(state);}CloseHandle(map);return idle;
    }
public:
    explicit HostControlLease(const std::string& host){
        if(host.empty() || host.size()>64 || host.find_first_not_of("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_-:")!=std::string::npos)throw std::runtime_error("Invalid control lease identity");
        HANDLE token=nullptr;if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token))throw std::runtime_error("Cannot identify control lease owner");
        DWORD bytes=0;GetTokenInformation(token,TokenUser,nullptr,0,&bytes);std::vector<unsigned char> data(bytes);
        if(!GetTokenInformation(token,TokenUser,data.data(),bytes,&bytes)){CloseHandle(token);throw std::runtime_error("Cannot read control lease owner");}CloseHandle(token);
        LPWSTR sid=nullptr;if(!ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(data.data())->User.Sid,&sid))throw std::runtime_error("Cannot scope control lease");
        std::wstring user(sid);LocalFree(sid);
        std::wstring name=L"Local\\3TView.HostControl."+user+L"."+std::wstring(host.begin(),host.end());
        name_=name;
        std::wstring sddl=L"D:P(A;;GA;;;SY)(A;;GA;;;"+user+L")";PSECURITY_DESCRIPTOR descriptor=nullptr;
        if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(),SDDL_REVISION_1,&descriptor,nullptr))throw std::runtime_error("Cannot protect control lease");
        SECURITY_ATTRIBUTES attributes{sizeof(SECURITY_ATTRIBUTES),descriptor,FALSE};
        mutex_=CreateMutexW(&attributes,FALSE,name.c_str());poison_=CreateEventW(&attributes,TRUE,FALSE,(name+L".poison").c_str());LocalFree(descriptor);
        if(!mutex_ || !poison_){if(mutex_)CloseHandle(mutex_);if(poison_)CloseHandle(poison_);throw std::runtime_error("Cannot open protected control lease");}
    }
    HostControlLease(const HostControlLease&)=delete;HostControlLease& operator=(const HostControlLease&)=delete;
    bool acquire(){
        if(owned_)return true;
        if(WaitForSingleObject(poison_,0)!=WAIT_TIMEOUT)throw std::runtime_error("Control cleanup unverified; host review required");
        DWORD result=WaitForSingleObject(mutex_,0);
        if(result==WAIT_TIMEOUT)return false;
        if(result==WAIT_ABANDONED){SetEvent(poison_);ReleaseMutex(mutex_);throw std::runtime_error("Abandoned controller; host review required");}
        if(result!=WAIT_OBJECT_0)throw std::runtime_error("Control lease wait failed");
        owned_=true;
        if(WaitForSingleObject(poison_,0)!=WAIT_TIMEOUT){release(false);throw std::runtime_error("Control lease poisoned");}
        if(!sharedQuiescent()){ReleaseMutex(mutex_);owned_=false;return false;}
        return true;
    }
    bool owns()const noexcept{return owned_;} // Mutex-owning worker thread only.
    void release(bool inputReleased){
        if(!owned_)return;
        if(!inputReleased)SetEvent(poison_);
        if(!ReleaseMutex(mutex_)){SetEvent(poison_);throw std::runtime_error("Cannot release controller lease");}
        owned_=false;
    }
    ~HostControlLease(){if(owned_){SetEvent(poison_);ReleaseMutex(mutex_);}CloseHandle(poison_);CloseHandle(mutex_);}
};
}
