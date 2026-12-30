#pragma once
#include <cstdint>
#include <cstring>

namespace nova {
// Join only known gaps. Leave continuous speech and the packet length intact.
// Byte access also works with the unaligned WinMM buffers.
template<unsigned Rate>
struct PcmJoin {
    int16_t tail=0;
    bool dropped=false;
    template<unsigned Samples>
    void prepare(void* block,bool drained){
        constexpr unsigned ramp=Rate/500; // 2 ms
        static_assert(Samples>=ramp && ramp>1);
        auto p=static_cast<unsigned char*>(block);
        if(drained || dropped){
            const int start=drained?0:tail;
            for(int i=0;i<int(ramp);++i){
                int16_t v;
                std::memcpy(&v,p+2*i,2);
                v=static_cast<int16_t>(start+(int(v)-start)*i/int(ramp-1));
                std::memcpy(p+2*i,&v,2);
            }
        }
        std::memcpy(&tail,p+2*(Samples-1),2);
        dropped=false;
    }
};
}
