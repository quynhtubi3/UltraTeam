#pragma once
#include "common.h"
namespace nova {
enum class Profile { Balanced, LowLatency, HighQuality };
inline const char* profileName(Profile p) {
    switch(p) { case Profile::LowLatency:return "low-latency"; case Profile::HighQuality:return "high-quality"; default:return "balanced"; }
}
inline Profile parseProfile(const std::wstring& value) {
    if(value==L"balanced") return Profile::Balanced;
    if(value==L"low-latency") return Profile::LowLatency;
    if(value==L"high-quality") return Profile::HighQuality;
    throw std::invalid_argument("Unknown profile: balanced, low-latency, high-quality");
}
struct ProfileSpec { UINT width,height,fps,bitrate; bool native; };
inline ProfileSpec profileSpec(Profile p) {
    if(p==Profile::LowLatency) return {1280,720,60,6000000,false};
    if(p==Profile::HighQuality) return {0,0,30,16000000,true};
    return {1920,1080,30,8000000,false};
}
}
