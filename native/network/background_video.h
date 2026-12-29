#pragma once
#include <cstdint>
namespace nova::net {
// Per transport attempt. A lost restore hint must never leave a stream throttled.
class BackgroundVideo {
    int64_t hiddenUntil=0,nextCapture=0;
public:
    void hint(bool hidden,int64_t now){
        hiddenUntil=hidden?now+3000000:0;
        if(!hidden)nextCapture=0;
    }
    bool waiting(int64_t now)const{
        return now<hiddenUntil && now<nextCapture;
    }
    bool due(int64_t now,bool keyframe){
        if(now>=hiddenUntil){nextCapture=0;return true;}
        if(!keyframe && now<nextCapture)return false;
        nextCapture=now+500000;
        return true;
    }
};
}
