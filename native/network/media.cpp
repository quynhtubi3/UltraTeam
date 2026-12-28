#include "media.h"
#include <sstream>
namespace nova::net {
AccessUnit AnnexB::normalize(std::span<const BYTE> input,bool repeat) {
    if(input.empty() || input.size()>4*1024*1024)throw std::runtime_error("H264 access unit size invalid");
    std::vector<std::vector<BYTE>> nals;
    auto prefix=[&](size_t p)->size_t {
        if(p+3<=input.size() && input[p]==0 && input[p+1]==0 && input[p+2]==1)return 3;
        if(p+4<=input.size() && input[p]==0 && input[p+1]==0 && input[p+2]==0 && input[p+3]==1)return 4;
        return 0;
    };
    if(prefix(0)) {
        size_t p=0;
        while(p<input.size()) {
            size_t count=prefix(p);if(!count)throw std::runtime_error("Invalid AnnexB separator");
            size_t begin=p+count,end=begin;while(end<input.size() && !prefix(end))++end;
            if(end>begin)nals.emplace_back(input.begin()+begin,input.begin()+end);p=end;
        }
    } else {
        size_t p=0;while(p<input.size()) {
            if(p+4>input.size())throw std::runtime_error("Truncated AVC length");
            size_t n=(size_t(input[p])<<24)|(size_t(input[p+1])<<16)|(size_t(input[p+2])<<8)|input[p+3];p+=4;
            if(!n || n>input.size()-p)throw std::runtime_error("Invalid AVC length");
            nals.emplace_back(input.begin()+p,input.begin()+p+n);p+=n;
        }
    }
    AccessUnit output;bool hasSps=false,hasPps=false;
    for(auto& n:nals) {
        unsigned type=n[0]&31;if(type==5)output.idr=true;
        if(type==7) {
            if(n.size()<4)throw std::runtime_error("Short SPS");sps_=n;hasSps=true;
            std::ostringstream text;text<<std::hex<<std::setfill('0')<<std::setw(2)<<unsigned(n[1])<<std::setw(2)<<unsigned(n[2])<<std::setw(2)<<unsigned(n[3]);profile=text.str();
        }
        if(type==8){pps_=n;hasPps=true;}
    }
    auto append=[&](const auto& n){output.bytes.insert(output.bytes.end(),{0,0,0,1});output.bytes.insert(output.bytes.end(),n.begin(),n.end());};
    if(repeat && output.idr) {
        if(sps_.empty() || pps_.empty())throw std::runtime_error("IDR has no available SPS/PPS; unsupported encoder output configuration");
        if(!hasSps)append(sps_);if(!hasPps)append(pps_);
    }
    for(auto& n:nals)append(n);return output;
}
void FrameQueue::invalidate(){std::lock_guard lock(mutex_);limit_=3;dropped+=frames_.size();frames_.clear();waiting_=true;pli=true;}
// Only normalized IDRs with SPS/PPS can restart the reference chain.
// Never discard the head in favor of an arbitrary dependent frame.
bool FrameQueue::retainNewerIdr(){
    for(size_t i=frames_.size();i>1;--i){
        const auto& next=frames_[i-1];
        const uint32_t delta=next.timestamp-frames_.front().timestamp;
        if(!next.idr || !delta || delta>=0x80000000u)continue;
        dropped+=i-1;
        for(size_t j=1;j<i;++j)frames_.pop_front();
        return true;
    }
    return false;
}
void FrameQueue::push(AccessUnit frame) {
    std::lock_guard lock(mutex_);
    // Absorb a short delivery burst, never extend the 150 ms age deadline.
    // Prefer an already queued newer IDR over building additional delay.
    if(frames_.size()>=limit_ && limit_<8 && !frame.idr &&
       frames_.front().receivedUs>0 && frame.receivedUs>=frames_.front().receivedUs &&
       frame.receivedUs-frames_.front().receivedUs<80000 &&
       std::none_of(frames_.begin()+1,frames_.end(),[](const auto& f){return f.idr;}))
        ++limit_;
    if(frames_.size()>=limit_){
        ++overflows;
        if(frame.idr || !retainNewerIdr()){
            dropped+=frames_.size();frames_.clear();
            waiting_=true;
            if(!frame.idr)pli=true;
        }else ++idrRecoveries;
    }
    if(waiting_ && !frame.idr){++dropped;++dependencyDrops;pli=true;return;}
    if(frame.idr){waiting_=false;pli=false;}
    frames_.push_back(std::move(frame));
    maxDepth=std::max<uint64_t>(maxDepth,frames_.size());
}
std::optional<AccessUnit> FrameQueue::pop(int64_t now){
    std::lock_guard lock(mutex_);
    if(frames_.empty())return {};
    // Check age and select a restart point in the same transaction as dequeue.
    // An IDR arriving concurrently must not be wiped by a later invalidate().
    auto stale=[&]{return now>frames_.front().receivedUs && now-frames_.front().receivedUs>150000;};
    if(stale()){
        ++ageDrops;
        if(!retainNewerIdr() || stale()){
            dropped+=frames_.size();frames_.clear();waiting_=true;pli=true;
            return {};
        }
        ++idrRecoveries;
    }
    auto frame=std::move(frames_.front());frames_.pop_front();
    if(frames_.empty())limit_=3;
    return frame;
}
HostMedia::HostMedia(Options requested,bool gpuTiming):capture_(graphics_),compositor_([&]()->Graphics&{graphics_.initialize(requested.output);return graphics_;}()) {
    capture_.initialize(requested.output);options=resolveOptions(requested,capture_.width,capture_.height);restart();
    auto path=options.result;path.replace_extension(L"stages.csv");stages_.open(path);
    if(!stages_)throw std::runtime_error("Cannot open host stage telemetry");
    stages_<<"capture_start_us,encode_end_us,capture_interval_ms,capture_ms,convert_ms,input_ms,encode_ms,total_ms,pace_late_ms,cursor_submit_ms,color_submit_ms,readback_submit_ms,map_wait_ms,buffer_allocation_ms,nv12_copy_ms,idr,encoded_bytes,retained_frame,readback_full,readback_rects,readback_bytes\n";
    if(gpuTiming)try{
        auto gpu=[&](const wchar_t* extension){auto p=options.result;p.replace_extension(extension);return std::make_unique<GpuTimer>(graphics_.device.Get(),graphics_.context.Get(),p);};
        cursorGpu_=gpu(L"cursor-gpu.csv");convertGpu_=gpu(L"color-gpu.csv");readbackGpu_=gpu(L"readback-gpu.csv");
    }catch(const Error& e){logHr("GPU_STAGE_TIMING_UNAVAILABLE",e.hr);cursorGpu_.reset();convertGpu_.reset();readbackGpu_.reset();}
}
void HostMedia::finishProfiling(){stages_.flush();if(!stages_)throw std::runtime_error("Host stage telemetry write failed");for(auto p:{cursorGpu_.get(),convertGpu_.get(),readbackGpu_.get()})if(p)p->finish();}
void HostMedia::restart(){encoder_.reset();encoder_=std::make_unique<Codec>();encoder_->encoder(graphics_,options,softwareOnly_);hardware=encoder_->hardwareEncoder;reusable_.Reset();if(!encoder_->gpuInput)reusable_=graphics_.texture(options.width,options.height,DXGI_FORMAT_NV12);planner_.invalidate();++restarts;}
bool HostMedia::bitrate(UINT target) {
    ++bitrateRequests;
    // REMB can repeat the current target. Avoid reconfiguring the active MFT
    // and synchronously logging a property write that changes nothing.
    // Only successful writes update options, so rejected changes remain retryable.
    if(target==options.bitrate){++bitrateUnchanged;return true;}
    HRESULT hr=encoder_->setBitrate(target);logHr("Network encoder bitrate update",hr);
    if(SUCCEEDED(hr)){options.bitrate=target;++bitrateApplied;}
    else ++bitrateFailures;
    return SUCCEEDED(hr);
}
std::optional<AccessUnit> HostMedia::next(std::atomic_bool& stop,bool force,bool refreshOnCapture) {
    auto now=std::chrono::steady_clock::now();
    double late=0;
    const auto interval=std::chrono::nanoseconds(1000000000/options.fps);
    if(!cadence_.begin(now,interval,late))return {};
    auto started=microseconds();++captureAttempts;
    cancellationPoint(stop);
    // A mode change waits for a real frame instead of replaying the retained
    // surface: the retained one still contains the composited cursor.
    const bool resync=resync_.exchange(false);
    FrameTiming timing;auto frame=capture_.acquire(timing,cadence_.retrying()?0:10);
    if(!frame){
        if(!force)cadence_.missed(std::chrono::steady_clock::now(),interval);
        // A resync needs a freshly captured surface; replaying the retained one
        // would resend the very frame that still contains the cursor.
        if(resync){resync_=true;return {};}
        if(!force)return {};
        auto at=microseconds();return repeatLast(stop,{started,at,at,at,retainedCaptureUs_,late});
    }
    auto acquired=microseconds();
    if(!resync && skipPointerOnlyFrame(localCursor_.load(),timing.pointerOnly,force,encoded>0)){
        capture_.release();
        cadence_.missed(std::chrono::steady_clock::now(),interval);
        return {};
    }
    ++captured;
    auto nv12=reusable_;if(!nv12)nv12=graphics_.texture(options.width,options.height,DXGI_FORMAT_NV12);
    if(cursorGpu_)cursorGpu_->begin(encoded);
    auto desktop=compositor_.process(frame->Get(),capture_.rotation,capture_.pointerPosition,capture_.cursor(),capture_.cursorRevision,!localCursor_.load());
    if(cursorGpu_)cursorGpu_->end();auto composed=microseconds();
    if(resync)planner_.invalidate();
    auto plan=planner_.plan(timing,capture_.rotation,capture_.width,capture_.height,options.width,options.height,
        !localCursor_.load(),capture_.pointerPosition,capture_.cursor(),capture_.cursorRevision);
    if(convertGpu_)convertGpu_->begin(encoded);
    graphics_.blit(desktop.Get(),0,nv12.Get(),capture_.width,capture_.height);capture_.release();
    if(convertGpu_)convertGpu_->end();
    auto converted=microseconds();
    retained_=nv12;retainedCaptureUs_=static_cast<int64_t>(static_cast<long double>(timing.desktop)*1000000.0L/frequency());
    return encodeSurface(std::move(nv12),stop,force||resync||refreshOnCapture,{started,acquired,composed,converted,retainedCaptureUs_,late},false,plan.full?nullptr:&plan.rects);
}
std::optional<AccessUnit> HostMedia::repeatLast(std::atomic_bool& stop){auto at=microseconds();return repeatLast(stop,{at,at,at,at,retainedCaptureUs_,0});}
std::optional<AccessUnit> HostMedia::repeatLast(std::atomic_bool& stop,Stage stage){
    cancellationPoint(stop);if(!retained_)return {};
    auto surface=retained_;
    // Hardware MFT samples may retain input textures. Submit a distinct immutable
    // copy on recovery; never turn a retained hardware surface into a writable pool.
    if(encoder_->gpuInput){surface=graphics_.texture(options.width,options.height,DXGI_FORMAT_NV12);graphics_.context->CopyResource(surface.Get(),retained_.Get());}
    return encodeSurface(std::move(surface),stop,true,stage,true);
}
std::optional<AccessUnit> HostMedia::encodeSurface(ComPtr<ID3D11Texture2D> nv12,std::atomic_bool& stop,bool force,Stage stage,bool replay,const std::vector<RECT>* regions){
    cancellationPoint(stop);
    try {
    const auto started=stage.started,acquired=stage.acquired,composed=stage.composed,converted=stage.converted;const auto late=stage.late;
    if(force){++keyRequests;HRESULT hr=encoder_->forceKeyframe();logHr("Force H264 IDR",hr);if(FAILED(hr))restart();}
    SampleTiming inputTiming;inputTiming.gpuCopy=readbackGpu_.get();inputTiming.frameId=encoded;
    auto sample=graphics_.sample(nv12.Get(),static_cast<LONGLONG>(encoded)*10000000/options.fps,10000000/options.fps,encoder_->gpuInput,&inputTiming,replay?nullptr:regions);
    auto prepared=microseconds();encoder_->send(sample.Get(),stop);++submitted;ComPtr<IMFSample> compressed;
    auto until=std::chrono::steady_clock::now()+std::chrono::seconds(3);
    while(!(compressed=encoder_->receive())) {cancellationPoint(stop);if(std::chrono::steady_clock::now()>until)throw std::runtime_error("Network encoder timeout");std::this_thread::sleep_for(std::chrono::milliseconds(1));}
    ComPtr<IMFMediaBuffer> buffer;check(compressed->ConvertToContiguousBuffer(&buffer),"Network H264 buffer");
    BYTE* data=nullptr;DWORD length=0;check(buffer->Lock(&data,nullptr,&length),"Network H264 Lock");
    struct Unlock{IMFMediaBuffer* p;~Unlock(){p->Unlock();}}unlock{buffer.Get()};
    auto unit=annex_.normalize(std::span<const BYTE>(data,length),true);
    auto ended=microseconds();
    stages_<<started<<','<<ended<<','<<(previousCapture_?(started-previousCapture_)/1000.0:0)<<','<<(acquired-started)/1000.0<<','<<(converted-acquired)/1000.0<<','<<(prepared-converted)/1000.0<<','<<(ended-prepared)/1000.0<<','<<(ended-started)/1000.0<<','<<late<<','<<(composed-acquired)/1000.0<<','<<(converted-composed)/1000.0<<','<<inputTiming.readbackSubmitMs<<','<<inputTiming.mapWaitMs<<','<<inputTiming.bufferAllocationMs<<','<<inputTiming.nv12CopyMs<<','<<unit.idr<<','<<unit.bytes.size()<<','<<replay<<','<<inputTiming.readbackFull<<','<<inputTiming.readbackRects<<','<<inputTiming.readbackBytes<<'\n';previousCapture_=started;
    if(force && !unit.idr)throw std::runtime_error("Encoder accepted IDR request without emitting IDR; unsafe dependency recovery rejected");
    unit.timestamp=static_cast<uint32_t>(static_cast<uint64_t>(microseconds())*90/1000);
    unit.capturedUs=stage.captureUs;unit.recoveryReplay=replay;if(replay)++recoveryReplays;
    ++encoded;bytes+=unit.bytes.size();if(unit.idr)++keyframes;
    return unit;
    }catch(const Error& error){
        if(!startupSoftwareFallbackAllowed(error.hr,hardware,options.allowSoftware,encoded,softwareOnly_))throw;
        cancellationPoint(stop);
        // All old samples/buffer locks have left scope. Keep the real NV12
        // surface owned while shutting down the rejected hardware transform.
        softwareOnly_=true;
        std::cout<<"ENCODER_STARTUP_SOFTWARE_FALLBACK reason=unsupported_initial_output_change explicit_permission=1\n";
        restart();
        // Only before any output: no old H264 reference chain or peer format is
        // continued. The active codec event subsequently reports hardware=false.
        return encodeSurface(nv12,stop,true,stage,replay,regions);
    }
}
ViewerMedia::ViewerMedia(HWND window,const Options& options):window_(window),options_(options){graphics_.initialize(options.output);graphics_.createSwap(window,options.width,options.height);initializeDecoder();}
void ViewerMedia::initializeDecoder(){decoder_.reset();decoder_=std::make_unique<Codec>();auto type=Codec::h264Type(options_);decoder_->decoder(graphics_,options_,type.Get());}
bool ViewerMedia::canPresent(HWND window) const {
    RECT rect{};
    if(!IsWindowVisible(window) || IsIconic(GetAncestor(window,GA_ROOT)) ||
       !GetClientRect(window,&rect) || rect.right<=0 || rect.bottom<=0)return false;
    // TEST neither submits a frame nor increments presentation counters.
    return graphics_.swap->Present(0,DXGI_PRESENT_TEST)!=DXGI_STATUS_OCCLUDED;
}
DecodeStep ViewerMedia::consume(AccessUnit& frame,std::atomic_bool& stop) {
    bool rendering=false;
    try {
        ComPtr<IMFSample> sample;check(MFCreateSample(&sample),"Received sample");ComPtr<IMFMediaBuffer> buffer;
        check(MFCreateMemoryBuffer(static_cast<DWORD>(frame.bytes.size()),&buffer),"Received buffer");BYTE* data=nullptr;check(buffer->Lock(&data,nullptr,nullptr),"Received Lock");
        memcpy(data,frame.bytes.data(),frame.bytes.size());check(buffer->Unlock(),"Received Unlock");check(buffer->SetCurrentLength(static_cast<DWORD>(frame.bytes.size())),"Received length");
        check(sample->AddBuffer(buffer.Get()),"Received AddBuffer");check(sample->SetSampleTime(static_cast<LONGLONG>(frame.timestamp)*10000000/90000),"Received time");check(sample->SetSampleDuration(10000000/options_.fps),"Received duration");
        auto decodeBegan=microseconds();decoder_->send(sample.Get(),stop);ComPtr<IMFSample> output;
        auto until=std::chrono::steady_clock::now()+std::chrono::milliseconds(300);
        pending_.push_back({frame.timestamp,frame.receivedUs});
        bool needsInput=false;
        while(!(output=decoder_->receive(&needsInput))) {
            cancellationPoint(stop);
            if(needsInput){
                // A synchronous MFT needs another access unit, not repeated empty polls.
                if(pending_.size()<=4){
                    ++needInput;
                    if(!bufferedAt_)bufferedAt_=microseconds();
                    return DecodeStep::Buffered;
                }
                ++timeouts;throw std::runtime_error("Decoder input backlog");
            }
            if(std::chrono::steady_clock::now()>until){
                ++timeouts;throw std::runtime_error("Network decoder output timeout");
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        bufferedAt_=0;
        // Match delayed output to its original RTP timestamp (including wraparound).
        LONGLONG stamp=0;
        auto match=pending_.begin();
        if(pending_.size()>1 && SUCCEEDED(output->GetSampleTime(&stamp))){
            auto found=std::find_if(pending_.begin(),pending_.end(),[&](auto p){
                return LONGLONG(p.stamp)*10000000/90000==stamp;
            });
            if(found!=pending_.end())match=found;
        }
        frame.timestamp=match->stamp;frame.receivedUs=match->received;
        pending_.erase(pending_.begin(),match+1);
        auto type=decoder_->outputType();UINT w=0,h=0;check(MFGetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,&w,&h),"Received decode dimensions");
        ComPtr<IMFMediaBuffer> decodedBuffer;check(output->GetBufferByIndex(0,&decodedBuffer),"Decoded received buffer");ComPtr<IMFDXGIBuffer> gpu;
        if(FAILED(decodedBuffer.As(&gpu)) && !options_.allowSoftware)throw std::runtime_error("CPU decoder fallback was not authorized");
        if(gpu)++dxgiOutputs;else ++cpuOutputs;
        lastDecodeMs=(microseconds()-decodeBegan)/1000.0;auto renderBegan=microseconds();
        ++decoded;rendering=true;
        // Keep the H.264 reference chain hot. Avoid uploading NV12 and blitting
        // to an invisible swap chain. Never keep an extra decoder surface alive.
        if(skipHiddenPresentation(presented,IsWindowVisible(window_)!=FALSE,
                                  IsIconic(GetAncestor(window_,GA_ROOT))!=FALSE)){
            ++hiddenRenderSkips;
            lastRenderMs=0;
            return DecodeStep::Output;
        }
        if(graphics_.render(output.Get(),options_.width,options_.height,w,h,static_cast<LONG>(MFGetAttributeUINT32(type.Get(),MF_MT_DEFAULT_STRIDE,w))))++presented;
        lastRenderMs=(microseconds()-renderBegan)/1000.0;
        return DecodeStep::Output;
    }catch(const Cancelled&){throw;}
    catch(const std::exception& e){
        ++decodeErrors;std::cerr<<"Decode recovery: "<<e.what()<<'\n';
        pending_.clear();bufferedAt_=0;
        if(!rendering && health.failed(microseconds(),options_.allowSoftware,options_.softwareDecoder)){
            options_.softwareDecoder=true;
            try {initializeDecoder();++fallbacks;return DecodeStep::Recover;}
            catch(const std::exception&){options_.softwareDecoder=false;}
        }
        initializeDecoder();
        return DecodeStep::Recover;
    }
}
}
