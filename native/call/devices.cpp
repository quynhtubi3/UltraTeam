#include "../network/camera.h"
#include <mmsystem.h>
struct Voice {
    HWAVEIN in{};
    HWAVEOUT out{};
    struct Block {char data[640]; WAVEHDR h{data,640};};
    Block mic[8],speaker[8];
    unsigned next=0;
    bool start(int kind){
        WAVEFORMATEX fmt{WAVE_FORMAT_PCM,1,16000,32000,2,16,0};
        if(kind!=3&&waveInOpen(&in,WAVE_MAPPER,&fmt,0,0,0))return false;
        if(kind!=4&&waveOutOpen(&out,WAVE_MAPPER,&fmt,0,0,0))return false;
        if(in)for(auto& b:mic)if(waveInPrepareHeader(in,&b.h,sizeof b.h)||waveInAddBuffer(in,&b.h,sizeof b.h))return false;
        if(out)for(auto& b:speaker)if(waveOutPrepareHeader(out,&b.h,sizeof b.h))return false;
        return !in||!waveInStart(in);
    }
    ~Voice(){
        if(in){waveInReset(in);for(auto& b:mic)waveInUnprepareHeader(in,&b.h,sizeof b.h);waveInClose(in);}
        if(out){waveOutReset(out);for(auto& b:speaker)waveOutUnprepareHeader(out,&b.h,sizeof b.h);waveOutClose(out);}
    }
};
#define API extern "C" __declspec(dllexport)
API void* deviceOpen(int kind) try {
    if(kind==2)return new nova::net::CameraCapture;
    auto v=std::make_unique<Voice>();
    return v->start(kind)?v.release():nullptr;
}catch(...){return nullptr;}
// Called by the capture thread only, between two chat routes.
API int resetVoice(void* p,int resume){
    auto& v=*static_cast<Voice*>(p);
    if(!v.in||waveInReset(v.in))return 0;
    v.next=0;
    if(!resume)return 1;
    for(auto& b:v.mic){
        b.h.dwBytesRecorded=0;
        if(waveInAddBuffer(v.in,&b.h,sizeof b.h))return 0;
    }
    return waveInStart(v.in)==MMSYSERR_NOERROR;
}
API int deviceRead(void* p,int kind,char* dst) try{
    if(kind==2){
        auto& c=*static_cast<nova::net::CameraCapture*>(p);
        if(!c.tick(nova::net::microseconds()+750000))return -1;
        auto f=c.pop();
        if(!f||f->size()>10000)return 0;
        memcpy(dst,f->data(),f->size());return (int)f->size();
    }
    auto& v=*static_cast<Voice*>(p);
    auto& b=v.mic[v.next%8];
    if(!(b.h.dwFlags&WHDR_DONE))return 0;
    int n=b.h.dwBytesRecorded;
    if(n==640)memcpy(dst,b.data,640);
    ++v.next;
    if(waveInAddBuffer(v.in,&b.h,sizeof b.h))return -1;
    return n==640?640:0;
}catch(...){return -1;}
// Return false only for an unusable endpoint. A full queue drops the late
// packet, without reopening a healthy speaker or adding more playback delay.
API int tryPlayVoice(Voice* p,const char* src){
    if(!p || !p->out || !src)return 0;
    for(auto& b:p->speaker)if(!(b.h.dwFlags&WHDR_INQUEUE)){
        memcpy(b.data,src,640);
        return waveOutWrite(p->out,&b.h,sizeof b.h)==MMSYSERR_NOERROR;
    }
    return 1;
}
API void playVoice(Voice* p,const char* src){(void)tryPlayVoice(p,src);}
API void deviceClose(void* p,int kind){
    if(kind==2)delete static_cast<nova::net::CameraCapture*>(p);
    else delete static_cast<Voice*>(p);
}
