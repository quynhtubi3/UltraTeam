#pragma once
#include "shared.h"
#include "capture_cadence.h"
#include "../capture.h"
#include "../compositor.h"
#include "../codec.h"
#include "../options.h"
#include "../readback.h"
#ifdef NOVA_WIN7
#include "../win7/session/surfaces.h"
#endif
namespace nova::net {
struct AccessUnit {std::vector<BYTE> bytes;bool idr=false;uint32_t timestamp=0;int64_t capturedUs=0,receivedUs=0;bool recoveryReplay=false;};
class AnnexB {
    std::vector<BYTE> sps_,pps_;
public:
    std::string profile;
    bool parametersReady()const{return !sps_.empty() && !pps_.empty();}
    AccessUnit normalize(std::span<const BYTE> bytes,bool repeatParameters);
};
class FrameQueue {
    std::mutex mutex_;std::deque<AccessUnit> frames_;bool waiting_=true,urgent_=false;
    static constexpr int64_t MaxAgeUs=150000;
    void loseChain(bool malformed=false); // Caller holds mutex_.
    bool canAbsorbPause(const AccessUnit& next) const;
    bool retainNewerIdr(); // Caller holds mutex_.

public:
    std::atomic<uint64_t> dropped=0,overflows=0,dependencyDrops=0,maxDepth=0,ageDrops=0,idrRecoveries=0;
    std::atomic_bool pli=true;
    void invalidate(bool malformed=false);
    bool takeKeyframeRequest(int64_t elapsedUs,bool stalled);
    bool newerReady(uint32_t stamp,int64_t now);
    void push(AccessUnit frame);
    std::optional<AccessUnit> pop(int64_t now=0,bool* more=nullptr);
};
class HostMedia {
    Graphics graphics_;
#ifdef NOVA_WIN7
    win7::Source capture_;
    std::unique_ptr<Codec> encoder_;
    std::optional<AccessUnit> encodeCpu(std::atomic_bool& stop,bool force,bool replay);
#else
    Capture capture_;
    DesktopCompositor compositor_;
    std::unique_ptr<Codec> encoder_;
    bool softwareOnly_=false;
    ComPtr<ID3D11Texture2D> reusable_;
    ComPtr<ID3D11Texture2D> retained_;
    int64_t retainedCaptureUs_=0;
    struct Stage {int64_t started,acquired,composed,converted,captureUs;double late;};
    std::optional<AccessUnit> encodeSurface(ComPtr<ID3D11Texture2D> surface,std::atomic_bool& stop,bool force,Stage stage,bool replay,
        const std::vector<RECT>* regions=nullptr);
    std::optional<AccessUnit> repeatLast(std::atomic_bool& stop,Stage stage);
    ReadbackPlanner planner_;
#endif
    AnnexB annex_;
    std::ofstream stages_;
    int64_t previousCapture_=0;
    std::unique_ptr<GpuTimer> cursorGpu_,convertGpu_,readbackGpu_;
    CaptureCadence cadence_;
    std::atomic_bool localCursor_=false;
    // Set when the negotiated mode removes the composited pointer: the viewer
    // must not keep seeing a cursor baked into the last video frame.
    std::atomic_bool resync_=false;
    void restart();
public:
    Options options;
    uint64_t encoded=0,bytes=0,keyframes=0,keyRequests=0,restarts=0,captureAttempts=0,captured=0,submitted=0,recoveryReplays=0;
    uint64_t bitrateRequests=0,bitrateUnchanged=0,bitrateApplied=0,bitrateFailures=0;
    bool hardware=false;
    explicit HostMedia(Options requested,bool gpuTiming=false);
    void finishProfiling();
    std::optional<AccessUnit> next(std::atomic_bool& stop,bool forceIdr=false,bool refreshOnCapture=false);
    // Local recovery of the last real captured GPU surface, never a generated image.
    // The network caller remains responsible for consent and the grant deadline.
    std::optional<AccessUnit> repeatLast(std::atomic_bool& stop);
    bool bitrate(UINT target);
    // Negotiated only after the viewer proves it renders its own cursor over the
    // authenticated control session. Disables cursor compositing and pointer-only
    // encodes; forced keyframes still use the last real captured surface.
    bool localCursor()const{return localCursor_.load();}
    // Enabling local cursor also asks for one fresh cursor-free keyframe, so the
    // shape baked into the previous frame disappears immediately instead of
    // becoming a ghost pointer next to the viewer's own.
    void localCursor(bool value){
        const bool previous=localCursor_.exchange(value);
        if(value && !previous)resync_=true;
    }
    // DXGI pointer-shape generation; a new value means the host shape changed.
    uint64_t cursorRevision()const{return capture_.cursorRevision;}
    std::string profile()const{return annex_.profile;}
    RECT desktop()const{return capture_.desktop;}
};
// Selection controls input only. All visible split panes keep full rendering.
inline bool skipHiddenPresentation(uint64_t presented,bool visible,bool minimized) noexcept {
    return presented!=0 && (!visible || minimized);
}
// All state is per connection. Do not change a healthy decoder on an isolated failure.
struct DecoderHealth {
    int64_t firstFailure=0,lastFailure=0;
    unsigned failures=0;
    bool triedCpu=false;
    bool failing(int64_t now)const{return (failures || triedCpu) && now>=lastFailure && now-lastFailure<3000000;}
    bool failed(int64_t now,bool allowed,bool software){
        if(!failures || now-firstFailure>5000000){firstFailure=now;failures=0;}
        ++failures;lastFailure=now;
        if(failures<3 || triedCpu || !allowed || software)return false;
        triedCpu=true;failures=0;return true;
    }
};
enum class DecodeStep { Output, Buffered, CatchUp, Recover };
// Only bypass the blit. The decoder must consume every reference frame.
class PresentationCatchUp {
    unsigned skipped_=0;
public:
    bool skip(const AccessUnit& frame,int64_t queueUs,bool newerReady) noexcept {
        if(newerReady && !frame.idr && !frame.recoveryReplay && queueUs>=50000 && skipped_<2){
            ++skipped_;
            return true;
        }
        skipped_=0;
        return false;
    }
};
// Match the decoder's output to its input, not necessarily the last call to send.
// Keep a deadline for a newer frame still buffered after an older one comes out.
class DecodeTimeline {
    struct Pending {uint32_t stamp;int64_t received,dequeued;};
    std::deque<Pending> pending_;
    int64_t bufferedAt_=0;
public:
    struct Timing {int64_t queueUs=0,decoderResidenceUs=0;};
    void submit(const AccessUnit& frame,int64_t dequeued){
        pending_.push_back({frame.timestamp,frame.receivedUs,dequeued});
    }
    bool waitForInput(int64_t now){
        if(pending_.size()>4)return false;
        if(!bufferedAt_)bufferedAt_=now;
        return true;
    }
    Timing output(AccessUnit& frame,std::optional<int64_t> sampleTime,int64_t now){
        auto match=pending_.begin();
        if(match==pending_.end())throw std::logic_error("Decoder output without input");
        if(sampleTime && pending_.size()>1){
            auto found=std::find_if(match,pending_.end(),[&](auto p){
                return int64_t(p.stamp)*10000000/90000==*sampleTime;
            });
            if(found!=pending_.end())match=found;
        }
        frame.timestamp=match->stamp;frame.receivedUs=match->received;
        // A buffered sample can be returned on a later call. Time inside
        // the MFT must never be charged to the viewer's receive queue.
        const Timing timing{match->dequeued-match->received,now-match->dequeued};
        pending_.erase(pending_.begin(),match+1);
        bufferedAt_=pending_.empty()?0:now;
        return timing;
    }
    void reset(){pending_.clear();bufferedAt_=0;}
    bool empty()const{return pending_.empty();}
    bool needsRefresh(int64_t now)const{return bufferedAt_ && now-bufferedAt_>=150000;}
};
class ViewerMedia {
    HWND window_;
#ifdef NOVA_WIN7
    win7::Display display_;
#endif
    Graphics graphics_;
    Options options_;
    std::unique_ptr<Codec> decoder_;
    DecodeTimeline timeline_;
    PresentationCatchUp catchUp_;
    void initializeDecoder();
public:
    uint64_t decoded=0,presented=0,hiddenRenderSkips=0,catchUpSkips=0,decodeErrors=0,dxgiOutputs=0,cpuOutputs=0;
    double lastDecodeMs=NAN,lastRenderMs=NAN;
    DecodeTimeline::Timing lastTiming;
    explicit ViewerMedia(HWND window,const Options& options);
    bool canPresent(HWND window) const;
    DecoderHealth health;
    uint64_t needInput=0,timeouts=0,fallbacks=0;
    bool software()const{return options_.softwareDecoder;}
    bool needsRefresh(int64_t now)const{return timeline_.needsRefresh(now);}
    DecodeStep consume(AccessUnit& frame,std::atomic_bool& stop,FrameQueue* backlog=nullptr);
};
}
