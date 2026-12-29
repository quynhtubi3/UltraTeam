#pragma once
#include <windows.h>
#include <mmsystem.h>
#include <cstring>

namespace nova::call {
// Start on the first block. One reserve slot covers late WinMM completions
// without allowing a backlog greater than 80 ms.
inline constexpr unsigned speakerBlocks=4;
struct VoiceBlock {
    char data[640];
    WAVEHDR h{data,640};
};

// WinMM completes capture headers in submission order. Keep the last 60 ms
// when a delayed reader wakes up and always return discarded blocks as well.
template<class Requeue>
int readVoice(VoiceBlock (&mic)[8],unsigned& next,HANDLE ready,char* dst,Requeue requeue){
    // Reset first so a completion during the header scan still wakes us.
    if(!ResetEvent(ready))return -1;
    auto done=[&](unsigned offset){return (mic[(next+offset)%8].h.dwFlags&WHDR_DONE)!=0;};
    if(!done(0) && WaitForSingleObject(ready,40)==WAIT_FAILED)return -1;
    unsigned available=0;
    while(available<8 && done(available))++available;
    while(available){
        auto& b=mic[next++%8];
        const bool use=available<=3 && b.h.dwBytesRecorded==sizeof b.data;
        if(use)std::memcpy(dst,b.data,sizeof b.data);
        b.h.dwBytesRecorded=0;
        if(!requeue(b.h))return -1;
        if(use)return sizeof b.data;
        --available;
    }
    return 0;
}

template<class Submit>
int writeVoice(VoiceBlock (&speaker)[speakerBlocks],const char* src,Submit submit){
    for(auto& b:speaker)if(!(b.h.dwFlags&WHDR_INQUEUE)){
        std::memcpy(b.data,src,sizeof b.data);
        return submit(b.h)?1:0;
    }
    return 2; // Full but healthy. Do not duck the desktop mix.
}
}
