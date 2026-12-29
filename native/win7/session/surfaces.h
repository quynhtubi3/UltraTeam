#pragma once
#include "../dib.h"
namespace nova::win7 {
inline UINT systemDpi(){
    HDC dc=CreateCompatibleDC(nullptr);
    if(!dc)return 0;
    const auto dpi=GetDeviceCaps(dc,LOGPIXELSX);DeleteDC(dc);
    return dpi;
}
class Source {
    std::unique_ptr<Dib> current_;
    std::wstring monitor_;
    std::vector<BYTE> last_;
    std::vector<BYTE> scratch_;
    HCURSOR previous_=nullptr;
    bool valid_=false;
public:
    RECT desktop{};
    uint64_t cursorRevision=0;
    void initialize(Options& options);
    bool acquire(bool drawCursor,bool force);
    bool ready()const{return valid_;}
    ComPtr<IMFSample> sample(const Options& options,uint64_t index)const;
};
class Display {
    std::unique_ptr<Dib> bitmap_;
    std::vector<BYTE> packed_;
public:
    ~Display();
    static void repaint(HWND window);
    bool render(HWND window,IMFSample* sample,UINT width,UINT height,UINT w,UINT h,LONG stride);
};
}
