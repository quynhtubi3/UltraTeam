#pragma once
#include <windows.h>
#include <aclapi.h>
#include <memory>
#include <vector>
#include <stdexcept>
namespace nova::net {
// Create* ignores SECURITY_ATTRIBUTES for existing named objects. Reject a
// pre-created, foreign-owned or broadly writable object before mapping keys.
inline void verifyInputObject(HANDLE object,PSID user){
    HANDLE rawToken=nullptr;if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&rawToken))throw std::runtime_error("Untrusted shared input object");
    struct TokenCloser{void operator()(void* value)const{if(value)CloseHandle(value);}};
    std::unique_ptr<void,TokenCloser> token(rawToken);
    DWORD bytes=0;GetTokenInformation(rawToken,TokenOwner,nullptr,0,&bytes);std::vector<BYTE> tokenOwner(bytes);
    if(!bytes || !GetTokenInformation(rawToken,TokenOwner,tokenOwner.data(),bytes,&bytes))throw std::runtime_error("Untrusted shared input object");
    BYTE system[SECURITY_MAX_SID_SIZE]{};DWORD size=sizeof(system);
    if(!CreateWellKnownSid(WinLocalSystemSid,nullptr,system,&size))throw std::runtime_error("Untrusted shared input object");
    PSECURITY_DESCRIPTOR descriptor=nullptr;PSID owner=nullptr;PACL dacl=nullptr;
    const auto result=GetSecurityInfo(object,SE_KERNEL_OBJECT,OWNER_SECURITY_INFORMATION|DACL_SECURITY_INFORMATION,&owner,nullptr,&dacl,nullptr,&descriptor);
    std::unique_ptr<void,decltype(&LocalFree)> holder(descriptor,&LocalFree);
    SECURITY_DESCRIPTOR_CONTROL control=0;DWORD revision=0;
    auto defaultOwner=reinterpret_cast<TOKEN_OWNER*>(tokenOwner.data())->Owner;
    if(result!=ERROR_SUCCESS || !owner || !IsValidSid(owner) || !dacl || !dacl->AceCount ||
       (!EqualSid(owner,user) && !EqualSid(owner,system) && !EqualSid(owner,defaultOwner)) ||
       !GetSecurityDescriptorControl(descriptor,&control,&revision) || !(control&SE_DACL_PROTECTED))throw std::runtime_error("Untrusted shared input object");
    for(DWORD index=0;index<dacl->AceCount;++index){
        void* raw=nullptr;if(!GetAce(dacl,index,&raw))throw std::runtime_error("Untrusted shared input object");
        auto* ace=static_cast<ACCESS_ALLOWED_ACE*>(raw);
        if(ace->Header.AceType!=ACCESS_ALLOWED_ACE_TYPE || (ace->Header.AceFlags&INHERITED_ACE))throw std::runtime_error("Untrusted shared input object");
        auto sid=reinterpret_cast<PSID>(&ace->SidStart);
        if(!IsValidSid(sid) || (!EqualSid(sid,user) && !EqualSid(sid,system)))throw std::runtime_error("Untrusted shared input object");
    }
}
}
