#pragma once
#include "shared.h"
#include <limits>
namespace nova::net {
// Session-bound text only. No paths, commands, markup or durable history.
// All calls (including SCTP callbacks) fence against the current local epoch.
class ChatBridge {
    std::mutex mutex_;
    uint64_t epoch_=0,sendSequence_=0,receivedSequence_=0;
    bool active_=false,ackPending_=false;
    int64_t expiresUs_=0;
    std::string session_,nonce_;
    struct Outgoing {std::string text,roomSender;bool roomCopy;};
    std::deque<Outgoing> outbound_;
    std::deque<Json> inbound_;
    std::deque<int64_t> sentAt_,receivedAt_,dispatchedAt_;
    static bool rate(std::deque<int64_t>& times,int64_t now,size_t maximum=5){
        while(!times.empty() && now-times.front()>=1000000)times.pop_front();
        if(times.size()>=maximum)return false;times.push_back(now);return true;
    }
public:
    static constexpr size_t MaximumTextBytes=2048,MaximumQueued=16;
    static bool validText(const std::string& text){
        if(text.empty() || text.size()>MaximumTextBytes)return false;
        for(unsigned char c:text)if((c<32 && c!='\n' && c!='\t') || c==127)return false;
        return MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,text.data(),static_cast<int>(text.size()),nullptr,0)>0;
    }
    void renew(uint64_t epoch,int64_t oldUntil,int64_t next){
        std::lock_guard lock(mutex_);
        if(active_ && epoch && epoch==epoch_ && expiresUs_==oldUntil && microseconds()<oldUntil && next>oldUntil)
            expiresUs_=next;
    }
    uint64_t open(std::string session,std::string nonce,int64_t expiresUs=std::numeric_limits<int64_t>::max()){
        std::lock_guard lock(mutex_);++epoch_;session_=std::move(session);nonce_=std::move(nonce);
        expiresUs_=expiresUs;
        sendSequence_=receivedSequence_=0;outbound_.clear();inbound_.clear();sentAt_.clear();receivedAt_.clear();dispatchedAt_.clear();active_=true;ackPending_=false;return epoch_;
    }
    void close(){std::lock_guard lock(mutex_);active_=false;expiresUs_=0;outbound_.clear();inbound_.clear();session_.clear();nonce_.clear();ackPending_=false;}
    bool submit(uint64_t epoch,const std::string& text,int64_t now,bool roomCopy=false,std::string roomSender={}){
        std::lock_guard lock(mutex_);
        if(!active_ || now>=expiresUs_ || epoch!=epoch_ || !validText(text) || outbound_.size()>=MaximumQueued || !rate(sentAt_,now))return false;
        if(roomSender.size()>128 || (!roomSender.empty() && !validText(roomSender)))return false;
        outbound_.push_back({text,std::move(roomSender),roomCopy});return true;
    }
    std::optional<Json> outgoing(uint64_t epoch,int64_t now=microseconds()){
        std::lock_guard lock(mutex_);if(!active_ || now>=expiresUs_ || epoch!=epoch_ || outbound_.empty() || !rate(dispatchedAt_,now))return {};
        auto item=std::move(outbound_.front());outbound_.pop_front();
        Json packet={{"v",1},{"type","chat"},{"sessionId",session_},{"nonce",nonce_},{"sequence",++sendSequence_},{"text",std::move(item.text)}};
        if(item.roomCopy)packet["roomSender"]=std::move(item.roomSender);
        return packet;
    }
    bool receive(uint64_t epoch,const std::string& bytes,int64_t now){
        if(bytes.size()>8192)return false;
        try{
            auto value=Json::parse(bytes,[](int depth,Json::parse_event_t,Json&){if(depth>4)throw std::runtime_error("Chat depth");return true;});
            if(!value.is_object() || value.value("v",0)!=1)return false;
            std::lock_guard lock(mutex_);
            if(!active_ || now>=expiresUs_ || epoch!=epoch_ || value.value("sessionId",std::string{})!=session_ || value.value("nonce",std::string{})!=nonce_)return false;
            const auto type=value.value("type",std::string{});
            if(type=="chat-ack"){
                if(!value.contains("sequence") || !value.at("sequence").is_number_unsigned())return false;
                const auto sequence=value.at("sequence").get<uint64_t>();
                if(sequence==0 || sequence>sendSequence_ || inbound_.size()>=MaximumQueued || !rate(receivedAt_,now,20))return false;
                inbound_.push_back({{"type","chat-delivered"},{"sequence",sequence},{"chatEpoch",epoch_}});return true;
            }
            if(type!="chat" || !value.contains("sequence") || !value.at("sequence").is_number_unsigned() ||
               value.at("sequence").get<uint64_t>()!=receivedSequence_+1 || !value.contains("text") || !value.at("text").is_string() ||
               !validText(value.at("text").get_ref<const std::string&>()) || inbound_.size()>=MaximumQueued || !rate(receivedAt_,now,20))return false;
            Json event={{"type","chat-message"},{"local",false},{"text",value.at("text")},{"chatEpoch",epoch_}};
            if(value.contains("roomSender")){
                if(!value.at("roomSender").is_string())return false;
                const auto& sender=value.at("roomSender").get_ref<const std::string&>();
                if(sender.size()>128 || (!sender.empty() && !validText(sender)))return false;
                event["roomSender"]=sender;
            }
            event["sequence"]=++receivedSequence_;ackPending_=true;inbound_.push_back(std::move(event));return true;
        }catch(const std::exception&){return false;}
    }
    std::optional<Json> acknowledgement(uint64_t epoch){
        std::lock_guard lock(mutex_);if(!active_ || epoch!=epoch_ || !ackPending_ || receivedSequence_==0)return {};
        ackPending_=false;
        return Json{{"v",1},{"type","chat-ack"},{"sessionId",session_},{"nonce",nonce_},{"sequence",receivedSequence_}};
    }
    std::optional<Json> incoming(uint64_t epoch,int64_t now=microseconds()){
        std::lock_guard lock(mutex_);if(!active_ || now>=expiresUs_ || epoch!=epoch_ || inbound_.empty())return {};
        auto result=std::move(inbound_.front());inbound_.pop_front();return result;
    }
};
inline ChatBridge chatBridge;
struct ChatSessionScope {
    ChatSessionScope(){chatBridge.close();}
    ~ChatSessionScope(){chatBridge.close();publishDesktop({{"type","chat-state"},{"ready",false},{"chatEpoch",0}});}
};
}
