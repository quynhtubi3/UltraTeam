#pragma once
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <vector>

namespace nova::net {
// Causal low-pass resampler. One instance per capture worker, never shared
// between devices or authorizations. Rates validated by SystemAudio.
class AudioResampler {
    static constexpr unsigned phases=128, maxTaps=512;
    const unsigned input;
    unsigned taps=0, phase=0, head=0;
    std::array<float,2*maxTaps> history{};
    std::vector<float> kernel;
public:
    static constexpr unsigned rate=24000;
    explicit AudioResampler(unsigned hz):input(hz){
        if(input==rate)return;
        // 32 output sample periods, ~0.67 ms group delay. Precompute only
        // one phase for integer ratios (including 48 kHz loopback).
        taps=2*((16*input+rate-1)/rate);
        const unsigned rows=input%rate?phases:1;
        kernel.resize(rows*taps);
        constexpr double pi=3.141592653589793;
        const double cutoff=10000.0/input;
        for(unsigned row=0;row<rows;++row){
            auto coeff=kernel.data()+row*taps;
            double gain=0;
            for(unsigned i=0;i<taps;++i){
                const double x=double(i)-0.5*(taps-1)-double(row)/phases;
                const double window=0.5-0.5*std::cos(2*pi*i/(taps-1));
                const double sinc=x==0?2*cutoff:std::sin(2*pi*cutoff*x)/(pi*x);
                coeff[i]=static_cast<float>(window*sinc);
                gain+=coeff[i];
            }
            for(unsigned i=0;i<taps;++i)coeff[i]=static_cast<float>(coeff[i]/gain);
        }
    }
    void reset(){phase=head=0;history.fill(0);}
    bool push(double mono,int16_t& out){
        if(!std::isfinite(mono))mono=0;
        if(taps){
            head=head?head-1:taps-1;
            history[head]=history[head+taps]=static_cast<float>(std::clamp(mono,-65536.0,65536.0));
            phase+=rate;
            if(phase<input)return false;
            phase-=input;
            const auto coeff=kernel.data()+(phase*phases/rate)*taps;
            const auto data=history.data()+head;
            mono=0;
            for(unsigned i=0;i<taps;++i)mono+=coeff[i]*data[i];
        }
        out=static_cast<int16_t>(std::clamp(mono,-32768.0,32767.0));
        return true;
    }
};
}
