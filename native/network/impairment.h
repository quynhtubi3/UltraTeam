#pragma once
#include "shared.h"
#include <rtc/rtc.hpp>
namespace nova::net {
// Test-only synthetic impairment BEFORE SRTP, including retransmissions. No fake
// video source or alternate transport. Library callbacks perform real encrypted sends.
class Impairment final:public rtc::MediaHandler {
    struct Job {rtc::message_ptr packet;rtc::message_callback send;};
    std::mutex mutex_;std::condition_variable changed_;std::multimap<int64_t,Job> jobs_;
    std::thread worker_;bool stopped_=false;size_t bytes_=0;
    unsigned loss_,burst_,delay_,jitter_,blackoutStart_,blackoutDuration_;uint64_t count_=0;int64_t began_=0;
public:
    std::atomic_bool allowed=true,failed=false;
    std::atomic<int64_t> notAfterUs=INT64_MAX;
    std::atomic<uint64_t> dropped=0,sent=0,wireBytes=0,retransmitted=0,nackReceived=0,maxQueued=0;
    std::atomic<uint64_t> queued=0;
    std::atomic<uint64_t> dispatchCpuUs=0;
    explicit Impairment(const Json& config):loss_(config.value("testLossPercent",0u)),burst_(config.value("testBurstLength",1u)),delay_(config.value("testDelayMs",0u)),jitter_(config.value("testJitterMs",0u)),blackoutStart_(config.value("testBlackoutStartMs",0u)),blackoutDuration_(config.value("testBlackoutDurationMs",0u)) {
        if(loss_>5 || burst_<1 || burst_>10 || delay_>200 || jitter_>100 || blackoutDuration_>5000)throw std::runtime_error("Test impairment bounds exceeded");
        if(!delay_ && !jitter_)return; // No extra scheduling thread for the normal media path.
        worker_=std::thread([this]{nameThread(L"impairment-worker");std::unique_lock lock(mutex_);while(!stopped_) {
            if(jobs_.empty()){changed_.wait(lock,[&]{return stopped_ || !jobs_.empty();});continue;}
            auto now=microseconds();if(jobs_.begin()->first>now){changed_.wait_for(lock,std::chrono::microseconds(jobs_.begin()->first-now));continue;}
            auto job=std::move(jobs_.begin()->second);bytes_-=job.packet->size();jobs_.erase(jobs_.begin());queued=jobs_.size();lock.unlock();
            try{if(allowed && microseconds()<notAfterUs){auto start=microseconds();job.send(job.packet);dispatchCpuUs+=microseconds()-start;++sent;wireBytes+=job.packet->size();}}catch(...){failed=true;}
            lock.lock();
        }});
    }
    void stop(){allowed=false;{std::lock_guard lock(mutex_);stopped_=true;jobs_.clear();bytes_=0;queued=0;}changed_.notify_all();if(worker_.joinable())worker_.join();}
    ~Impairment(){stop();}
    void forward(rtc::message_ptr packet,const rtc::message_callback& send,bool retransmit=false) {
        if(!allowed || microseconds()>=notAfterUs)return;
        if(retransmit)++retransmitted;
        auto now=microseconds();int delay=0;
        {std::lock_guard lock(mutex_);if(stopped_)return;if(!began_)began_=now;++count_;
            bool drop=loss_ && (count_*loss_)%(100ULL*burst_)<uint64_t(loss_)*burst_;
            if(drop || (blackoutDuration_ && now-began_>=int64_t(blackoutStart_)*1000 && now-began_<int64_t(blackoutStart_+blackoutDuration_)*1000)){++dropped;return;}
            delay=std::max(0,int(delay_)+(jitter_?(count_%2?int(jitter_):-int(jitter_)):0));
            if(delay) {
                if(jobs_.size()>=1024 || bytes_+packet->size()>2*1024*1024){++dropped;return;}
                bytes_+=packet->size();jobs_.emplace(now+int64_t(delay)*1000,Job{packet,send});queued=jobs_.size();maxQueued=std::max<uint64_t>(maxQueued,jobs_.size());changed_.notify_all();return;
            }
        }
        if(allowed && microseconds()<notAfterUs){auto start=microseconds();send(packet);dispatchCpuUs+=microseconds()-start;++sent;wireBytes+=packet->size();}
    }
    void outgoing(rtc::message_vector& messages,const rtc::message_callback& send)override {
        rtc::message_vector control;for(auto& p:messages){if(p->type==rtc::Message::Control)control.push_back(p);else forward(p,send);}messages.swap(control);
    }
};
class NackHistory final:public rtc::MediaHandler {
    rtc::RtcpNackResponder responder_{2048};std::shared_ptr<Impairment> output_;
public:
    explicit NackHistory(std::shared_ptr<Impairment> output):output_(std::move(output)){}
    void outgoing(rtc::message_vector& messages,const rtc::message_callback& send)override{responder_.outgoing(messages,send);}
    void incoming(rtc::message_vector& messages,const rtc::message_callback& send)override {
        responder_.incoming(messages,[&](rtc::message_ptr packet){++output_->nackReceived;output_->forward(packet,send,true);});
    }
};
}
