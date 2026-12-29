#include "../native/call/voice_buffers.h"
#include <iostream>
#include <stdexcept>

using namespace nova::call;
void require(bool ok){if(!ok)throw std::runtime_error("Voice buffer contract");}

int main(){
    // A real event and synthetic headers. No capture or playback device is opened.
    HANDLE event=CreateEvent(nullptr,TRUE,FALSE,nullptr);
    require(event!=nullptr);
    static_assert(speakerBlocks==4);
    VoiceBlock input[8]{},output[speakerBlocks]{};
    char data[640]{};
    unsigned next=0,returned=0;
    auto giveBack=[&](WAVEHDR& h){
        require(h.dwBytesRecorded==0);
        h.dwFlags=WHDR_INQUEUE;++returned;return true;
    };
    auto read=[&]{return readVoice(input,next,event,data,giveBack);};
    auto complete=[&](unsigned offset,char marker,DWORD bytes=640){
        auto& b=input[(next+offset)%8];
        std::memset(b.data,marker,sizeof b.data);
        b.h.dwFlags=WHDR_DONE;b.h.dwBytesRecorded=bytes;
        SetEvent(event);
    };
    require(read()==0&&next==0);
    for(unsigned n=1;n<=8;++n){
        const unsigned before=returned;
        for(unsigned i=0;i<n;++i)complete(i,static_cast<char>(i+1));
        for(unsigned i=n>3?n-3:0;i<n;++i){
            require(read()==640);
            for(char sample:data)require(sample==static_cast<char>(i+1));
        }
        require(returned==before+n);
    }
    complete(0,77,320);complete(1,78);
    require(read()==640&&data[0]==78);
    complete(0,79);
    require(readVoice(input,next,event,data,[](WAVEHDR&){return false;})==-1);
    CloseHandle(event);
    auto submit=[](WAVEHDR& h){h.dwFlags=WHDR_INQUEUE;return true;};
    for(unsigned marker=1;marker<=speakerBlocks;++marker){
        data[0]=static_cast<char>(marker);
        require(writeVoice(output,data,submit)==1);
    }
    require(writeVoice(output,data,submit)==2);
    for(unsigned i=0;i<speakerBlocks;++i)require(output[i].data[0]==int(i+1));
    output[1].h.dwFlags=WHDR_DONE;
    require(writeVoice(output,data,[](WAVEHDR&){return false;})==0);
    require(writeVoice(output,data,submit)==1);
    std::cout<<"VOICE_BUFFERS_OK wrap backlog partial device_error output_full\n";
}
