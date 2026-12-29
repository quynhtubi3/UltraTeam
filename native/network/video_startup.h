#pragma once
#include <cstdint>
namespace nova::net {
// Monotonic microseconds. Independent of the optional diagnostic data channel.
inline bool videoStartupExpired(int64_t connectedAt,int64_t now,uint64_t decoded) noexcept {
    return decoded==0 && connectedAt>0 && now>=connectedAt && now-connectedAt>=15000000;
}
// A resumed DTLS peer may deliver no RTP even before the first renewal.
// Share a single retry per lease generation across replacement peers.
class RenewedVideoRetry {
    uint64_t lastGeneration_=0;
    bool used_=false;
public:
    bool take(uint64_t generation,bool previouslyPresented,uint64_t receivedPackets,bool resumed) noexcept {
        if(!previouslyPresented || receivedPackets || (!generation && !resumed) ||
           (used_ && generation<=lastGeneration_))return false;
        used_=true;
        lastGeneration_=generation;
        return true;
    }
};
// Across peer replacements, allow two stall recoveries per rolling minute.
// Another recovery requires an actual new presentation, not a connected socket.
class PresentationRetries {
    int64_t older_=0,latest_=0;
public:
    bool take(int64_t now,int64_t shown) noexcept {
        if(shown<=latest_ || shown>now || (older_ && now-older_<60000000))return false;
        older_=latest_;
        latest_=now;
        return true;
    }
};
// Watch only announced RTP frames newer than the frame actually presented.
// An idle desktop or delayed metadata for an already presented frame must not
// expire. First-frame startup retains its independent 15-second deadline.
class VideoRecoveryWatchdog {
    uint32_t shown_=0,source_=0;
    bool haveShown_=false,haveSource_=false,pending_=false;
    int64_t stalledSince_=0,probeAt_=0,lastRepair_=0;
    static bool newer(uint32_t a,uint32_t b) noexcept {auto delta=a-b;return delta!=0 && delta<0x80000000u;}
public:
    // A decoded frame that DXGI could not display is not presentation progress.
    // Probe only during occlusion, including when the remote desktop goes idle.
    void occluded(int64_t now) noexcept {
        if(!probeAt_)probeAt_=now+50000;
    }
    bool hidden()const noexcept {return probeAt_!=0;}
    bool probeDue(int64_t now) noexcept {
        if(!hidden() || now<probeAt_)return false;
        probeAt_=now+50000;
        return true;
    }
    bool restored(int64_t now) noexcept {
        if(!hidden())return false;
        probeAt_=0;
        if(pending_)stalledSince_=now;
        return true;
    }
    void source(uint32_t timestamp,int64_t now,bool replay=false) noexcept {
        // A retained surface carries a new RTP stamp, but no new desktop content.
        // With a one-frame decoder delay, counting it as new creates an endless
        // cycle of keyframe requests after the last genuine frame is displayed.
        if(replay || now<=0 || (haveSource_ && !newer(timestamp,source_)))return;
        source_=timestamp;haveSource_=true;
        if(haveShown_ && newer(source_,shown_) && !pending_){pending_=true;stalledSince_=now;}
    }
    bool awaitingPresentation()const noexcept {return !hidden() && (!haveShown_ || pending_);}
    void presented(uint32_t timestamp,int64_t now) noexcept {
        if(now<=0 || (haveShown_ && !newer(timestamp,shown_)))return;
        probeAt_=0;
        shown_=timestamp;haveShown_=true;
        pending_=haveSource_ && newer(source_,shown_);
        stalledSince_=now; // actual presentation progress gives recovery time
    }
    bool needsRefresh(int64_t now)const noexcept {
        return !hidden() && pending_ && now>=stalledSince_ && now-stalledSince_>=500000;
    }
    // One retained-surface replay after normal PLI. Never postpone expiry.
    bool takeRepair(int64_t now) noexcept {
        if(!haveShown_ || !needsRefresh(now) || stalledSince_<=lastRepair_ ||
           now-stalledSince_<1500000 || expired(now))return false;
        lastRepair_=now;
        return true;
    }
    bool expired(int64_t now)const noexcept {
        return !hidden() && haveShown_ && pending_ && now>=stalledSince_ && now-stalledSince_>5000000;
    }
};
}
