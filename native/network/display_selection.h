#pragma once
#include "shared.h"
namespace nova::net {
inline unsigned resolveDisplay(const std::vector<std::wstring>& list,const std::wstring& name,unsigned fallback){
    auto it=std::find(list.begin(),list.end(),name);
    return name.empty() || it==list.end()?fallback:static_cast<unsigned>(it-list.begin());
}
inline bool validDisplayEnvelope(const Json& m,const Json& grant){
    return m.contains("version") && m.at("version")==1 &&
        m.contains("sessionId") && m.at("sessionId")==grant.at("sessionId") &&
        m.contains("nonce") && m.at("nonce")==grant.at("nonce") &&
        m.contains("index") && m.at("index").is_number_unsigned() && m.at("index").get<uint64_t>()<32 &&
        m.contains("displayEpoch") && m.at("displayEpoch").is_number_unsigned() &&
        m.at("displayEpoch").get<uint64_t>()>0 && m.at("displayEpoch").get<uint64_t>()<=INT64_MAX;
}
}
