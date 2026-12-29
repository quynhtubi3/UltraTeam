#include "network/media.h"

namespace nova::win7 {
namespace {
// The worker stays on the interactive desktop it started on. Never attach
// to Winlogon or switch desktops to continue capture after an access loss.
bool isDefault(HDESK desk){
    wchar_t name[128]{};
    DWORD bytes=0;
    return desk && GetUserObjectInformationW(desk,UOI_NAME,name,sizeof(name),&bytes) &&
           _wcsicmp(name,L"Default")==0;
}
bool interactive(){
    if(!isDefault(GetThreadDesktop(GetCurrentThreadId())))return false;
    const auto desk=OpenInputDesktop(0,FALSE,DESKTOP_READOBJECTS);
    if(!desk)return false;
    const bool ok=isDefault(desk);
    CloseDesktop(desk);
    return ok;
}
bool matches(const RECT& rect,const std::wstring& name){
    MONITORINFOEXW info{};info.cbSize=sizeof(info);
    DEVMODEW mode{};mode.dmSize=sizeof(mode);
    return GetMonitorInfoW(MonitorFromRect(&rect,MONITOR_DEFAULTTONULL),&info) &&
        EqualRect(&rect,&info.rcMonitor) && name==info.szDevice &&
        EnumDisplaySettingsW(info.szDevice,ENUM_CURRENT_SETTINGS,&mode) &&
        mode.dmPosition.x==rect.left && mode.dmPosition.y==rect.top &&
        DWORD(rect.right-rect.left)==mode.dmPelsWidth && DWORD(rect.bottom-rect.top)==mode.dmPelsHeight;
}
struct WindowDc {
    HWND owner;
    HDC dc;
    explicit WindowDc(HWND hwnd):owner(hwnd),dc(GetDC(hwnd)){}
    ~WindowDc(){if(dc)ReleaseDC(owner,dc);}
};
// A worker owns one embedded video window. Serialize painting with resize
// and teardown so the window never holds a reference to a freed DIB.
std::mutex paintMutex;
Display* visible=nullptr;
HWND target=nullptr;
bool paint(HDC dc,const RECT& area,const Dib* image) {
    if(!dc || area.right<1 || area.bottom<1)return false;
    if(!image)return PatBlt(dc,0,0,area.right,area.bottom,BLACKNESS)!=FALSE;
    auto fit=fitRect(image->width(),image->height(),area.right,area.bottom);
    if(fit.left)PatBlt(dc,0,0,fit.left,area.bottom,BLACKNESS);
    if(fit.top)PatBlt(dc,0,0,area.right,fit.top,BLACKNESS);
    if(fit.right<area.right)PatBlt(dc,fit.right,0,area.right-fit.right,area.bottom,BLACKNESS);
    if(fit.bottom<area.bottom)PatBlt(dc,0,fit.bottom,area.right,area.bottom-fit.bottom,BLACKNESS);
    SetStretchBltMode(dc,COLORONCOLOR);
    return StretchBlt(dc,fit.left,fit.top,fit.right-fit.left,fit.bottom-fit.top,
        image->dc(),0,0,image->width(),image->height(),SRCCOPY) && GdiFlush();
}
}

void Source::initialize(Options& options){
    if(!options.allowSoftware || !interactive())throw Error(E_ACCESSDENIED,"DuplicateOutput");
    ComPtr<IDXGIFactory1> factory;
    check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)),"Display enumeration");
    UINT index=0;
    for(UINT i=0;;++i){
        ComPtr<IDXGIAdapter1> adapter;
        const auto hr=factory->EnumAdapters1(i,&adapter);
        if(hr==DXGI_ERROR_NOT_FOUND)break;
        check(hr,"Display adapter");
        for(UINT j=0;;++j){
            ComPtr<IDXGIOutput> output;
            const auto status=adapter->EnumOutputs(j,&output);
            if(status==DXGI_ERROR_NOT_FOUND)break;
            check(status,"Display output");
            DXGI_OUTPUT_DESC desc{};
            check(output->GetDesc(&desc),"Display description");
            if(!desc.AttachedToDesktop || index++!=options.output)continue;
            desktop=desc.DesktopCoordinates;monitor_=desc.DeviceName;
            if(!matches(desktop,monitor_))throw Error(DXGI_ERROR_ACCESS_LOST,"DuplicateOutput");
            options=resolveOptions(options,desktop.right-desktop.left,desktop.bottom-desktop.top);
            current_=std::make_unique<Dib>(options.width,options.height);
            scratch_.resize(current_->nv12Bytes());last_.resize(scratch_.size());
            return;
        }
    }
    throw Error(DXGI_ERROR_ACCESS_LOST,"DuplicateOutput");
}

bool Source::acquire(bool drawCursor,bool force){
    if(!interactive() || !matches(desktop,monitor_))throw Error(E_ACCESSDENIED,"AcquireNextFrame");
    WindowDc screen(nullptr);
    const LONG width=desktop.right-desktop.left,height=desktop.bottom-desktop.top;
    const int w=current_->width(),h=current_->height();
    const HDC dest=current_->dc();
    if(!screen.dc || !SetStretchBltMode(dest,COLORONCOLOR) ||
       !StretchBlt(dest,0,0,w,h,screen.dc,desktop.left,desktop.top,width,height,SRCCOPY|CAPTUREBLT))
        throw Error(DXGI_ERROR_ACCESS_LOST,"AcquireNextFrame");
    CURSORINFO cursor{sizeof(CURSORINFO)};
    if(GetCursorInfo(&cursor) && (cursor.flags&CURSOR_SHOWING) && cursor.hCursor){
        if(previous_!=cursor.hCursor){previous_=cursor.hCursor;++cursorRevision;}
        ICONINFO icon{};
        if(drawCursor && PtInRect(&desktop,cursor.ptScreenPos) && GetIconInfo(cursor.hCursor,&icon)){
            const int x=cursor.ptScreenPos.x-desktop.left-static_cast<int>(icon.xHotspot);
            const int y=cursor.ptScreenPos.y-desktop.top-static_cast<int>(icon.yHotspot);
            DrawIconEx(dest,MulDiv(x,w,width),MulDiv(y,h,height),cursor.hCursor,
                MulDiv(GetSystemMetrics(SM_CXCURSOR),w,width),MulDiv(GetSystemMetrics(SM_CYCURSOR),h,height),0,nullptr,DI_NORMAL);
            if(icon.hbmColor)DeleteObject(icon.hbmColor);
            if(icon.hbmMask)DeleteObject(icon.hbmMask);
        }
    }
    if(!GdiFlush() || !interactive() || !matches(desktop,monitor_))
        throw Error(E_ACCESSDENIED,"AcquireNextFrame");
    if(!current_->toNV12(scratch_.data(),current_->nv12Bytes()))throw std::runtime_error("NV12 conversion");
    if(!force && valid_ && last_==scratch_)return false;
    valid_=true;last_.swap(scratch_);
    return true;
}

ComPtr<IMFSample> Source::sample(const Options& options,uint64_t index)const{
    if(!valid_ || !interactive() || !matches(desktop,monitor_))throw Error(E_ACCESSDENIED,"AcquireNextFrame");
    ComPtr<IMFMediaBuffer> data;
    DWORD size=static_cast<DWORD>(last_.size());
    check(MFCreateMemoryBuffer(size,&data),"NV12 allocation");
    BYTE* bits=nullptr;
    check(data->Lock(&bits,nullptr,nullptr),"NV12 lock");
    memcpy(bits,last_.data(),size);
    check(data->Unlock(),"NV12 unlock");
    check(data->SetCurrentLength(size),"NV12 length");
    ComPtr<IMFSample> result;
    check(MFCreateSample(&result),"NV12 sample");
    check(result->AddBuffer(data.Get()),"NV12 add");
    check(result->SetSampleTime(index*10000000LL/options.fps),"NV12 time");
    check(result->SetSampleDuration(10000000LL/options.fps),"NV12 duration");
    return result;
}

Display::~Display(){
    std::lock_guard lock(paintMutex);
    if(visible==this){visible=nullptr;target=nullptr;}
}
void Display::repaint(HWND window){
    PAINTSTRUCT ps{};
    const auto dc=BeginPaint(window,&ps);
    RECT area{};
    if(dc && GetClientRect(window,&area)){
        std::lock_guard lock(paintMutex);
        paint(dc,area,visible && target==window?visible->bitmap_.get():nullptr);
    }
    EndPaint(window,&ps);
}
bool Display::render(HWND window,IMFSample* sample,UINT width,UINT height,UINT w,UINT h,LONG stride){
    if(!width || !height || width>w || height>h || w>8192 || h>8192 || stride<static_cast<LONG>(w) ||
       stride>32768 || ((width|height|h)&1u))throw std::runtime_error("Invalid NV12 dimensions");
    ComPtr<IMFMediaBuffer> buffer;
    check(sample->ConvertToContiguousBuffer(&buffer),"NV12 output");
    packed_.resize(width*height*3/2);
    BYTE* data=nullptr;DWORD bytes=0;
    check(buffer->Lock(&data,nullptr,&bytes),"NV12 output lock");
    {
        struct Unlock{IMFMediaBuffer* p;~Unlock(){p->Unlock();}}unlock{buffer.Get()};
        if(bytes==w*h*3/2)stride=w;
        if(bytes<UINT(stride)*(h+height/2-1)+width)throw std::runtime_error("Truncated NV12");
        for(UINT y=0;y<height;++y)memcpy(packed_.data()+y*width,data+y*stride,width);
        for(UINT y=0;y<height/2;++y)memcpy(packed_.data()+(height+y)*width,data+(h+y)*stride,width);
    }
    RECT area{};
    if(!GetClientRect(window,&area) || area.right<1 || area.bottom<1)return false;
    WindowDc dc(window);
    std::lock_guard lock(paintMutex);
    if(!bitmap_ || bitmap_->width()!=width || bitmap_->height()!=height)bitmap_=std::make_unique<Dib>(width,height);
    if(!bitmap_->fromNV12(packed_.data(),static_cast<UINT>(packed_.size())))throw std::runtime_error("NV12 display");
    visible=this;target=window;
    return paint(dc.dc,area,bitmap_.get());
}
}

namespace nova::net {
HostMedia::HostMedia(Options requested,bool):options(requested){
    capture_.initialize(options);restart();
}
void HostMedia::restart(){
    encoder_.reset();encoder_=std::make_unique<Codec>();encoder_->encoder(graphics_,options,true);++restarts;
}
void HostMedia::finishProfiling(){}
std::optional<AccessUnit> HostMedia::next(std::atomic_bool& stop,bool force,bool refresh){
    cancellationPoint(stop);
    double late=0;
    if(!cadence_.begin(std::chrono::steady_clock::now(),std::chrono::nanoseconds(1000000000/options.fps),late))return {};
    ++captureAttempts;
    const bool sync=resync_.exchange(false);
    previousCapture_=microseconds();
    if(!capture_.acquire(!localCursor_,force||sync))return {};
    ++captured;
    return encodeCpu(stop,force||sync||refresh,false);
}
std::optional<AccessUnit> HostMedia::repeatLast(std::atomic_bool& stop){
    if(!capture_.ready() || resync_)return {};
    return encodeCpu(stop,true,true);
}
std::optional<AccessUnit> HostMedia::encodeCpu(std::atomic_bool& stop,bool force,bool replay){
    cancellationPoint(stop);
    if(force){++keyRequests;if(FAILED(encoder_->forceKeyframe()))restart();}
    auto sample=capture_.sample(options,submitted);
    encoder_->send(sample.Get(),stop);++submitted;
    const auto limit=microseconds()+3000000;
    ComPtr<IMFSample> compressed;
    while(!compressed){
        cancellationPoint(stop);
        bool input=false;
        compressed=encoder_->receive(&input);
        if(input)return {};
        if(!compressed){
            if(microseconds()>limit)throw std::runtime_error("Network encoder timeout");
            encoder_->waitForProgress();
        }
    }
    ComPtr<IMFMediaBuffer> buffer;
    check(compressed->ConvertToContiguousBuffer(&buffer),"H264 buffer");
    BYTE* bytesOut=nullptr;DWORD size=0;
    check(buffer->Lock(&bytesOut,nullptr,&size),"H264 lock");
    struct Unlock{IMFMediaBuffer* p;~Unlock(){p->Unlock();}}unlock{buffer.Get()};
    auto frame=annex_.normalize(std::span<const BYTE>(bytesOut,size),true);
    if(force && !frame.idr)throw std::runtime_error("IDR recovery rejected");
    frame.timestamp=static_cast<uint32_t>(static_cast<uint64_t>(microseconds())*90/1000);
    frame.capturedUs=previousCapture_;frame.recoveryReplay=replay;
    ++encoded;bytes+=frame.bytes.size();keyframes+=frame.idr;recoveryReplays+=replay;
    return frame;
}
ViewerMedia::ViewerMedia(HWND window,const Options& options):window_(window),options_(options){
    if(!options.allowSoftware)throw std::runtime_error("CPU decode permission required");
    options_.softwareDecoder=true;initializeDecoder();
}
}
