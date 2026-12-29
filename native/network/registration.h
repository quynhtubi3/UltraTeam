#pragma once
#include "shared.h"
namespace nova::net {
inline Json registrationMessage(const Json& config,const Json* proof){
    if(proof){
        Json request=*proof;
        request["type"]="lease-proof";
        request["deviceId"]=config.at("deviceId");
        request["token"]=config.at("token");
        return request;
    }
    Json registration={{"type","register"},{"deviceId",config.at("deviceId")},{"token",config.at("token")},{"chatProtocol",1},{"sessionLeaseProtocol",1},{"streamRenewal",true}};
    if(config.value("controlHandoffProtocol",0)==1)registration["controlHandoffProtocol"]=1;
    if(config.value("viewerRoomProtocol",0)==2)registration["viewerRoomProtocol"]=2;
    if(config.value("roleInviteProtocol",0)==2){registration["roleInviteProtocol"]=1;registration["roleReverseProtocol"]=1;}
    if(config.value("concurrentInputProtocol",0)==1)registration["concurrentInputProtocol"]=1;
    if(config.at("role")=="host" && config.value("passwordAccessProtocol",0)==1){registration["passwordAccessProtocol"]=1;registration["passwordAccessEnabled"]=config.value("passwordAccessEnabled",false);}
    if(config.contains("hostPoolProtocol")){registration["hostPoolProtocol"]=config.at("hostPoolProtocol");registration["hostSlot"]=config.at("hostSlot");}
#ifdef NOVA_TURN_TLS_PILOT
    if(relayPilot(config)!=RelayPilot::Off)registration["turnTlsProtocol"]=1;
#endif
    return registration;
}
}
