#pragma once
#include "common.h"
#include <pdh.h>
#include <pdhmsg.h>
#include <deque>
#include <sstream>
namespace nova {
class ResourceTelemetry {
    PDH_HQUERY query_=nullptr;
    PDH_HCOUNTER counter_=nullptr;
    PDH_STATUS gpuStatus_=ERROR_SUCCESS;
    bool gpuUnavailableLogged_=false;
    int64_t started_=ticks(),last_=started_;
    uint64_t previousFrames_=0,previousBytes_=0,previousCpu_=0;
    std::ofstream csv_,engines_;
    std::deque<double> latency_;
    static uint64_t cpuTicks() {
        FILETIME created{},exited{},kernel{},user{};
        check(GetProcessTimes(GetCurrentProcess(),&created,&exited,&kernel,&user)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Live process CPU counters");
        auto value=[](FILETIME f){return (static_cast<uint64_t>(f.dwHighDateTime)<<32)|f.dwLowDateTime;};
        return value(kernel)+value(user);
    }
    double gpuPercent(double elapsed) {
        double peak=NAN;
        if(counter_) {
            gpuStatus_=PdhCollectQueryData(query_);
            if(gpuStatus_==ERROR_SUCCESS) {
                DWORD size=0,count=0;
                gpuStatus_=PdhGetFormattedCounterArrayW(counter_,PDH_FMT_DOUBLE,&size,&count,nullptr);
                if(gpuStatus_==PDH_MORE_DATA && size<=16*1024*1024) {
                    std::vector<BYTE> memory(size);
                    auto items=reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W*>(memory.data());
                    gpuStatus_=PdhGetFormattedCounterArrayW(counter_,PDH_FMT_DOUBLE,&size,&count,items);
                    if(gpuStatus_==ERROR_SUCCESS) {
                        const auto prefix=L"pid_"+std::to_wstring(GetCurrentProcessId())+L"_";
                        for(DWORD i=0;i<count;++i) {
                            auto& item=items[i];
                            if(!item.szName || std::wstring_view(item.szName).find(prefix)!=0 ||
                                (item.FmtValue.CStatus!=PDH_CSTATUS_VALID_DATA && item.FmtValue.CStatus!=PDH_CSTATUS_NEW_DATA) ||
                                !std::isfinite(item.FmtValue.doubleValue) || item.FmtValue.doubleValue<0) continue;
                            double v=std::clamp(item.FmtValue.doubleValue,0.0,100.0);
                            peak=std::isnan(peak)?v:std::max(peak,v);
                            engines_ << elapsed << ',' << utf8(item.szName) << ',' << v << '\n';
                        }
                    }
                }
            }
        }
        if(std::isnan(peak) && !gpuUnavailableLogged_) {
            std::cout << "GPU_UTILIZATION_UNAVAILABLE status=0x" << std::hex << static_cast<ULONG>(gpuStatus_) << std::dec
                << " (counter missing/no valid process-engine sample; never substituted with zero)\n";
            gpuUnavailableLogged_=true;
        }
        return peak;
    }
public:
    UINT samples=0;
    UINT validGpuSamples=0;
    double lastFps=NAN,lastCpu=NAN,lastGpu=NAN,lastP95=NAN;
    SIZE_T lastPrivate=0;
    explicit ResourceTelemetry(const std::filesystem::path& frameCsv) {
        auto path=frameCsv; path.replace_extension(L"resources.csv"); csv_.open(path);
        path=frameCsv; path.replace_extension(L"gpu-engines.csv"); engines_.open(path);
        if(!csv_ || !engines_) throw std::runtime_error("Cannot open live resource telemetry CSVs");
        csv_ << "elapsed_s,presented_frames,interval_fps,interval_bitrate_bps,cpu_machine_pct,private_bytes,working_set_bytes,process_handles,gdi_objects,user_objects,gpu_busiest_process_engine_pct,rolling_p95_event_to_present_return_ms,max_inflight_frames\n";
        engines_ << "elapsed_s,process_engine_instance,utilization_pct\n";
        previousCpu_=cpuTicks();
        gpuStatus_=PdhOpenQueryW(nullptr,0,&query_);
        if(gpuStatus_==ERROR_SUCCESS) {
            gpuStatus_=PdhAddEnglishCounterW(query_,L"\\GPU Engine(*)\\Utilization Percentage",0,&counter_);
            if(gpuStatus_==ERROR_SUCCESS) gpuStatus_=PdhCollectQueryData(query_);
            else counter_=nullptr;
        }
    }
    ~ResourceTelemetry() { if(query_) PdhCloseQuery(query_); }
    ResourceTelemetry(const ResourceTelemetry&)=delete;
    void observe(double eventToPresentMs) {
        latency_.push_back(eventToPresentMs); if(latency_.size()>120) latency_.pop_front();
    }
    bool sample(uint64_t frames,uint64_t bytes,bool force=false) {
        const auto now=ticks(); const double interval=ms(now-last_)/1000.0,elapsed=ms(now-started_)/1000.0;
        if(interval<=0 || (!force && samples && interval<1.0)) return false;
        const auto cpu=cpuTicks();
        lastCpu=100.0*static_cast<double>(cpu-previousCpu_)/10000000.0/interval/GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
        lastFps=static_cast<double>(frames-previousFrames_)/interval;
        const double bitrate=static_cast<double>(bytes-previousBytes_)*8.0/interval;
        PROCESS_MEMORY_COUNTERS_EX memory{}; memory.cb=sizeof(memory);
        check(GetProcessMemoryInfo(GetCurrentProcess(),reinterpret_cast<PROCESS_MEMORY_COUNTERS*>(&memory),sizeof(memory))?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Live process memory");
        lastPrivate=memory.PrivateUsage;
        DWORD handles=0; check(GetProcessHandleCount(GetCurrentProcess(),&handles)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Process handles");
        lastGpu=gpuPercent(elapsed); if(std::isfinite(lastGpu)) ++validGpuSamples;
        lastP95=percentile(std::vector<double>(latency_.begin(),latency_.end()),0.95);
        csv_ << std::fixed << std::setprecision(4) << elapsed << ',' << frames << ',' << lastFps << ',' << bitrate << ',' << lastCpu << ','
            << memory.PrivateUsage << ',' << memory.WorkingSetSize << ',' << handles << ','
            << GetGuiResources(GetCurrentProcess(),GR_GDIOBJECTS) << ',' << GetGuiResources(GetCurrentProcess(),GR_USEROBJECTS) << ',';
        if(std::isfinite(lastGpu)) csv_ << lastGpu;
        csv_ << ','; if(std::isfinite(lastP95)) csv_ << lastP95;
        csv_ << ",1\n";
        last_=now; previousFrames_=frames; previousBytes_=bytes; previousCpu_=cpu; ++samples; return true;
    }
    std::wstring title(const Options& o,uint64_t frames) const {
        std::wostringstream text;
        text << L"3TView | LOCAL CAPTURE ACTIVE | " << frames << L" decoded frames presented | " << o.profile << std::fixed << std::setprecision(1)
            << L" | " << lastFps << L" FPS | CPU " << lastCpu << L"% | GPU ";
        if(std::isfinite(lastGpu)) text << lastGpu << L"%"; else text << L"n/a";
        text << L" | RAM " << lastPrivate/(1024*1024) << L" MiB | P95 " << lastP95 << L" ms (Present return) | Esc";
        return text.str();
    }
    void finish(uint64_t frames,uint64_t bytes) {
        sample(frames,bytes,true); csv_.flush(); engines_.flush();
        if(!csv_ || !engines_) throw std::runtime_error("Live resource CSV write failed");
    }
};
}
