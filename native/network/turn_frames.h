#pragma once
#include <vector>
#include <cstdint>
#include <stdexcept>
#include <algorithm>

namespace nova::relay {
using Bytes = std::vector<uint8_t>;
inline size_t frameSize(const uint8_t* p) {
    const unsigned type = p[0]*256u+p[1], length = p[2]*256u+p[3];
    if(type>=0x4000 && type<=0x4fff) return 4+length;
    if(type>=0x4000 || length%4) throw std::invalid_argument("TURN header");
    return 20+length;
}
inline size_t padded(size_t n) { return (n+3)&~size_t(3); }
inline void validate(const uint8_t* p,size_t n) {
    if(n<4 || frameSize(p)!=n || (p[0]<0x40 &&
        (p[4]!=0x21 || p[5]!=0x12 || p[6]!=0xa4 || p[7]!=0x42)))
        throw std::invalid_argument("TURN frame");
}
class Frames {
    Bytes pending;
public:
    template<class Emit> void feed(const uint8_t* p,size_t size,Emit emit) {
        if(size>16384 || pending.size()>65552) throw std::length_error("TURN stream");
        pending.insert(pending.end(),p,p+size);
        size_t at=0;
        while(pending.size()-at>=4) {
            const auto* start=pending.data()+at;
            const auto n=frameSize(start);
            if(pending.size()-at<padded(n)) break;
            validate(start,n);
            emit(Bytes(start,start+n));
            at+=padded(n);
        }
        pending.erase(pending.begin(),pending.begin()+at);
    }
};
}
