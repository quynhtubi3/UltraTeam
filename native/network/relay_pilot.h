#pragma once
#include "relay_silence.h"
#include <rtc/rtc.hpp>
namespace nova::net {
enum class RelayPilot { Off, Fallback, TlsOnly, Adaptive };
inline RelayPilot relayPilot(const Json& config) {
    const auto mode=config.value("turnTlsPilot",std::string{});
    // Only the production endpoint can negotiate automatic fallback.
    // Test-only overrides below remain restricted to loopback.
    if(mode.empty()) return config.value("url",std::string{})=="wss://3tview.ezsoft.vn/ws"
        ? RelayPilot::Adaptive : RelayPilot::Off;
    const auto url=config.at("url").get<std::string>();
    if(url.rfind("wss://127.0.0.1:",0)!=0 && url.rfind("wss://localhost:",0)!=0)
        throw std::runtime_error("TURN TLS pilot requires local signaling");
    const auto start=url.find(':',6)+1;
    auto port=url.substr(start,url.find('/',start)-start);
    if(port.empty() || port.size()>5 || port.find_first_not_of("0123456789")!=std::string::npos ||
       !std::stoul(port) || std::stoul(port)>65535 || url.find('@')!=std::string::npos)
        throw std::runtime_error("Invalid local pilot endpoint");
    if(mode=="fallback") return RelayPilot::Fallback;
    if(mode=="tls-only") return RelayPilot::TlsOnly;
    throw std::runtime_error("Invalid TURN TLS pilot");
}
}
