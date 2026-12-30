#pragma once
#include "shared.h"
#include <rtc/rtc.hpp>
#include <audioclient.h>
#include <avrt.h>
#pragma comment(lib,"avrt.lib")
#include <mmdeviceapi.h>
#include <array>
#include <ksmedia.h>
#include "audio_return.h"
#include "audio_resampler.h"
#include "../pcm_join.h"
#include "../media_wait.h"

namespace nova::net {
// Each PCM block is 10 ms. Share the original budget of six waiting blocks
// and three renderer blocks. When WASAPI has drained, a short burst may use
// the vacant slots. A block already in the device still counts against us.
class PlayoutQueue {
public:
    static constexpr unsigned sampleRate=AudioResampler::rate,samplesPerBlock=sampleRate/100;
    static constexpr unsigned deviceBlocks=3,waitingBlocks=6,totalBlocks=deviceBlocks+waitingBlocks;
private:
    struct Block {rtc::binary data;int64_t arrived;};
    std::deque<Block> blocks_;
    unsigned limit_=waitingBlocks;
    bool gap_=false;
public:
    size_t size()const{return blocks_.size();}
    void clear(){blocks_.clear();limit_=waitingBlocks;gap_=false;}
    bool gap()const{return gap_;}
    void padding(unsigned samplesInDevice){
        // Count partial device blocks as occupied until fully consumed.
        const auto used=std::min(samplesInDevice,totalBlocks*samplesPerBlock);
        limit_=totalBlocks-(used+samplesPerBlock-1)/samplesPerBlock;
    }
    unsigned enqueue(rtc::binary block,int64_t now){
        blocks_.push_back({std::move(block),now});
        unsigned dropped=0;
        while(blocks_.size()>limit_){blocks_.pop_front();++dropped;}
        if(dropped)gap_=true;
        return dropped;
    }
    unsigned expire(int64_t now){
        unsigned dropped=0;
        while(!blocks_.empty() && now-blocks_.front().arrived>=int64_t(limit_)*10000){
            blocks_.pop_front();++dropped;
            gap_=true;
        }
        return dropped;
    }
    rtc::binary take(){
        if(blocks_.empty())return {};
        gap_=false;
        auto data=std::move(blocks_.front().data);blocks_.pop_front();
        return data;
    }
};
// A separate negotiated SCTP stream carries 10 ms mono PCM blocks. No retry or
// unbounded backlog: late sound must not compete with input and video recovery.
class SystemAudio {
    static constexpr unsigned rate=PlayoutQueue::sampleRate,samples=PlayoutQueue::samplesPerBlock;
#ifdef THREE_TVIEW_AUDIO_TEST
public:
    struct Stats {
        std::atomic<unsigned> accepted{0},discarded{0},played{0},empty{0},attempts{0},invalid{0};
        std::atomic<int64_t> firstUs{0},lastUs{0},maxGap{0};
        std::atomic<int64_t> maxPollGap{0},maxArrivalGap{0};
        std::atomic<unsigned> expired{0},burstDrops{0};
        std::array<std::atomic<unsigned>,201> delayMs{};
        size_t percentile(unsigned p)const{
            const auto threshold=(played.load()*p+99)/100;
            unsigned sum=0;
            for(size_t i=0;i<delayMs.size();++i)
                if((sum+=delayMs[i].load())>=threshold)return i;
            return delayMs.size();
        }
    };
private:
#endif
    struct Inbox {
#ifdef THREE_TVIEW_AUDIO_TEST
        Stats stats;
        int64_t priorArrival=0;
#endif
        std::atomic_bool offered=false, requested=false;
        std::atomic<int64_t> until{0};
        std::atomic<uint64_t> generation{0};
        std::mutex lock;
        PlayoutQueue blocks;
    };
    std::shared_ptr<Inbox> inbox=std::make_shared<Inbox>();
    std::shared_ptr<rtc::DataChannel> channel;
    std::function<bool()> sessionLive;
    bool host,microphone;
    std::shared_ptr<VoiceReturnGate> voice;
    std::atomic_bool deviceRunning=false,deviceStarted=false;
    std::atomic_bool cleanStop=false;
    int64_t lastHello=0,nextDeviceAttempt=0;
    unsigned helloCount=0;
    uint64_t workerGeneration=0;
    std::thread worker;

    bool live()const{return microseconds()<inbox->until.load() && sessionLive() && channel->isOpen();}
    void audioLoop(uint64_t generation){
#ifdef THREE_TVIEW_AUDIO_TEST
        ++inbox->stats.attempts;
#endif
        nameThread(L"3TViewer system audio");
        if(SUCCEEDED(CoInitializeEx(nullptr,COINIT_MULTITHREADED))){
            try{
                runDevice(generation);
                // A healthy device stopped by the tick deadline is not a
                // failed activation. A fresh authorized tick may reopen it.
                cleanStop=deviceStarted.load();
            }catch(...){/* Losing an audio endpoint never ends a video session. */}
            CoUninitialize();
        }
        deviceStarted=false;
        deviceRunning=false;
    }
    void runDevice(uint64_t generation){
        const auto current=[&]{return live() && generation==inbox->generation.load();};
        if(!current())return;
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
        if(!current())return;
        AudioResampler resampler(fmt->nSamplesPerSec);
        PcmJoin<rate> join;
        check(client->Start(),"Start speaker audio");
        deviceStarted=true;
        std::array<int16_t,samples> block{};
        unsigned used=0;
        int64_t waitingSince=0;
        constexpr unsigned prefill=3;
        MediaWait deviceWait;
        // Register only this dedicated worker. Normal scheduling remains
        // available when MMCSS is disabled on the machine.
        struct AudioScheduling {
            DWORD index=0;
            HANDLE task=AvSetMmThreadCharacteristicsW(L"Audio",&index);
            ~AudioScheduling(){if(task)AvRevertMmThreadCharacteristics(task);}
        } scheduling;
#ifdef THREE_TVIEW_AUDIO_TEST
        int64_t priorPoll=0;
#endif
        while(current()){
            if(host){
                for(unsigned drained=0;drained<4 && current();++drained){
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
                    // Never splice a partial block from before a discontinuity
                    // onto fresh microphone/loopback samples.
                    if(status&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY){used=0;resampler.reset();}
                    for(UINT32 i=0;i<frames;++i){
                        double sum=0;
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
                        if(resampler.push(sum/fmt->nChannels,block[used])){
                            if(++used==samples){
                                used=0;
                                if(!isolated&&!microphone&&voice&&voice->duck(microseconds()))block.fill(0);
                                if(current() && channel->bufferedAmount()<sizeof(block)*3)
                                    channel->send(reinterpret_cast<const std::byte*>(block.data()),sizeof(block));
                            }
                        }
                    }
                }
            }else{
                UINT32 padding=0;check(client->GetCurrentPadding(&padding),"Speaker padding");
#ifdef THREE_TVIEW_AUDIO_TEST
                const auto poll=microseconds();
                if(priorPoll && poll-priorPoll>inbox->stats.maxPollGap)inbox->stats.maxPollGap=poll-priorPoll;
                priorPoll=poll;
#endif
                // Windows can wake us later than a 10 ms block. Refill in bounded bursts.
                constexpr auto target=PlayoutQueue::deviceBlocks*samples;
                for(unsigned writes=0;writes<PlayoutQueue::deviceBlocks && padding+samples<=std::min(capacity,target);++writes){
                    rtc::binary next;
                    {
                        std::lock_guard guard(inbox->lock);
                        if(generation!=inbox->generation.load())break;
                        inbox->blocks.padding(padding);
                        auto now=microseconds();
                        [[maybe_unused]] const auto expired=inbox->blocks.expire(now);
#ifdef THREE_TVIEW_AUDIO_TEST
                        inbox->stats.expired+=expired;
                        inbox->stats.discarded+=expired;
#endif
                        if(!inbox->blocks.size()){waitingSince=0;break;}
                        if(!padding){
                            if(!waitingSince)waitingSince=now;
                            if(inbox->blocks.size()<prefill && now-waitingSince<30000)break;
                        }
                        waitingSince=0;
                        join.dropped=inbox->blocks.gap();
                        next=inbox->blocks.take();
                        inbox->blocks.padding(padding+samples);
                    }
                    if(!next.empty() && current()){
                        BYTE* dest=nullptr;check(render->GetBuffer(samples,&dest),"Playback buffer");
                        std::memcpy(dest,next.data(),next.size());
                        join.prepare<samples>(dest,padding==0);
#ifdef THREE_TVIEW_AUDIO_TEST
                        // Exercise WASAPI silently, checking PCM before submission.
                        auto& stats=inbox->stats;
                        if(next[0]!=std::byte{0x55} || next.back()!=std::byte{0xaa})++stats.invalid;
                        check(render->ReleaseBuffer(samples,AUDCLNT_BUFFERFLAGS_SILENT),"Silent playback");
                        auto at=microseconds(),prior=stats.lastUs.exchange(at);
                        int64_t sent=0;
                        std::memcpy(&sent,next.data()+8,sizeof(sent));
                        if(sent<=0 || sent>at)++stats.invalid;
                        else ++stats.delayMs[std::min<int64_t>((at-sent+999)/1000,200)];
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
            deviceWait.pause(std::chrono::milliseconds(4));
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
        auto b=inbox->blocks.take();
        if(b.empty())return {};
        return {reinterpret_cast<const char*>(b.data()),b.size()};
    }
    const Stats& measurements()const{return inbox->stats;}
#endif
    bool started()const{return deviceStarted.load() && workerGeneration==inbox->generation.load() && live();}
    SystemAudio(rtc::PeerConnection& pc,bool isHost,std::function<bool()> allowed,uint16_t stream=10,std::shared_ptr<VoiceReturnGate> gate={}):sessionLive(std::move(allowed)),host(isHost),microphone(isHost && stream!=10),voice(std::move(gate)){
        rtc::DataChannelInit init;init.negotiated=true;init.id=stream;
        init.reliability.maxRetransmits=0;
        channel=pc.createDataChannel(stream==10?"3tviewer.system-audio.v1":"3tviewer.microphone.v1",init);
        channel->onMessage([box=inbox,isHost](rtc::message_variant data){
            const auto generation=box->generation.load();
            if(microseconds()>=box->until.load())return;
            if(auto text=std::get_if<std::string>(&data)){
                if(isHost && *text=="listen")box->requested=true;
                if(!isHost && *text=="offer")box->offered=true;
            }else if(!isHost){
                auto& block=std::get<rtc::binary>(data);
                if(!box->offered || block.size()!=samples*sizeof(int16_t))return;
                std::lock_guard lock(box->lock);
                const auto now=microseconds();
                if(generation!=box->generation.load() || now>=box->until.load())return;
                [[maybe_unused]] const auto dropped=box->blocks.enqueue(std::move(block),now);
#ifdef THREE_TVIEW_AUDIO_TEST
                ++box->stats.accepted;
                box->stats.burstDrops+=dropped;
                box->stats.discarded+=dropped;
                if(box->priorArrival && now-box->priorArrival>box->stats.maxArrivalGap)
                    box->stats.maxArrivalGap=now-box->priorArrival;
                box->priorArrival=now;
#endif
                box->requested=true;
            }
        });
    }
    void tick(int64_t now,int64_t expires,bool enabled=true){
        const bool allowed=enabled && now<expires && sessionLive() && channel->isOpen();
        const auto previous=inbox->until.load();
        if(previous && (!allowed || now>=previous)){
            // A rapid off/on must retire the old worker even if it missed
            // the muted tick while waiting for the audio endpoint.
            inbox->until=0;
            ++inbox->generation;
            nextDeviceAttempt=lastHello=0;helloCount=0;
            std::lock_guard lock(inbox->lock);
            inbox->blocks.clear();
        }
        if(!allowed)return;
        inbox->until=std::min<int64_t>(expires,now+500000);
        // Open only the authorized receiver on offer. A slow WASAPI activation
        // must not fill the PCM queue before playback can consume its first block.
        const bool prepareOutput=!host && inbox->offered;
        bool readyToListen=started();
#ifdef THREE_TVIEW_AUDIO_TEST
        readyToListen=readyToListen||synthetic;
#endif
        if(!inbox->requested && (host || (prepareOutput && readyToListen)) &&
           (!lastHello || now-lastHello>=(helloCount<3?200000:1000000))){
            if(helloCount<3)++helloCount;
            lastHello=now;
            // A channel can close between isOpen and send. Retry only on
            // a later authorized tick, using the same bounded cadence.
            try{channel->send(std::string(host?"offer":"listen"));}catch(const std::exception&){return;}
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
            workerGeneration=inbox->generation.load();
            deviceRunning=true;worker=std::thread([this,generation=workerGeneration]{audioLoop(generation);});
        }
    }
    ~SystemAudio(){
        inbox->until=0;
        if(worker.joinable())worker.join();
        channel->resetCallbacks();
    }
};
}
