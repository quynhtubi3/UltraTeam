#pragma once
#include "shared.h"
#include <rtc/rtc.hpp>
#include <regex>
#ifdef NOVA_TURN_TLS_PILOT
#include "relay_pilot.h"
#endif
namespace nova::net {
// Validate before any credential-bearing signaling or desktop capture. Keep ICE,
// STUN, TURN, authentication and packet handling in the installed WebRTC stack.
inline std::vector<rtc::IceServer> configuredIceServers(const Json& config,bool udpOnly=true) {
    auto entries=config.value("iceServers",Json::array());
    if(!entries.is_array() || entries.size()>3)throw std::runtime_error("ICE configuration requires at most one STUN and two TURN servers");
    std::vector<rtc::IceServer> servers;unsigned stun=0,turn=0;
    for(const auto& entry:entries) {
        std::string url;
        try {url=entry.is_string()?entry.get<std::string>():entry.at("url").get<std::string>();}
        catch(...){throw std::runtime_error("Invalid ICE server entry; use a URL or url/username/password object");}
        if(url.empty() || url.size()>1024)throw std::runtime_error("Invalid ICE server URL length");
        // The library casts parsed ports to uint16_t. Reject overflow before that
        // cast, and never echo a credential-bearing URL in an exception or log.
        static const std::regex syntax(R"(^(?:(?:stun|turn|turns):)?(?:/{0,2})?(?:[^@/?#\s]+@)?(?:\[[0-9A-Fa-f:]+\]|[A-Za-z0-9.-]+)(?::([0-9]+))?(?:\?transport=(udp|tcp|tls))?$)",std::regex::icase);
        std::smatch match;
        if(!std::regex_match(url,match,syntax))throw std::runtime_error("Invalid ICE URL syntax (credentials omitted)");
        if(match[1].matched) {
            try {auto port=std::stoul(match[1].str());if(port==0 || port>65535)throw std::runtime_error("range");}
            catch(...){throw std::runtime_error("ICE port must be 1..65535");}
        }
        // In a turns URI, transport=tcp selects the underlying stream, not
        // plaintext TURN. libdatachannel otherwise overrides the TLS scheme.
        const bool secure=url.rfind("turns:",0)==0 || url.rfind("TURNS:",0)==0;
        if(match[2].matched){
            auto transport=match[2].str();
            if(transport!="udp" && transport!="tcp" && transport!="tls")
                throw std::runtime_error("Noncanonical ICE transport");
            if(secure){
                if(transport!="tcp")throw std::runtime_error("TURN TLS requires TCP");
                url.erase(url.find('?'));
            }else if(transport=="tls")throw std::runtime_error("TURN TLS requires a turns URI");
        }
        std::optional<rtc::IceServer> parsed;
        try {
            parsed.emplace(url);
            if(entry.is_object()) {
                if(entry.contains("username"))parsed->username=entry.at("username").get<std::string>();
                if(entry.contains("password"))parsed->password=entry.at("password").get<std::string>();
            }
        }catch(...){throw std::runtime_error("ICE server parsing failed (credentials omitted)");}
        if(parsed->hostname=="nova-tls.invalid" || parsed->hostname=="resume-tls.invalid")
            throw std::runtime_error("Reserved ICE transport marker");
        if(secure && parsed->relayType!=rtc::IceServer::RelayType::TurnTls)
            throw std::runtime_error("A TLS TURN URL must not override its transport to plaintext UDP/TCP");
        if(udpOnly && parsed->relayType!=rtc::IceServer::RelayType::TurnUdp)
            throw std::runtime_error("This libjuice build supports STUN/TURN over UDP only; TCP/TLS TURN is not available");
        if(parsed->type==rtc::IceServer::Type::Stun) {
            if(++stun>1)throw std::runtime_error("This build accepts one STUN server; additional STUN entries would be ignored");
            if(!parsed->username.empty() || !parsed->password.empty())throw std::runtime_error("STUN credentials are not supported by this configuration");
        } else {
            if(++turn>2)throw std::runtime_error("This build accepts at most two TURN servers");
            if(parsed->username.empty() || parsed->password.empty() || parsed->username.size()>512 || parsed->password.size()>512)
                throw std::runtime_error("Authenticated TURN requires bounded nonempty username and password");
        }
        servers.push_back(std::move(*parsed));
    }
    if(config.value("relayOnly",false) && !turn)throw std::runtime_error("Relay-only qualification requires an authenticated TURN server");
    return servers;
}
#ifdef NOVA_TURN_TLS_PILOT
// The server supplies each participant's own TLS credentials in a separate
// authenticated grant. Never reuse a UDP credential for a TLS endpoint.
inline void pilotIce(rtc::Configuration& rtc,RelayPilot mode,const Json& grant,bool recovering,unsigned retry=0) {
    if(mode==RelayPilot::Off || (mode==RelayPilot::Fallback && !recovering))return;
    auto tls=grant.value("turnTlsServers",Json::array());
    if(tls.empty() && mode!=RelayPilot::TlsOnly)return;
    if(!tls.is_array() || tls.empty() || tls.size()>2)throw std::runtime_error("Missing TURN TLS grant");
    for(const auto& entry:tls) {
        if(!entry.is_object() || !entry.contains("url") ||
           (entry.at("url")!="turns:turn.cloudflare.com:443?transport=tcp" &&
            entry.at("url")!="turns:turn.cloudflare.com:5349?transport=tcp"))
            throw std::runtime_error("Unexpected TURN TLS endpoint");
        for(const auto* key:{"username","password"}) {
            if(!entry.contains(key) || !entry.at(key).is_string())throw std::runtime_error("Missing TURN credential");
            for(unsigned char c:entry.at(key).get_ref<const std::string&>())
                if(c<33 || c>126)throw std::runtime_error("Invalid TURN credential");
        }
    }
    auto routes=configuredIceServers(Json{{"iceServers",tls},{"relayOnly",true}},false);
    if(routes.size()==2 && routes.front().port==routes.back().port)
        throw std::runtime_error("Duplicate TURN TLS endpoint");
    if(mode==RelayPilot::TlsOnly) {
        rtc.iceServers=std::move(routes);
        rtc.iceTransportPolicy=rtc::TransportPolicy::Relay;
        return;
    }
    // Two TURN slots: retain one UDP route and one TLS route alongside
    // STUN. Retry only with an alternate endpoint from this fresh grant;
    // move the complete entry so credentials cannot follow the wrong port.
    auto& servers=rtc.iceServers;
    const auto isTurn=[](const auto& s){return s.type==rtc::IceServer::Type::Turn;};
    auto first=std::find_if(servers.begin(),servers.end(),isTurn);
    if(first!=servers.end()){
        auto second=std::find_if(first+1,servers.end(),isTurn);
        if(second!=servers.end()){
            const bool rotate=recovering && retry%2 &&
                first->relayType==rtc::IceServer::RelayType::TurnUdp &&
                second->relayType==rtc::IceServer::RelayType::TurnUdp &&
                (first->hostname!=second->hostname || first->port!=second->port);
            if(rotate)std::iter_swap(first,second);
            servers.erase(second);
        }
    }
    const auto preferred=retry%2 ? 5349 : 443;
    servers.push_back(routes.back().port==preferred?routes.back():routes.front());
    // Private marker consumed by the pinned adapter only after validating
    // the exact Cloudflare URL above. Never sent to DNS or used as TLS SNI.
    if(recovering)servers.back().hostname="resume-tls.invalid";
}
#endif
}
