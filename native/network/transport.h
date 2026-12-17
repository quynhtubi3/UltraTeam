#pragma once
#include "media.h"
#include "signaling.h"
#include <rtc/rtc.hpp>
namespace nova::net {
inline constexpr size_t MediaMtu=1200;
// SCTP/DTLS record size for the data channels. Measured on the loopback bench
// at ~11.2 MiB/s versus ~9.4 MiB/s at 1200 because fewer DTLS records are
// encrypted per byte; media stays at MediaMtu so live video is unaffected.
inline constexpr size_t DataMtu=1400;
// RTP header + worst negotiated SRTP tag + UDP + IPv6 headers, with no RTP extensions.
inline constexpr size_t H264FragmentBytes=MediaMtu-12-16-8-40;
void runNetwork(HWND window,const Json& config,Options options,std::atomic_bool& stop);
}
