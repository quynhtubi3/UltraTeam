#pragma once
#include "graphics.h"
#include "media_wait.h"
namespace nova {
inline bool startupSoftwareFallbackAllowed(HRESULT hr,bool hardware,bool allowed,uint64_t encoded,bool alreadySoftware){
    return hr==MF_E_TRANSFORM_STREAM_CHANGE && hardware && allowed && encoded==0 && !alreadySoftware;
}
class Codec {
    friend struct CodecTestAccess; // Native control-flow fixtures; no production IPC bypass.
    ComPtr<IMFTransform> transform_;
    ComPtr<IMFMediaEventGenerator> events_;
    ComPtr<IMFActivate> activation_;
    bool asynchronous_ = false;
    InputCredits inputCredits_;
    UINT outputReady_ = 0;
    MediaWait progressWait_;
    DWORD inputId_ = 0, outputId_ = 0;
    bool encoding_ = false;
    UINT width_=0, height_=0;
    ComPtr<IMFMediaType> encoderOutput_;
    unsigned encoderStreamChanges_=0;
    uint64_t outputsProduced_=0;
    void configure(Graphics& g, const Options& o, bool encode, IMFMediaType* input);
    void selectDecodedType();
    void selectEncodedType();
    void poll();
public:
    Codec()=default;
    Codec(const Codec&)=delete;
    Codec& operator=(const Codec&)=delete;
    bool gpuInput = false, hardwareEncoder = false;
    ~Codec();
    static void inventory();
    void encoder(Graphics& g,const Options& o,bool softwareOnly=false);
    void decoder(Graphics& g,const Options& o,IMFMediaType* type);
    ComPtr<IMFMediaType> outputType();
    void send(IMFSample* sample, const std::atomic_bool& stop);
    void waitForProgress(){progressWait_.pause(std::chrono::milliseconds(1));}
    ComPtr<IMFSample> receive(bool* needsInput=nullptr);
    HRESULT forceKeyframe();
    HRESULT setBitrate(UINT bitsPerSecond);
    static ComPtr<IMFMediaType> h264Type(const Options& options);
};
}
