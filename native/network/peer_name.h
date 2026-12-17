#pragma once
#include "shared.h"
namespace nova::net {
// Display metadata, never identity/authorization. Bound to the authenticated
// attempt's session and nonce; old peers ignore this optional telemetry type.
inline bool validPeerComputerName(const std::string& text){
    if(text.empty()||text.size()>255)return false;
    try{auto value=wide(text);if(value.empty()||value.size()>63)return false;
        for(wchar_t c:value)if(c<=32||(c>=127&&c<=159)||(c>=0x202a&&c<=0x202e)||(c>=0x2066&&c<=0x2069)||c==0x200e||c==0x200f)return false;
        return true;
    }catch(...){return false;}
}
inline std::string localPeerComputerName(){
    wchar_t name[MAX_COMPUTERNAME_LENGTH+1]{};DWORD count=MAX_COMPUTERNAME_LENGTH+1;
    if(!GetComputerNameW(name,&count)||!count)return {};
    auto size=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,name,count,nullptr,0,nullptr,nullptr);
    if(size<=0)return {};std::string text(size,'\0');
    if(WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,name,count,text.data(),size,nullptr,nullptr)!=size||!validPeerComputerName(text))return {};
    return text;
}
inline std::optional<std::string> receivePeerComputerName(const Json& m,const Json& approval){
    try{
        if(m.value("version",0)!=1||m.value("sessionId",std::string{})!=approval.at("sessionId").get<std::string>()||m.value("nonce",std::string{})!=approval.at("nonce").get<std::string>()||!m.contains("name")||!m.at("name").is_string())return {};
        const auto name=m.at("name").get<std::string>();if(validPeerComputerName(name))return name;
    }catch(...){ }return {};
}
}
