#pragma once
#include "common.h"
#include <array>
namespace nova {
// Bounded, nonblocking timestamp queries. Unavailable/disjoint results are never reported as zero.
class GpuTimer {
    struct Slot {
        ComPtr<ID3D11Query> disjoint,start,end;
        bool pending=false; LONGLONG pts=0;
    };
    std::array<Slot,8> slots_;
    ID3D11DeviceContext* context_;
    Slot* active_=nullptr;
    std::ofstream csv_;
public:
    std::vector<double> conversionMs;
    uint64_t missed=0,disjoint=0;
    GpuTimer(ID3D11Device* device,ID3D11DeviceContext* context,const std::filesystem::path& file) : context_(context),csv_(file) {
        if(!csv_) throw std::runtime_error("Cannot open GPU timing CSV");
        csv_ << "pts_100ns,gpu_command_interval_ms\n";
        for(auto& slot:slots_) {
            D3D11_QUERY_DESC d{D3D11_QUERY_TIMESTAMP_DISJOINT,0};
            check(device->CreateQuery(&d,&slot.disjoint),"GPU disjoint query");
            d.Query=D3D11_QUERY_TIMESTAMP;
            check(device->CreateQuery(&d,&slot.start),"GPU timestamp start");
            check(device->CreateQuery(&d,&slot.end),"GPU timestamp end");
        }
    }
    void poll() {
        for(auto& slot:slots_) {
            if(!slot.pending) continue;
            D3D11_QUERY_DATA_TIMESTAMP_DISJOINT d{}; UINT64 start=0,end=0;
            HRESULT hr=context_->GetData(slot.disjoint.Get(),&d,sizeof(d),D3D11_ASYNC_GETDATA_DONOTFLUSH);
            check(hr,"GPU disjoint GetData"); if(hr==S_FALSE) continue;
            if(d.Disjoint || !d.Frequency) { ++disjoint; slot.pending=false; continue; }
            HRESULT a=context_->GetData(slot.start.Get(),&start,sizeof(start),D3D11_ASYNC_GETDATA_DONOTFLUSH);
            HRESULT b=context_->GetData(slot.end.Get(),&end,sizeof(end),D3D11_ASYNC_GETDATA_DONOTFLUSH);
            check(a,"GPU start GetData"); check(b,"GPU end GetData"); if(a==S_FALSE || b==S_FALSE) continue;
            if(end<start) { ++disjoint; slot.pending=false; continue; }
            double duration=1000.0*static_cast<double>(end-start)/static_cast<double>(d.Frequency);
            conversionMs.push_back(duration); csv_ << slot.pts << ',' << duration << '\n'; slot.pending=false;
        }
    }
    void finish() {
        poll(); csv_.flush();
        if(!csv_) throw std::runtime_error("GPU timestamp CSV write/flush failed");
    }
    void begin(LONGLONG pts) {
        poll(); active_=nullptr;
        for(auto& slot:slots_) if(!slot.pending) { active_=&slot; break; }
        if(!active_) { ++missed; return; }
        active_->pts=pts;
        context_->Begin(active_->disjoint.Get()); context_->End(active_->start.Get());
    }
    void end() {
        if(!active_) return;
        context_->End(active_->end.Get()); context_->End(active_->disjoint.Get()); active_->pending=true; active_=nullptr;
    }
};
}
