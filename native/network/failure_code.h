#pragma once
#include <exception>
#include <string_view>
#include "shared.h"
namespace nova::net {
inline thread_local const char* lastFailureStage="session";
template<class F> decltype(auto) diagnoseStage(const char* stage,F&& operation){
    try{return operation();}catch(...){if(std::string_view(lastFailureStage)=="session")lastFailureStage=stage;throw;}
}
// Exact allowlist: never forward arbitrary exception text, paths, SDP or tokens
// through the owner pipe/customer diagnostics.
inline const char* desktopFailureCode(std::exception_ptr failure) noexcept {
    try {if(failure)std::rethrow_exception(failure);}
    catch(const std::exception& error) {
        const std::string_view text=error.what();
        if(text=="WebRTC connection timeout")return "ice-timeout";
        if(text=="Video startup timeout")return "video-startup-timeout";
        if(text=="Video recovery timeout: source is encoding but viewer cannot decode/present")return "video-recovery-timeout";
        if(text=="No authorized SPS/PPS before negotiation deadline")return "encoder-startup-timeout";
        if(text=="No compatible H264 encoder")return "encoder-unavailable";
        if(text=="Registration retry budget exhausted")return "registration-retries-exhausted";
        if(text=="Incorrect session password")return "pin-incorrect";
        if(text=="Expired session password")return "pin-expired";
        if(text=="Session password cooldown")return "pin-cooldown";
        if(text=="Session password rejected")return "pair-rejected";
        if(text=="Authentication timeout")return "authentication-timeout";
        if(text=="Concurrent input cleanup unverified; close sharing and review Host" || text=="Concurrent input ownership unavailable")return "input-cleanup-unverified";
        if(text=="Untrusted shared input object")return "input-cleanup-unverified";
        if(text=="DTLS peer fingerprint mismatch" || text=="SHA256 peer fingerprint required")return "peer-identity-rejected";
    }catch(...){}
    return "session-failed";
}
inline Json desktopFailureEvent(std::exception_ptr failure,const char* stage){
    Json value={{"type","failure"},{"code",desktopFailureCode(failure)}};
    const std::string_view name=stage;
    if(name=="session" || name=="host-initialize" || name=="host-first-frame" || name=="host-encode" || name=="viewer-initialize" || name=="peer-create")value["stage"]=stage;
    try{if(failure)std::rethrow_exception(failure);}catch(const nova::Error& error){value["hresult"]=static_cast<uint32_t>(error.hr);}catch(...){}
    return value;
}
}
