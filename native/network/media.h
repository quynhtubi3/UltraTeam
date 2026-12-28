#pragma once
#include "shared.h"
#include "capture_cadence.h"
#include "../capture.h"
#include "../compositor.h"
#include "../codec.h"
#include "../options.h"
#include "../readback.h"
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
    std::mutex mutex_;std::deque<AccessUnit> frames_;bool waiting_=true;
    size_t limit_=3;
    bool retainNewerIdr(); // Caller holds mutex_.

public:
    std::atomic<uint64_t> dropped=0,overflows=0,dependencyDrops=0,maxDepth=0,ageDrops=0,idrRecoveries=0;
    std::atomic_bool pli=true;
    void invalidate();
    void push(AccessUnit frame);
    std::optional<AccessUnit> pop(int64_t now=0);
};
class HostMedia {
    Graphics graphics_;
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
    bool failing(int64_t now)const{return failures && now-lastFailure<3000000;}
    bool failed(int64_t now,bool allowed,bool software){
        if(!failures || now-firstFailure>5000000){firstFailure=now;failures=0;}
        ++failures;lastFailure=now;
        if(failures<3 || triedCpu || !allowed || software)return false;
        triedCpu=true;failures=0;return true;
    }
};
enum class DecodeStep { Output, Buffered, Recover };
class ViewerMedia {
    HWND window_;
    Graphics graphics_;
    Options options_;
    std::unique_ptr<Codec> decoder_;
    struct Pending {uint32_t stamp;int64_t received;};
    std::deque<Pending> pending_;
    int64_t bufferedAt_=0;
    void initializeDecoder();
public:
    uint64_t decoded=0,presented=0,hiddenRenderSkips=0,decodeErrors=0,dxgiOutputs=0,cpuOutputs=0;
    double lastDecodeMs=NAN,lastRenderMs=NAN;
    explicit ViewerMedia(HWND window,const Options& options);
    bool canPresent(HWND window) const;
    DecoderHealth health;
    uint64_t needInput=0,timeouts=0,fallbacks=0;
    bool software()const{return options_.softwareDecoder;}
    bool needsRefresh(int64_t now)const{return bufferedAt_ && now-bufferedAt_>=150000;}
    DecodeStep consume(AccessUnit& frame,std::atomic_bool& stop);
};
}
