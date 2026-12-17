#pragma once
#include "media.h"
#include <rtc/rtc.hpp>
#include <set>
namespace nova::net {
struct RecoveryCounters {
    std::atomic<uint64_t> nackMessages=0,nackPackets=0,repaired=0,unrecoverable=0,late=0,maxPackets=0,maxBytes=0,repairUs=0,maxRepairUs=0;
    std::atomic<uint64_t> queued=0;
};
// A bounded ordering adapter around library RTP metadata/RTCP serialization. The
// library still owns packetization, SRTP, RTCP parsing and H264 reassembly.
class RtpRepair {
    std::mutex mutex_;
    std::map<int64_t,rtc::message_ptr> pending_;
    std::map<int64_t,int64_t> requested_;
    std::set<uint32_t> damaged_;
    std::deque<uint32_t> damagedOrder_;
    bool initialized_=false;
    int64_t expected_=0,gapSince_=0,lastNack_=0;
    uint32_t lastTimestamp_=0;size_t bytes_=0;
    void damage(uint32_t timestamp){if(damaged_.insert(timestamp).second)damagedOrder_.push_back(timestamp);if(damagedOrder_.size()>8){damaged_.erase(damagedOrder_.front());damagedOrder_.pop_front();}}
public:
    RecoveryCounters counters;
    bool damaged(uint32_t timestamp){std::lock_guard lock(mutex_);return damaged_.count(timestamp)!=0;}
    void incoming(rtc::message_vector& messages,const rtc::message_callback& send,int64_t now,const std::function<void()>& invalidate) {
        std::lock_guard lock(mutex_);rtc::message_vector ready;
        for(auto& packet:messages) {
            if(packet->type==rtc::Message::Control){ready.push_back(packet);continue;}
            if(packet->size()<sizeof(rtc::RtpHeader))continue;
            auto rtp=reinterpret_cast<const rtc::RtpHeader*>(packet->data());
            if(rtp->version()!=2 || rtp->getSize()>packet->size() ||
               (rtp->extension() && rtp->getSize()+sizeof(rtc::RtpExtensionHeader)>packet->size()) ||
               rtp->getSize()+rtp->getExtensionHeaderSize()>packet->size())continue;
            if(!initialized_){expected_=rtp->seqNumber();initialized_=true;}
            auto index=expected_+static_cast<int16_t>(rtp->seqNumber()-static_cast<uint16_t>(expected_));
            if(index<expected_){++counters.late;continue;}
            if(index-expected_>1024 || pending_.size()>=512 || bytes_+packet->size()>2*1024*1024) {
                damage(lastTimestamp_);damage(rtp->timestamp());invalidate();++counters.unrecoverable;
                pending_.clear();requested_.clear();bytes_=0;expected_=index;gapSince_=0;
            }
            if(pending_.emplace(index,packet).second){bytes_+=packet->size();auto request=requested_.find(index);if(request!=requested_.end()){++counters.repaired;auto elapsed=static_cast<uint64_t>(now-request->second);counters.repairUs+=elapsed;counters.maxRepairUs=std::max<uint64_t>(counters.maxRepairUs,elapsed);requested_.erase(request);}}
        }
        counters.maxPackets=std::max<uint64_t>(counters.maxPackets,pending_.size());
        counters.maxBytes=std::max<uint64_t>(counters.maxBytes,bytes_);
        auto release=[&]{while(!pending_.empty() && pending_.begin()->first==expected_) {
            auto packet=pending_.begin()->second;bytes_-=packet->size();lastTimestamp_=reinterpret_cast<const rtc::RtpHeader*>(packet->data())->timestamp();
            ready.push_back(std::move(packet));pending_.erase(pending_.begin());requested_.erase(expected_++);
        }};
        auto before=expected_;release();if(expected_!=before)gapSince_=0;
        if(!pending_.empty()) {
            if(!gapSince_)gapSince_=now;
            if(now-gapSince_>=100000) {
                damage(lastTimestamp_);damage(reinterpret_cast<const rtc::RtpHeader*>(pending_.begin()->second->data())->timestamp());
                invalidate();counters.unrecoverable+=pending_.begin()->first-expected_;
                expected_=pending_.begin()->first;requested_.clear();gapSince_=0;release();
            } else if(!lastNack_ || now-lastNack_>=20000) {
                std::vector<uint16_t> missing;
                for(auto seq=expected_;seq<pending_.rbegin()->first && missing.size()<64;++seq)
                    if(!pending_.count(seq)){missing.push_back(static_cast<uint16_t>(seq));requested_.emplace(seq,now);}
                if(!missing.empty()) {
                    auto feedback=rtc::make_message(rtc::RtcpNack::Size(static_cast<unsigned>(missing.size())),rtc::Message::Control);
                    auto nack=reinterpret_cast<rtc::RtcpNack*>(feedback->data());
                    nack->preparePacket(reinterpret_cast<const rtc::RtpHeader*>(pending_.begin()->second->data())->ssrc(),static_cast<unsigned>(missing.size()));
                    for(size_t i=0;i<missing.size();++i){nack->parts[i].setPid(missing[i]);nack->parts[i].setBlp(0);}
                    ++counters.nackMessages;counters.nackPackets+=missing.size();lastNack_=now;send(feedback);
                }
            }
        } else {gapSince_=0;requested_.clear();}
        messages.swap(ready);
        counters.queued=pending_.size();
    }
};
}
