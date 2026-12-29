#pragma once
#include <algorithm>
#include <cstdint>
#include <deque>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>

namespace nova::net {
// A microphone block is 320 PCM16 samples (20 ms). An empty payload
// deliberately ends that speaker's stream. Keep it through both IPC hops.
class RoomMediaQueue {
public:
    struct Frame {
        std::string text;
        uint64_t epoch;
        int64_t arrived;
        int speaker; // -1 for camera and status
        bool stop;
    };
    static constexpr int64_t maxVoiceAgeUs=80000;
    static int speaker(std::string_view text){
        if(text.size()<4 || !text.starts_with("1:") || text[2]<'0' || text[2]>'9')return -1;
        if(text[3]==':')return text[2]-'0';
        if(text.size()>=5 && text[2]=='1' && text[3]>='0' && text[3]<='2' && text[4]==':')
            return 10+text[3]-'0';
        return -1;
    }
private:
    std::mutex lock_;
    std::deque<Frame> queue_;
    static constexpr size_t limit=24;
    void expire(int64_t now){
        std::erase_if(queue_,[&](const Frame& f){
            return f.speaker>=0 && !f.stop && now-f.arrived>=maxVoiceAgeUs;
        });
    }
public:
    bool push(std::string text,uint64_t epoch,int64_t now){
        if(text.size()<4 || text.size()>14000)return false;
        const int slot=speaker(text);
        const size_t prefix=slot>=10?5:4;
        if(slot<0 && !text.starts_with("2:"))return false;
        if(slot>=0 && text.size()!=prefix && text.size()!=prefix+856)return false;
        if(text.find_first_not_of("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ+/=:")!=std::string::npos)return false;
        const bool stop=slot>=0 && text.size()==prefix;
        std::lock_guard guard(lock_);
        expire(now);
        if(slot>=0){
            auto same=[&](const Frame& f){return f.epoch==epoch && f.speaker==slot;};
            if(stop)std::erase_if(queue_,same);
            else{
                auto pcm=[&](const Frame& f){return same(f) && !f.stop;};
                if(std::count_if(queue_.begin(),queue_.end(),pcm)>=3)
                    queue_.erase(std::find_if(queue_.begin(),queue_.end(),pcm));
            }
        }
        if(queue_.size()>=limit){
            if(slot<0)return false;
            auto victim=std::find_if(queue_.begin(),queue_.end(),[](const Frame& f){return f.speaker<0;});
            if(victim==queue_.end())victim=std::find_if(queue_.begin(),queue_.end(),[](const Frame& f){return !f.stop;});
            if(victim==queue_.end())return false;
            queue_.erase(victim);
        }
        queue_.push_back({std::move(text),epoch,now,slot,stop});
        return true;
    }
    std::optional<Frame> pop(int64_t now){
        std::lock_guard guard(lock_);
        if(queue_.empty())return {};
        expire(now);
        if(queue_.empty())return {};
        auto next=std::move(queue_.front());queue_.pop_front();return next;
    }
    void clearVoice(){
        std::lock_guard guard(lock_);
        std::erase_if(queue_,[](const Frame& f){return f.speaker>=0;});
    }
    void clear(){std::lock_guard guard(lock_);queue_.clear();}
};
}
