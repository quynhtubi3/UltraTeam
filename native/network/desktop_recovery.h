#pragma once
#include "shared.h"
#include <string_view>
namespace nova::net {
// Use existing bounded authenticated resume; never capture secure desktop,
// extend a lease, revive revocation or treat retry as OS key-up evidence.
inline bool retryDesktopCaptureError(const Error& error,bool host,bool approved,bool revoked,int64_t until,int64_t now){
    if(!host||!approved||revoked||now>=until)return false;
    const std::string_view operation=error.what();
    if(operation!="AcquireNextFrame"&&operation!="DuplicateOutput"&&operation!="GetFrameMoveRects"&&operation!="GetFrameDirtyRects")return false;
    return error.hr==DXGI_ERROR_ACCESS_LOST||error.hr==E_ACCESSDENIED||error.hr==DXGI_ERROR_SESSION_DISCONNECTED;
}
}
