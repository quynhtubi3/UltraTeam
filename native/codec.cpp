#include "codec.h"
namespace nova {
HRESULT Codec::forceKeyframe() {
    ComPtr<ICodecAPI> api;HRESULT hr=transform_.As(&api);if(FAILED(hr))return hr;
    VARIANT value;VariantInit(&value);value.vt=VT_UI4;value.ulVal=1;return api->SetValue(&CODECAPI_AVEncVideoForceKeyFrame,&value);
}
HRESULT Codec::setBitrate(UINT bitsPerSecond) {
    ComPtr<ICodecAPI> api;HRESULT hr=transform_.As(&api);if(FAILED(hr))return hr;
    VARIANT value;VariantInit(&value);value.vt=VT_UI4;value.ulVal=bitsPerSecond;return api->SetValue(&CODECAPI_AVEncCommonMeanBitRate,&value);
}
namespace {
struct Activations {
    IMFActivate** values=nullptr; UINT size=0;
    ~Activations(){ for(UINT i=0;i<size;++i) values[i]->Release(); CoTaskMemFree(values); }
};
std::string name(IMFActivate* a) {
    wchar_t* text=nullptr; UINT length=0;
    if(FAILED(a->GetAllocatedString(MFT_FRIENDLY_NAME_Attribute,&text,&length))) return "unnamed MFT";
    std::string out=utf8(text); CoTaskMemFree(text); return out;
}
void enumerate(Activations& a,bool hardware) {
    MFT_REGISTER_TYPE_INFO input{MFMediaType_Video,MFVideoFormat_NV12}, output{MFMediaType_Video,MFVideoFormat_H264};
    check(MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER,hardware ? MFT_ENUM_FLAG_HARDWARE|MFT_ENUM_FLAG_SORTANDFILTER : MFT_ENUM_FLAG_SYNCMFT|MFT_ENUM_FLAG_SORTANDFILTER,
        &input,&output,&a.values,&a.size),"Enumerate H264 encoders");
}
ComPtr<IMFMediaType> videoType(GUID subtype,const Options& o) {
    ComPtr<IMFMediaType> type; check(MFCreateMediaType(&type),"MFCreateMediaType");
    check(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video),"Major type");
    check(type->SetGUID(MF_MT_SUBTYPE,subtype),"Subtype");
    check(MFSetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,o.width,o.height),"Frame size");
    check(MFSetAttributeRatio(type.Get(),MF_MT_FRAME_RATE,o.fps,1),"Frame rate");
    check(MFSetAttributeRatio(type.Get(),MF_MT_PIXEL_ASPECT_RATIO,1,1),"Aspect");
    check(type->SetUINT32(MF_MT_INTERLACE_MODE,MFVideoInterlace_Progressive),"Interlace");
    check(type->SetUINT32(MF_MT_VIDEO_NOMINAL_RANGE,MFNominalRange_16_235),"Nominal range");
    check(type->SetUINT32(MF_MT_YUV_MATRIX,MFVideoTransferMatrix_BT709),"YUV matrix");
    return type;
}
void codecSetting(IMFTransform* t,const GUID& key,bool boolean,ULONG value,const char* label) {
    ComPtr<ICodecAPI> api; HRESULT hr=t->QueryInterface(IID_PPV_ARGS(&api));
    if(SUCCEEDED(hr)) {
        VARIANT v; VariantInit(&v); v.vt=static_cast<VARTYPE>(boolean?VT_BOOL:VT_UI4);
        if(boolean) v.boolVal=value?VARIANT_TRUE:VARIANT_FALSE; else v.ulVal=value;
        hr=api->SetValue(&key,&v); VariantClear(&v);
    }
    logHr(label,hr); // Unsupported settings must stay visible.
}
}
Codec::~Codec() {
    if(transform_) {
        transform_->ProcessMessage(MFT_MESSAGE_COMMAND_FLUSH,0);
        transform_->ProcessMessage(MFT_MESSAGE_NOTIFY_END_STREAMING,0);
    }
    if(activation_) activation_->ShutdownObject();
    else { ComPtr<IMFShutdown> shutdown; if(transform_ && SUCCEEDED(transform_.As(&shutdown))) shutdown->Shutdown(); }
}
void Codec::inventory() {
    for(bool hardware : {true,false}) {
        Activations a; enumerate(a,hardware);
        std::cout << (hardware?"hardware":"software") << "_h264_encoder_count=" << a.size << '\n';
        for(UINT i=0;i<a.size;++i) std::cout << "  " << name(a.values[i]) << '\n';
    }
}
void Codec::configure(Graphics& g,const Options& o,bool encode,IMFMediaType* input) {
    encoding_=encode; width_=o.width; height_=o.height;
    ComPtr<IMFAttributes> attrs;
    if(SUCCEEDED(transform_->GetAttributes(&attrs))) {
        asynchronous_=MFGetAttributeUINT32(attrs.Get(),MF_TRANSFORM_ASYNC,FALSE)!=FALSE;
        if(asynchronous_) {
            check(attrs->SetUINT32(MF_TRANSFORM_ASYNC_UNLOCK,TRUE),"Unlock async MFT");
            check(transform_.As(&events_),"Async event generator");
        }
#if _WIN32_WINNT >= 0x0602
        logHr("MF_LOW_LATENCY",attrs->SetUINT32(MF_LOW_LATENCY,TRUE));
        bool aware=MFGetAttributeUINT32(attrs.Get(),MF_SA_D3D11_AWARE,FALSE)!=FALSE;
        if(aware && (encode || !o.softwareDecoder)) {
            HRESULT hr=transform_->ProcessMessage(MFT_MESSAGE_SET_D3D_MANAGER,reinterpret_cast<ULONG_PTR>(g.manager.Get()));
            logHr("MFT D3D11 manager",hr); gpuInput=SUCCEEDED(hr);
        }
#else
        // Windows 7 Media Foundation accepts system-memory NV12 here.
        (void)g;
#endif
    }
    inputId_=0; outputId_=0;
    HRESULT ids=transform_->GetStreamIDs(1,&inputId_,1,&outputId_);
    if(ids!=E_NOTIMPL) check(ids,"MFT stream IDs");
    codecSetting(transform_.Get(),CODECAPI_AVLowLatencyMode,encode,1,"Codec low latency");
    if(encode) {
        codecSetting(transform_.Get(),CODECAPI_AVEncMPVDefaultBPictureCount,false,0,"B-frame count=0");
        codecSetting(transform_.Get(),CODECAPI_AVEncCommonRateControlMode,false,eAVEncCommonRateControlMode_CBR,"Rate control CBR");
        codecSetting(transform_.Get(),CODECAPI_AVEncCommonMeanBitRate,false,o.bitrate,"Encoder bitrate");
        codecSetting(transform_.Get(),CODECAPI_AVEncVideoMaxKeyframeDistance,false,o.fps*2,"Keyframe interval");
        auto out=videoType(MFVideoFormat_H264,o);
        check(out->SetUINT32(MF_MT_AVG_BITRATE,o.bitrate),"H264 bitrate");
        check(out->SetUINT32(MF_MT_MPEG2_PROFILE,eAVEncH264VProfile_Base),"H264 baseline");
        check(transform_->SetOutputType(outputId_,out.Get(),0),"Encoder SetOutputType H264");
        encoderOutput_=out;encoderStreamChanges_=0;outputsProduced_=0;
        auto in=videoType(MFVideoFormat_NV12,o);
        check(transform_->SetInputType(inputId_,in.Get(),0),"Encoder SetInputType NV12");
        std::cout << "encoder_input=" << (gpuInput?"D3D11 surface":"CPU NV12; GPU readback required") << '\n';
    } else {
        check(transform_->SetInputType(inputId_,input,0),"Decoder SetInputType H264");
        selectDecodedType();
    }
    check(transform_->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING,0),"MFT begin streaming");
    check(transform_->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM,0),"MFT start stream");
}
void Codec::encoder(Graphics& g,const Options& o,bool softwareOnly) {
    std::string last="No matching hardware encoder";
    std::optional<HRESULT> lastFailure;
    for(bool hardware : {true,false}) {
        if(hardware && softwareOnly)continue;
        if(!hardware && !o.allowSoftware) break;
        Activations a; enumerate(a,hardware);
        for(UINT i=0;i<a.size;++i) {
            try {
                std::cout << "trying_encoder=" << name(a.values[i]) << '\n';
                activation_=a.values[i];
                check(activation_->ActivateObject(IID_PPV_ARGS(&transform_)),"Activate encoder");
                configure(g,o,true,nullptr); hardwareEncoder=hardware;
                std::cout << "ACTIVE encoder=" << name(a.values[i]) << " hardware_mft=" << hardware << '\n';
                if(!hardware) std::cout << "SOFTWARE ENCODING ACTIVE (explicit fallback permission)\n";
                return;
            } catch(const Error& e) { last=e.what();lastFailure=e.hr; logHr(e.what(),e.hr); }
            if(activation_) activation_->ShutdownObject();
            transform_.Reset(); activation_.Reset(); events_.Reset();
            asynchronous_=false; gpuInput=false; inputCredits_.reset(); outputReady_=0;
        }
    }
    if(lastFailure)throw Error(*lastFailure,last.c_str());
    if(o.allowSoftware)throw std::runtime_error("No compatible H264 encoder");
    throw std::runtime_error(last+"; software fallback requires --allow-software");
}
void Codec::decoder(Graphics& g,const Options& o,IMFMediaType* type) {
    check(CoCreateInstance(CLSID_CMSH264DecoderMFT,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&transform_)),"Create Microsoft H264 decoder");
    configure(g,o,false,type);
    if(o.softwareDecoder) std::cout << "SOFTWARE DECODER REQUESTED: no D3D manager; CPU output required and counted\n";
    std::cout << "ACTIVE decoder=Microsoft H264 decoder D3D11_manager=" << gpuInput
        << "; actual DXGI outputs counted separately; silicon execution unverified\n";
}
void Codec::selectDecodedType() {
    for(DWORD i=0;;++i) {
        ComPtr<IMFMediaType> t;
        check(transform_->GetOutputAvailableType(outputId_,i,&t),"Decoder NV12 enumeration");
        GUID subtype; check(t->GetGUID(MF_MT_SUBTYPE,&subtype),"Decoder subtype");
        if(subtype==MFVideoFormat_NV12) {
            UINT w=0,h=0; check(MFGetAttributeSize(t.Get(),MF_MT_FRAME_SIZE,&w,&h),"Decoded dimensions");
            // Coded dimensions may be padded (1080 -> 1088); renderer crops to negotiated visible size.
            if(w<width_ || h<height_ || w>width_+31 || h>height_+31)
                throw std::runtime_error("Unexpected decoder dimensions");
            check(transform_->SetOutputType(outputId_,t.Get(),0),"Decoder SetOutputType NV12"); return;
        }
    }
}
void Codec::selectEncodedType(){
    // C reported STREAM_CHANGE before its first H264 output. Some encoders ask
    // for refreshed initial output attributes. Accept only the SAME negotiated
    // H264 geometry/profile/FPS, bounded startup-only; never silently resize a
    // running WebRTC track or treat arbitrary driver changes as compatible.
    if(!encoderOutput_ || outputsProduced_ || encoderStreamChanges_>=2)throw Error(MF_E_TRANSFORM_STREAM_CHANGE,"Unsupported encoder output change");
    ++encoderStreamChanges_;
    UINT32 originalProfile=0;check(encoderOutput_->GetUINT32(MF_MT_MPEG2_PROFILE,&originalProfile),"Encoder configured profile");
    UINT fpsN=0,fpsD=0;check(MFGetAttributeRatio(encoderOutput_.Get(),MF_MT_FRAME_RATE,&fpsN,&fpsD),"Encoder configured FPS");
    UINT aspectN=0,aspectD=0;check(MFGetAttributeRatio(encoderOutput_.Get(),MF_MT_PIXEL_ASPECT_RATIO,&aspectN,&aspectD),"Encoder configured aspect");
    for(DWORD index=0;index<32;++index){
        ComPtr<IMFMediaType> available;HRESULT hr=transform_->GetOutputAvailableType(outputId_,index,&available);
        if(hr==MF_E_NO_MORE_TYPES)break;check(hr,"Encoder updated output enumeration");
        ComPtr<IMFMediaType> candidate;check(MFCreateMediaType(&candidate),"Encoder updated type");
        check(encoderOutput_->CopyAllItems(candidate.Get()),"Encoder preserve configured output");
        // CopyAllItems REPLACES the destination store; it does not merge.
        // Available types may omit configured size/FPS/profile. Overlay each
        // returned attribute while preserving those unspecified settings.
        UINT32 count=0;check(available->GetCount(&count),"Encoder updated attribute count");
        if(count>256)throw Error(MF_E_TRANSFORM_STREAM_CHANGE,"Excessive encoder output attributes");
        for(UINT32 item=0;item<count;++item){
            GUID key{};PROPVARIANT value{};
            HRESULT get=available->GetItemByIndex(item,&key,&value);
            HRESULT set=SUCCEEDED(get)?candidate->SetItem(key,value):get;
            PropVariantClear(&value);
            check(set,"Encoder updated output attribute");
        }
        GUID major{},subtype{};UINT w=0,h=0,n=0,d=0;
        if(FAILED(candidate->GetGUID(MF_MT_MAJOR_TYPE,&major)) || major!=MFMediaType_Video || FAILED(candidate->GetGUID(MF_MT_SUBTYPE,&subtype)) || subtype!=MFVideoFormat_H264)continue;
        if(FAILED(MFGetAttributeSize(candidate.Get(),MF_MT_FRAME_SIZE,&w,&h)) || w!=width_ || h!=height_)continue;
        if(FAILED(MFGetAttributeRatio(candidate.Get(),MF_MT_FRAME_RATE,&n,&d)) || !d || uint64_t(n)*fpsD!=uint64_t(fpsN)*d)continue;
        UINT32 profile=0,interlace=0;
        if(FAILED(candidate->GetUINT32(MF_MT_MPEG2_PROFILE,&profile)) || profile!=originalProfile)continue;
        if(FAILED(candidate->GetUINT32(MF_MT_INTERLACE_MODE,&interlace)) || interlace!=MFVideoInterlace_Progressive)continue;
        if(FAILED(MFGetAttributeRatio(candidate.Get(),MF_MT_PIXEL_ASPECT_RATIO,&n,&d)) || !d || uint64_t(n)*aspectD!=uint64_t(aspectN)*d)continue;
        if(SUCCEEDED(transform_->SetOutputType(outputId_,candidate.Get(),0))){encoderOutput_=candidate;std::cout<<"ENCODER_STARTUP_OUTPUT_RENEGOTIATED unchanged_h264_geometry=1\n";return;}
    }
    throw Error(MF_E_TRANSFORM_STREAM_CHANGE,"No compatible initial H264 output change");
}
ComPtr<IMFMediaType> Codec::outputType() {
    ComPtr<IMFMediaType> type; check(transform_->GetOutputCurrentType(outputId_,&type),"MFT output type"); return type;
}
ComPtr<IMFMediaType> Codec::h264Type(const Options& o) {
    auto type=videoType(MFVideoFormat_H264,o);check(type->SetUINT32(MF_MT_AVG_BITRATE,o.bitrate),"H264 type bitrate");
    check(type->SetUINT32(MF_MT_MPEG2_PROFILE,eAVEncH264VProfile_Base),"H264 type profile");return type;
}
void Codec::poll() {
    if(!asynchronous_) return;
    while(true) {
        ComPtr<IMFMediaEvent> event; HRESULT hr=events_->GetEvent(MF_EVENT_FLAG_NO_WAIT,&event);
        if(hr==MF_E_NO_EVENTS_AVAILABLE) return;
        check(hr,"MFT GetEvent"); HRESULT status; check(event->GetStatus(&status),"MFT event status"); check(status,"MFT asynchronous error");
        MediaEventType type; check(event->GetType(&type),"MFT event type");
        if(type==METransformNeedInput) inputCredits_.add();
        else if(type==METransformHaveOutput) {
            if(outputReady_==UINT_MAX) throw std::runtime_error("MFT output event overflow");
            ++outputReady_;
        }
        else if(type==MEError) throw std::runtime_error("MFT MEError");
    }
}
void Codec::send(IMFSample* sample,const std::atomic_bool& stop) {
    cancellationPoint(stop);
    if(asynchronous_) {
        const auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(3);
        while(!inputCredits_.ready()) {
            cancellationPoint(stop);
            poll(); if(inputCredits_.ready()) break;
            if(std::chrono::steady_clock::now()>deadline) throw std::runtime_error("MFT input timeout");
            waitForProgress();
        }
    }
    cancellationPoint(stop);
    check(transform_->ProcessInput(inputId_,sample,0),"MFT ProcessInput");
    if(asynchronous_) inputCredits_.consume();
}
ComPtr<IMFSample> Codec::receive(bool* needsInput) {
    if(needsInput)*needsInput=false;
    for(int attempt=0;attempt<4;++attempt) {
        // An async output event authorizes exactly one ProcessOutput call,
        // including a call returning STREAM_CHANGE or NEED_MORE_INPUT.
        poll(); if(asynchronous_ && !outputReady_) return {};
        MFT_OUTPUT_STREAM_INFO info{}; check(transform_->GetOutputStreamInfo(outputId_,&info),"MFT output info");
        ComPtr<IMFSample> supplied;
        if(!mftProvidesSample(info.dwFlags)) {
            check(MFCreateSample(&supplied),"Output sample"); ComPtr<IMFMediaBuffer> buffer;
            check(MFCreateAlignedMemoryBuffer(std::max<DWORD>(info.cbSize,width_*height_*2),
                info.cbAlignment?info.cbAlignment-1:0,&buffer),"Output buffer");
            check(supplied->AddBuffer(buffer.Get()),"Output AddBuffer");
        }
        MFT_OUTPUT_DATA_BUFFER output{}; output.dwStreamID=outputId_; output.pSample=supplied.Get(); DWORD status=0;
        if(asynchronous_)--outputReady_;
        HRESULT hr=transform_->ProcessOutput(0,1,&output,&status);
        ComPtr<IMFCollection> events; events.Attach(output.pEvents);
        ComPtr<IMFSample> result;
        if(output.pSample==supplied.Get()) result=supplied;
        else result.Attach(output.pSample);
        checkMftEvents(events.Get());
        if(hr==MF_E_TRANSFORM_STREAM_CHANGE) {
            // Do not keep buffers from the old output format live while asking
            // the MFT to select its new output allocation requirements.
            result.Reset();supplied.Reset();events.Reset();
            if(encoding_)selectEncodedType();else selectDecodedType();
            continue;
        }
        if(hr==MF_E_TRANSFORM_NEED_MORE_INPUT){if(needsInput)*needsInput=true;return {};}
        check(hr,"MFT ProcessOutput");
        if(!mftHasSample(output.dwStatus)) return {};
        if(!result) throw std::runtime_error("MFT succeeded without a sample or NO_SAMPLE status");
        ++outputsProduced_;
        return result;
    }
    throw std::runtime_error("Repeated MFT format changes");
}
}
