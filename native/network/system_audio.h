#pragma once
#include "shared.h"
#include <rtc/rtc.hpp>
#include <audioclient.h>
#include <mmdeviceapi.h>
#include <array>
#include <ksmedia.h>
#include "audio_return.h"

namespace nova::net {
// A separate negotiated SCTP stream carries 10 ms mono PCM blocks. No retry or
// unbounded backlog: late sound must not compete with input and video recovery.
class SystemAudio {
    static constexpr unsigned rate=24000, samples=240;
#ifdef THREE_TVIEW_AUDIO_TEST
public:
    struct Stats {
        std::atomic<unsigned> accepted{0},discarded{0},played{0},empty{0},attempts{0},invalid{0};
        std::atomic<int64_t> firstUs{0},lastUs{0},maxGap{0};
    };
private:
#endif
    struct Inbox {
#ifdef THREE_TVIEW_AUDIO_TEST
        Stats stats;
#endif
        std::atomic_bool offered=false, requested=false, authorized=false;
        std::mutex lock;
        std::deque<rtc::binary> blocks;
    };
    std::shared_ptr<Inbox> inbox=std::make_shared<Inbox>();
    std::shared_ptr<rtc::DataChannel> channel;
    std::function<bool()> sessionLive;
    bool host,microphone;
    std::shared_ptr<VoiceReturnGate> voice;
    std::atomic_bool deviceRunning=false,deviceStarted=false;
    std::atomic_bool cleanStop=false;
    int64_t lastHello=0,nextDeviceAttempt=0;
    std::atomic<int64_t> liveUntil=0;
    std::thread worker;

    bool live()const{return microseconds()<liveUntil.load() && sessionLive() && channel->isOpen();}
    void audioLoop(){
#ifdef THREE_TVIEW_AUDIO_TEST
        ++inbox->stats.attempts;
#endif
        nameThread(L"3TViewer system audio");
        if(SUCCEEDED(CoInitializeEx(nullptr,COINIT_MULTITHREADED))){
            try{
                runDevice();
                // A healthy device stopped by the tick deadline is not a
                // failed activation. A fresh authorized tick may reopen it.
                cleanStop=deviceStarted.load();
            }catch(...){/* Losing an audio endpoint never ends a video session. */}
            CoUninitialize();
        }
        deviceStarted=false;
        deviceRunning=false;
    }
    void runDevice(){
        ComPtr<IMMDeviceEnumerator> enumerator;
        check(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&enumerator)),"Audio enumerator");
        ComPtr<IMMDevice> device;
        check(enumerator->GetDefaultAudioEndpoint(microphone?eCapture:eRender,eConsole,&device),"Default speakers");
        ComPtr<IAudioClient> client;
        check(device->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,&client),"Speaker client");
        WAVEFORMATEX pcm{WAVE_FORMAT_PCM,1,rate,rate*2,2,16,0};
        WAVEFORMATEX* raw=nullptr;
        if(host)check(client->GetMixFormat(&raw),"Speaker mix format");
        std::unique_ptr<WAVEFORMATEX,decltype(&CoTaskMemFree)> mix(raw,CoTaskMemFree);
        WAVEFORMATEX isolatedFormat{WAVE_FORMAT_PCM,2,48000,192000,4,16,0};
        auto isolated=host&&!microphone&&voice?ReturnFreeAudio::open():ComPtr<IAudioClient>{};
        if(isolated)client=isolated;
        if(microphone || (!host&&voice)){
            ComPtr<IAudioClient2> communications;
            if(SUCCEEDED(client.As(&communications))){
                AudioClientProperties properties{};properties.cbSize=sizeof(properties);
                properties.eCategory=AudioCategory_Communications;
                communications->SetClientProperties(&properties);
            }
        }
        // Some headset microphones expose only 8/16 kHz. Let shared WASAPI
        // upsample these to the wire format before the downsampling loop.
        const bool convertMic=microphone&&raw&&raw->nSamplesPerSec<rate;
        auto fmt=isolated?&isolatedFormat:host&&!convertMic?raw:&pcm;
        if(!fmt || !fmt->nChannels || fmt->nSamplesPerSec<rate || fmt->nSamplesPerSec>384000)return;
        bool floating=fmt->wFormatTag==WAVE_FORMAT_IEEE_FLOAT;
        bool integer=fmt->wFormatTag==WAVE_FORMAT_PCM;
        if(fmt->wFormatTag==WAVE_FORMAT_EXTENSIBLE && fmt->cbSize>=22){
            auto sub=reinterpret_cast<WAVEFORMATEXTENSIBLE*>(fmt)->SubFormat;
            floating=sub==KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
            integer=sub==KSDATAFORMAT_SUBTYPE_PCM;
        }
        if(!(floating && fmt->wBitsPerSample==32) && !(integer && (fmt->wBitsPerSample==16 || fmt->wBitsPerSample==24 || fmt->wBitsPerSample==32)))return;
        if(fmt->nBlockAlign!=fmt->nChannels*(fmt->wBitsPerSample/8))return;
        DWORD flags=host&&!convertMic?(microphone?0u:AUDCLNT_STREAMFLAGS_LOOPBACK):(AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY);
        if(!isolated)check(client->Initialize(AUDCLNT_SHAREMODE_SHARED,flags,600000,0,fmt,nullptr),"Initialize speaker audio");
        ComPtr<IAudioCaptureClient> capture;
        ComPtr<IAudioRenderClient> render;
        UINT32 capacity=0;
        if(host)check(client->GetService(IID_PPV_ARGS(&capture)),"Speaker loopback");
        else {check(client->GetService(IID_PPV_ARGS(&render)),"Speaker playback");check(client->GetBufferSize(&capacity),"Playback capacity");}
        if(!live())return;
        check(client->Start(),"Start speaker audio");
        deviceStarted=true;
        std::array<int16_t,samples> block{};
        unsigned used=0,phase=0,count=0;
        int64_t waitingSince=0;
        constexpr unsigned prefill=3;
        double sum=0;
        while(live()){
            if(host){
                for(unsigned drained=0;drained<4 && live();++drained){
                    UINT32 available=0;
                    check(capture->GetNextPacketSize(&available),"Speaker packets");
                    if(!available)break;
                    BYTE* data=nullptr;DWORD status=0;UINT32 frames=0;
                    check(capture->GetBuffer(&data,&frames,&status,nullptr,nullptr),"Speaker samples");
                    struct ReleasePacket{
                        IAudioCaptureClient* client;
                        UINT32 frames;
                        ~ReleasePacket(){client->ReleaseBuffer(frames);}
                    } packet{capture.Get(),frames};
                    for(UINT32 i=0;i<frames;++i){
                        if(!(status&AUDCLNT_BUFFERFLAGS_SILENT)){
                            for(unsigned c=0;c<fmt->nChannels;++c){
                                size_t pos=size_t(i)*fmt->nChannels+c;
                                if(floating)sum+=reinterpret_cast<const float*>(data)[pos]*32768.0;
                                else if(fmt->wBitsPerSample==16)sum+=reinterpret_cast<const int16_t*>(data)[pos];
                                else if(fmt->wBitsPerSample==32)sum+=reinterpret_cast<const int32_t*>(data)[pos]/65536.0;
                                else{
                                    auto sample=data+pos*3;
                                    sum+=static_cast<int8_t>(sample[2])*256.0+sample[1]+sample[0]/256.0;
                                }
                            }
                        }
                        ++count;phase+=rate;
                        if(phase>=fmt->nSamplesPerSec){
                            phase-=fmt->nSamplesPerSec;
                            double value=sum/(count*fmt->nChannels);
                            block[used++]=static_cast<int16_t>(std::isfinite(value)?std::clamp(value,-32768.0,32767.0):0);
                            count=0;sum=0;
                            if(used==samples){
                                used=0;
                                if(!isolated&&!microphone&&voice&&voice->duck(microseconds()))block.fill(0);
                                if(live() && channel->bufferedAmount()<sizeof(block)*3)
                                    channel->send(reinterpret_cast<const std::byte*>(block.data()),sizeof(block));
                            }
                        }
                    }
                }
            }else{
                UINT32 padding=0;check(client->GetCurrentPadding(&padding),"Speaker padding");
                // Windows can wake us later than a 10 ms block. Refill in bounded bursts.
                for(unsigned writes=0;writes<3 && capacity>=padding+samples && padding<samples*3;++writes){
                    if(!padding){
                        std::lock_guard guard(inbox->lock);
                        if(inbox->blocks.empty()){waitingSince=0;break;}
                        auto now=microseconds();
                        if(!waitingSince)waitingSince=now;
                        if(inbox->blocks.size()<prefill && now-waitingSince<30000)break;
                        waitingSince=0;
                    }
                    rtc::binary next;
                    {std::lock_guard lock(inbox->lock);if(!inbox->blocks.empty()){next=std::move(inbox->blocks.front());inbox->blocks.pop_front();}}
                    if(!next.empty() && live()){
                        BYTE* dest=nullptr;check(render->GetBuffer(samples,&dest),"Playback buffer");
                        std::memcpy(dest,next.data(),next.size());
#ifdef THREE_TVIEW_AUDIO_TEST
                        // Exercise WASAPI silently, checking PCM before submission.
                        auto& stats=inbox->stats;
                        if(next[0]!=std::byte{0x55} || next.back()!=std::byte{0xaa})++stats.invalid;
                        check(render->ReleaseBuffer(samples,AUDCLNT_BUFFERFLAGS_SILENT),"Silent playback");
                        auto at=microseconds(),prior=stats.lastUs.exchange(at);
                        if(!prior)stats.firstUs=at;
                        else if(!padding)++stats.empty;
                        if(prior && at-prior>stats.maxGap)stats.maxGap=at-prior;
                        ++stats.played;
#else
                        if(voice)voice->played(reinterpret_cast<const int16_t*>(dest),samples,microseconds());
                        check(render->ReleaseBuffer(samples,0),"Release playback");
#endif
                        padding+=samples;
                    }else break;
                }
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(4));
        }
        client->Stop();
        client->Reset();
    }
public:
#ifdef THREE_TVIEW_AUDIO_TEST
    bool synthetic=false;
    bool fixtureReady()const{return live()&&inbox->requested;}
    void fixtureSend(const std::string& b){if(fixtureReady())channel->send(reinterpret_cast<const std::byte*>(b.data()),b.size());}
    std::string fixtureReceive(){
        std::lock_guard lock(inbox->lock);
        if(inbox->blocks.empty())return {};
        auto b=std::move(inbox->blocks.front());inbox->blocks.pop_front();
        return {reinterpret_cast<const char*>(b.data()),b.size()};
    }
    const Stats& measurements()const{return inbox->stats;}
#endif
    bool started()const{return deviceStarted.load() && live();}
    SystemAudio(rtc::PeerConnection& pc,bool isHost,std::function<bool()> allowed,uint16_t stream=10,std::shared_ptr<VoiceReturnGate> gate={}):sessionLive(std::move(allowed)),host(isHost),microphone(isHost && stream!=10),voice(std::move(gate)){
        rtc::DataChannelInit init;init.negotiated=true;init.id=stream;
        init.reliability.maxRetransmits=0;
        channel=pc.createDataChannel(stream==10?"3tviewer.system-audio.v1":"3tviewer.microphone.v1",init);
        channel->onMessage([box=inbox,isHost](rtc::message_variant data){
            if(!box->authorized)return;
            if(auto text=std::get_if<std::string>(&data)){
                if(isHost && *text=="listen")box->requested=true;
                if(!isHost && *text=="offer")box->offered=true;
            }else if(!isHost){
                auto& block=std::get<rtc::binary>(data);
                if(!box->offered || block.size()!=samples*sizeof(int16_t))return;
                std::lock_guard lock(box->lock);
                if(!box->authorized)return;
#ifdef THREE_TVIEW_AUDIO_TEST
                ++box->stats.accepted;
                if(box->blocks.size()>=6)++box->stats.discarded;
#endif
                if(box->blocks.size()>=6)box->blocks.pop_front();
                box->blocks.push_back(std::move(block));box->requested=true;
            }
        });
    }
    void tick(int64_t now,int64_t expires,bool enabled=true){
        if(!enabled || now>=expires || !sessionLive() || !channel->isOpen()){
            if(inbox->authorized.exchange(false)){
                liveUntil=0;nextDeviceAttempt=0;
                std::lock_guard lock(inbox->lock);
                inbox->blocks.clear();
            }
            return;
        }
        inbox->authorized=true;
        liveUntil=std::min<int64_t>(expires,now+500000);
        // Open only the authorized receiver on offer. A slow WASAPI activation
        // must not fill the PCM queue before playback can consume its first block.
        const bool prepareOutput=!host && inbox->offered;
        bool readyToListen=deviceStarted.load();
#ifdef THREE_TVIEW_AUDIO_TEST
        readyToListen=readyToListen||synthetic;
#endif
        if(!inbox->requested && (host || (prepareOutput && readyToListen)) && now-lastHello>=1000000){
            lastHello=now;channel->send(std::string(host?"offer":"listen"));
        }
#ifdef THREE_TVIEW_AUDIO_TEST
        if(synthetic)return;
#endif
        if(!deviceRunning && (inbox->requested || prepareOutput) && (now>=nextDeviceAttempt || cleanStop)){
            if(worker.joinable()){
                worker.join();
                std::lock_guard lock(inbox->lock);
                inbox->blocks.clear();
            }
            cleanStop=false;
            nextDeviceAttempt=now+1500000;
            deviceRunning=true;worker=std::thread([this]{audioLoop();});
        }
    }
    ~SystemAudio(){
        inbox->authorized=false;liveUntil=0;
        if(worker.joinable())worker.join();
        channel->resetCallbacks();
    }
};
}
