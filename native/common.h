#pragma once
#include <windows.h>
#include <wrl/client.h>
#include <d3d11.h>
#include <d3d10.h>
#include <psapi.h>
#include <dxgi1_2.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mftransform.h>
#include <mferror.h>
#include <codecapi.h>
#include <wmcodecdsp.h>
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <functional>
#include <iomanip>
#include <iostream>
#include <mutex>
#include <optional>
#include <stdexcept>
#include <string>
#include <thread>
#include <vector>

namespace nova {
using Microsoft::WRL::ComPtr;
struct Cancelled : std::exception { const char* what() const noexcept override { return "Local capture cancelled"; } };
inline void cancellationPoint(const std::atomic_bool& stop) { if(stop) throw Cancelled{}; }
struct Error : std::runtime_error {
    HRESULT hr;
    Error(HRESULT code, const char* where) : std::runtime_error(where), hr(code) {}
};
inline void check(HRESULT hr, const char* where) { if (FAILED(hr)) throw Error(hr, where); }
inline int64_t ticks() { LARGE_INTEGER t; QueryPerformanceCounter(&t); return t.QuadPart; }
inline int64_t frequency() { static int64_t f = [] { LARGE_INTEGER v; QueryPerformanceFrequency(&v); return v.QuadPart; }(); return f; }
inline double ms(int64_t ticksValue) { return 1000.0 * static_cast<double>(ticksValue) / static_cast<double>(frequency()); }
inline std::string utf8(const wchar_t* s) {
    int n = WideCharToMultiByte(CP_UTF8, 0, s, -1, nullptr, 0, nullptr, nullptr);
    if (n < 1) return {};
    std::string out(static_cast<size_t>(n), '\0');
    WideCharToMultiByte(CP_UTF8, 0, s, -1, out.data(), n, nullptr, nullptr);
    out.pop_back(); return out;
}
inline void logHr(const char* label, HRESULT hr) {
    std::cout << label << " hr=0x" << std::hex << static_cast<uint32_t>(hr) << std::dec << '\n';
}
struct ComRuntime {
    ComRuntime() { check(CoInitializeEx(nullptr, COINIT_MULTITHREADED), "CoInitializeEx");
        HRESULT h = MFStartup(MF_VERSION); if (FAILED(h)) { CoUninitialize(); check(h, "MFStartup"); } }
    ~ComRuntime() { MFShutdown(); CoUninitialize(); }
    ComRuntime(const ComRuntime&)=delete;
    ComRuntime& operator=(const ComRuntime&)=delete;
};
struct Options {
    UINT output = 0, width = 1920, height = 1080, fps = 30, bitrate = 8000000, seconds = 15, listenSeconds = 0;
    bool allowSoftware = false, probeOnly = false, verifyContent = false, softwareDecoder = false, fullReadback = false;
    std::wstring profile = L"balanced";
    bool widthExplicit=false, heightExplicit=false, fpsExplicit=false, bitrateExplicit=false;
    std::filesystem::path result = L"artifacts/latest.csv";
};
inline void validateMediaFormat(const Options& o) {
    if(o.softwareDecoder && !o.allowSoftware) throw std::invalid_argument("--software-decoder requires --allow-software");
    if (!o.width || !o.height || (o.width % 2) || (o.height % 2) || o.width > 7680 || o.height > 4320 ||
        !o.fps || o.fps > 120 || o.bitrate < 100000 || o.bitrate > 100000000)
        throw std::invalid_argument("Invalid dimensions/rate/duration; even dimensions required");
}
// Run limits belong to the launch mode; negotiated formats only change media fields.
inline void validate(const Options& o, UINT maxSeconds = 3600) {
    validateMediaFormat(o);
    if (!o.seconds || o.seconds > maxSeconds || o.listenSeconds > 604800)
        throw std::invalid_argument("Invalid run or listen duration");
}
inline double percentile(std::vector<double> values, double p) {
    if(!std::isfinite(p) || p<=0 || p>1) throw std::invalid_argument("Percentile must be in (0,1]");
    if (values.empty()) return NAN;
    for(double value:values) if(!std::isfinite(value)) throw std::invalid_argument("Non-finite percentile observation");
    std::sort(values.begin(), values.end());
    return values[static_cast<size_t>(std::ceil(p * static_cast<double>(values.size()))) - 1];
}
// MFTs may issue multiple NeedInput events before the caller submits any samples.
class InputCredits {
    UINT count_=0;
public:
    bool ready() const { return count_!=0; }
    UINT count() const { return count_; }
    void add() { if(count_==UINT_MAX) throw std::runtime_error("MFT input credit overflow"); ++count_; }
    void consume() { if(!count_) throw std::logic_error("No MFT input credit"); --count_; }
    void reset() { count_=0; }
};
inline bool mftProvidesSample(DWORD flags) { return (flags&(MFT_OUTPUT_STREAM_PROVIDES_SAMPLES|MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES))!=0; }
inline bool mftHasSample(DWORD status) { return (status&MFT_OUTPUT_DATA_BUFFER_NO_SAMPLE)!=MFT_OUTPUT_DATA_BUFFER_NO_SAMPLE; }
inline void checkMftEvents(IMFCollection* events) {
    if(!events) return;
    DWORD count=0; check(events->GetElementCount(&count),"MFT event count");
    for(DWORD i=0;i<count;++i) {
        ComPtr<IUnknown> object; check(events->GetElement(i,&object),"MFT event element");
        ComPtr<IMFMediaEvent> event; check(object.As(&event),"MFT in-band event");
        HRESULT status=S_OK; check(event->GetStatus(&status),"MFT in-band event status"); check(status,"MFT in-band failure");
        MediaEventType type=MEUnknown; check(event->GetType(&type),"MFT in-band event type");
        if(type==MEError) throw Error(E_FAIL,"MFT in-band MEError");
    }
}
struct RunBudget {
    std::optional<std::chrono::steady_clock::time_point> deadline;
    std::chrono::steady_clock::time_point start(UINT seconds) {
        if(!deadline) deadline=std::chrono::steady_clock::now()+std::chrono::seconds(seconds);
        return *deadline;
    }
};
inline RECT fitRect(UINT sourceWidth,UINT sourceHeight,UINT targetWidth,UINT targetHeight) {
    if(!sourceWidth || !sourceHeight || !targetWidth || !targetHeight) throw std::invalid_argument("Empty render dimensions");
    UINT w=targetWidth,h=targetHeight;
    if(static_cast<uint64_t>(targetWidth)*sourceHeight>static_cast<uint64_t>(targetHeight)*sourceWidth)
        w=std::max<UINT>(1,static_cast<UINT>(static_cast<uint64_t>(targetHeight)*sourceWidth/sourceHeight));
    else h=std::max<UINT>(1,static_cast<UINT>(static_cast<uint64_t>(targetWidth)*sourceHeight/sourceWidth));
    LONG x=static_cast<LONG>((targetWidth-w)/2),y=static_cast<LONG>((targetHeight-h)/2);
    return {x,y,x+static_cast<LONG>(w),y+static_cast<LONG>(h)};
}
// Scalar diagnostics only. One queued notification; the UI consumes the latest title without blocking a media worker.
struct DiagnosticTitle {
    std::mutex mutex; std::wstring text; std::atomic_bool pending=false;
    void publish(HWND window,std::wstring value) {
        { std::lock_guard lock(mutex); text=std::move(value); }
        if(!pending.exchange(true) && !PostMessageW(window,WM_APP+1,0,0)) pending=false;
    }
    std::wstring consume() { std::lock_guard lock(mutex); pending=false; return text; }
};
inline DiagnosticTitle diagnosticTitle;
// One outstanding raw frame; compressed dependency chains are never dropped.
struct FrameTiming {
    LONGLONG pts = 0; int64_t desktop = 0, acquired = 0, converted = 0, submitted = 0, encoded = 0, decoded = 0, presented = 0;
    double acquireMs = 0; UINT dirty = 0, moved = 0, coalesced = 0; DWORD bytes = 0;
    bool pointerOnly=false;
    // Retained so the incremental readback can copy only changed pixels. Both
    // lists are capped; a cap hit makes the planner fall back to a full readback.
    std::vector<RECT> dirtyRects;
    std::vector<DXGI_OUTDUPL_MOVE_RECT> moveRects;
};
}
