#pragma once
// Cursor-shape synchronization for the negotiated local-cursor session mode.
// In that mode the host stops compositing its cursor into the video stream and
// the viewer draws the pointer itself, so the viewer must receive the real host
// shape (I-beam, hand, resize, custom application cursors) instead of always
// showing the system arrow.
#include <windows.h>
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>
namespace nova::net {
inline constexpr size_t CursorMaxDimension=256;
inline constexpr size_t CursorWireHeader=12;
// SCTP messages have a 256 KiB default ceiling and the wire header adds 12 bytes.
// Real Windows cursors stay far below this (128x128 at the largest DPI), so a
// larger shape means a malformed source and is refused instead of retried.
inline constexpr size_t CursorWireLimit=200000;
inline constexpr size_t CursorCacheLimit=64;
struct RemoteCursorFrame {
    bool visible=false;
    uint16_t width=0,height=0;
    int16_t hotspotX=0,hotspotY=0;
    uint64_t hash=0;
    std::vector<uint8_t> pixels; // Windows cursor BGRA (preserve premultiplied alpha)
};
inline uint64_t cursorHash(const uint8_t* data,size_t size){
    uint64_t value=1469598103934665603ull;
    for(size_t i=0;i<size;++i){value^=data[i];value*=1099511628211ull;}
    return value;
}
// The hotspot is part of the identity: two shapes with identical pixels but
// different anchor points must not share a cached icon or suppress an update.
inline uint64_t cursorFrameHash(uint64_t pixels,int16_t hotspotX,int16_t hotspotY){
    uint64_t value=pixels;
    value^=static_cast<uint16_t>(hotspotX);value*=1099511628211ull;
    value^=static_cast<uint16_t>(hotspotY);value*=1099511628211ull;
    return value;
}
inline uint64_t cursorFrameHash(const RemoteCursorFrame& frame){
    uint64_t value=cursorFrameHash(cursorHash(frame.pixels.data(),frame.pixels.size()),frame.hotspotX,frame.hotspotY);
    value^=frame.width;value*=1099511628211ull;
    value^=frame.height;value*=1099511628211ull;
    return value;
}
// Throttled diagnostics: at most five lines per second, with a suppressed count
// so a continuously animated pointer cannot flood the session log.
inline void cursorLog(const char* event,const std::string& detail){
    static std::mutex logMutex;
    static std::chrono::steady_clock::time_point window{};
    static int suppressed=0;
    std::lock_guard lock(logMutex);
    const auto now=std::chrono::steady_clock::now();
    if(window.time_since_epoch().count() && now-window<std::chrono::milliseconds(200)){
        if(suppressed<1000000000)++suppressed;
        return;
    }
    if(suppressed)std::cout<<"CURSOR_LOG_SUPPRESSED count="<<suppressed<<'\n';
    suppressed=0;window=now;
    std::cout<<"CURSOR_"<<event<<' '<<detail<<'\n';
}
// Wire: 0xC5, version 1, type (0 hidden / 1 shape), reserved.
// Shape adds uint16 width, height, int16 hotspotX, hotspotY, then BGRA pixels.
inline std::vector<uint8_t> encodeCursorFrame(const RemoteCursorFrame& frame){
    if(!frame.visible)return {0xC5,1,0,0};
    std::vector<uint8_t> wire;
    wire.reserve(CursorWireHeader+frame.pixels.size());
    wire.push_back(0xC5);wire.push_back(1);wire.push_back(1);wire.push_back(0);
    auto put16=[&wire](uint16_t value){wire.push_back(static_cast<uint8_t>(value&0xFF));wire.push_back(static_cast<uint8_t>(value>>8));};
    put16(frame.width);put16(frame.height);put16(static_cast<uint16_t>(frame.hotspotX));put16(static_cast<uint16_t>(frame.hotspotY));
    wire.insert(wire.end(),frame.pixels.begin(),frame.pixels.end());
    return wire;
}
inline bool decodeCursorFrame(const uint8_t* data,size_t size,RemoteCursorFrame& frame){
    if(size<4 || size>CursorWireLimit || data[0]!=0xC5 || data[1]!=1 || data[3]!=0)return false;
    if(data[2]==0){if(size!=4)return false;frame=RemoteCursorFrame{};return true;}
    if(data[2]!=1 || size<CursorWireHeader)return false;
    auto get16=[&data](size_t at){return static_cast<uint16_t>(data[at]|(static_cast<uint16_t>(data[at+1])<<8));};
    const uint16_t width=get16(4),height=get16(6);
    if(!width || !height || width>CursorMaxDimension || height>CursorMaxDimension)return false;
    if(size!=CursorWireHeader+static_cast<size_t>(width)*height*4)return false;
    frame.visible=true;frame.width=width;frame.height=height;
    frame.hotspotX=static_cast<int16_t>(get16(8));frame.hotspotY=static_cast<int16_t>(get16(10));
    frame.pixels.assign(data+CursorWireHeader,data+size);
    frame.hash=cursorFrameHash(frame);
    return true;
}
namespace cursor_detail {
inline bool dibBits(HBITMAP bitmap,BITMAP& info,std::vector<uint8_t>& out){
    if(!bitmap || !GetObjectW(bitmap,sizeof(info),&info) || info.bmWidth<=0 || info.bmHeight<=0)return false;
    if(info.bmWidth>static_cast<int>(CursorMaxDimension) || info.bmHeight>static_cast<int>(CursorMaxDimension)*2)return false;
    BITMAPINFO header{};header.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);header.bmiHeader.biWidth=info.bmWidth;
    header.bmiHeader.biHeight=-info.bmHeight;header.bmiHeader.biPlanes=1;header.bmiHeader.biBitCount=32;header.bmiHeader.biCompression=BI_RGB;
    out.assign(static_cast<size_t>(info.bmWidth)*info.bmHeight*4,0);
    HDC dc=CreateCompatibleDC(nullptr);if(!dc)return false;
    // GetDIBits requires the bitmap NOT to be selected into a DC.
    const int rows=GetDIBits(dc,bitmap,0,static_cast<UINT>(info.bmHeight),out.data(),&header,DIB_RGB_COLORS);
    DeleteDC(dc);
    return rows==info.bmHeight;
}
inline bool maskBit(const std::vector<uint8_t>& mask,int width,int row,int column){
    const size_t offset=(static_cast<size_t>(row)*width+column)*4;
    return offset+2<mask.size() && mask[offset]!=0; // converted DIB: white means the bit is set
}
}
// Reads the actual desktop cursor. Returns false when Windows will not provide
// the shape (protected cursors); the caller then keeps the previous one.
inline bool captureCursorFromHandle(HCURSOR cursor,RemoteCursorFrame& frame){
    if(!cursor)return false;
    ICONINFO info{};
    if(!GetIconInfo(cursor,&info))return false;
    BITMAP colorInfo{},maskInfo{};std::vector<uint8_t> colorBits,maskBits;
    const bool haveColor=info.hbmColor && cursor_detail::dibBits(info.hbmColor,colorInfo,colorBits);
    const bool haveMask=info.hbmMask && cursor_detail::dibBits(info.hbmMask,maskInfo,maskBits);
    if(info.hbmMask)DeleteObject(info.hbmMask);
    if(info.hbmColor)DeleteObject(info.hbmColor);
    if(!haveColor && !haveMask)return false;
    const bool mono=!haveColor;
    const int width=haveColor?colorInfo.bmWidth:maskInfo.bmWidth;
    const int height=mono?maskInfo.bmHeight/2:colorInfo.bmHeight;
    if(width<=0 || height<=0 || width>static_cast<int>(CursorMaxDimension) || height>static_cast<int>(CursorMaxDimension))return false;
    if(mono && maskInfo.bmHeight!=height*2)return false;
    RemoteCursorFrame built;
    built.visible=true;built.width=static_cast<uint16_t>(width);built.height=static_cast<uint16_t>(height);
    built.pixels.assign(static_cast<size_t>(width)*height*4,0);
    bool hasAlpha=false,allOpaque=true;
    const bool validMask=haveMask && maskInfo.bmWidth==width && maskInfo.bmHeight==height;
    bool maskBackground=false,maskInk=false;
    if(haveColor){
        for(size_t i=3;i<colorBits.size();i+=4){
            hasAlpha|=colorBits[i]!=0;
            allOpaque&=colorBits[i]==255;
            if(validMask){
                if(maskBits[i-3])maskBackground=true;
                else maskInk=true;
            }
        }
    }
    // RDP can return a legacy color pointer with every reserved byte set
    // to FF. Only honor its AND plane if it distinguishes foreground from
    // background. Never discard genuine variable alpha or antialiasing.
    const bool useMask=validMask && (!hasAlpha || (allOpaque && maskBackground && maskInk));
    for(int y=0;y<height;++y)for(int x=0;x<width;++x){
        const size_t out=(static_cast<size_t>(y)*width+x)*4;
        uint8_t red=0,green=0,blue=0,alpha=0;
        if(mono){
            // Monochrome cursors combine two planes: result = (desktop & AND) ^ XOR.
            // AND set means the desktop shows through, so those pixels are
            // transparent; AND clear paints black (XOR 0) or white (XOR 1).
            const bool andBit=cursor_detail::maskBit(maskBits,width,y,x);
            const bool xorBit=cursor_detail::maskBit(maskBits,width,y+height,x);
            if(andBit){
                // The alpha wire cannot represent desktop-dependent XOR. Use a
                // black core, outlined below, so I-beams work on light AND dark.
                alpha=xorBit?255:0;red=green=blue=0;
            }else{
                alpha=255;red=green=blue=xorBit?255:0;
            }
        }else{
            red=colorBits[out+2];green=colorBits[out+1];blue=colorBits[out]; // DIB is BGRA in memory
            if(useMask && cursor_detail::maskBit(maskBits,width,y,x)){
                alpha=0;
                red=green=blue=0;
            }else alpha=hasAlpha?colorBits[out+3]:255;
        }
        built.pixels[out]=blue;built.pixels[out+1]=green;built.pixels[out+2]=red;built.pixels[out+3]=alpha;
    }
    if(mono){
        // One-pixel white halo only around inverse-video pixels. Keep dimensions
        // and hotspot unchanged; never filter/rescale the actual cursor bitmap.
        auto original=built.pixels;
        for(int y=0;y<height;++y)for(int x=0;x<width;++x){
            const size_t out=(static_cast<size_t>(y)*width+x)*4;
            if(original[out+3])continue;
            bool inverseNeighbour=false;
            for(int dy=-1;dy<=1;++dy)for(int dx=-1;dx<=1;++dx){
                int nx=x+dx,ny=y+dy;
                if(nx>=0&&nx<width&&ny>=0&&ny<height && cursor_detail::maskBit(maskBits,width,ny,nx)
                    && cursor_detail::maskBit(maskBits,width,ny+height,nx))inverseNeighbour=true;
            }
            if(inverseNeighbour)built.pixels[out]=built.pixels[out+1]=built.pixels[out+2]=built.pixels[out+3]=255;
        }
    }
    built.hotspotX=static_cast<int16_t>(std::clamp<int>(info.xHotspot,0,width-1));
    built.hotspotY=static_cast<int16_t>(std::clamp<int>(info.yHotspot,0,height-1));
    built.hash=cursorFrameHash(built);
    frame=std::move(built);
    return true;
}
inline HCURSOR createCursorFromFrame(const RemoteCursorFrame& frame){
    if(!frame.visible || !frame.width || !frame.height || frame.width>CursorMaxDimension || frame.height>CursorMaxDimension)return nullptr;
    if(frame.pixels.size()!=static_cast<size_t>(frame.width)*frame.height*4)return nullptr;
    BITMAPINFO header{};header.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);header.bmiHeader.biWidth=frame.width;
    header.bmiHeader.biHeight=-static_cast<int>(frame.height);header.bmiHeader.biPlanes=1;header.bmiHeader.biBitCount=32;header.bmiHeader.biCompression=BI_RGB;
    void* bits=nullptr;
    HBITMAP color=CreateDIBSection(nullptr,&header,DIB_RGB_COLORS,&bits,nullptr,0);
    if(!color)return nullptr;
    std::memcpy(bits,frame.pixels.data(),frame.pixels.size());
    const size_t maskStride=((static_cast<size_t>(frame.width)+15)/16)*2;
    // Legacy and nested remote desktop paths can ignore alpha. Give them
    // the same transparent pixels as the BGRA cursor (MSB first, WORD rows).
    std::vector<uint8_t> maskBits(maskStride*frame.height,0);
    auto* bgra=static_cast<uint8_t*>(bits);
    for(size_t y=0;y<frame.height;++y)for(size_t x=0;x<frame.width;++x){
        auto* pixel=bgra+(y*frame.width+x)*4;
        if(pixel[3])continue;
        maskBits[y*maskStride+x/8]|=static_cast<uint8_t>(0x80u>>(x%8));
        pixel[0]=pixel[1]=pixel[2]=0;
    }
    HBITMAP mask=CreateBitmap(frame.width,frame.height,1,1,maskBits.data());
    HCURSOR icon=nullptr;
    if(mask){
        // fIcon=FALSE makes this a cursor; icons ignore the hotspot.
        ICONINFO info{};info.fIcon=FALSE;
        info.xHotspot=std::clamp<int>(frame.hotspotX,0,frame.width-1);
        info.yHotspot=std::clamp<int>(frame.hotspotY,0,frame.height-1);
        info.hbmMask=mask;info.hbmColor=color;
        icon=reinterpret_cast<HCURSOR>(CreateIconIndirect(&info));
        DeleteObject(mask);
    }
    DeleteObject(color);
    return icon;
}
// Viewer-side state. The UI thread only calls SetCursor; icons are created on
// the transport thread. Icons live for the process lifetime on purpose: the
// window may still reference the previous handle when a new one arrives, and
// DestroyIcon on an in-use cursor is not safe. The cache is bounded.
inline std::atomic<int> viewerCursorMode{0}; // 0 none/arrow, 1 shape, 2 hidden
inline std::atomic<HCURSOR> viewerCursorIcon{nullptr};
inline std::mutex viewerCursorMutex;
inline std::unordered_map<uint64_t,HCURSOR> viewerCursorCache;
inline void applyViewerCursorFrame(const RemoteCursorFrame& frame){
    if(!frame.visible){
        const bool changed=viewerCursorMode.exchange(2)!=2;
        viewerCursorIcon=nullptr;
        if(changed)cursorLog("VIEWER_HIDDEN","mode=hidden");
        return;
    }
    HCURSOR icon=nullptr;
    {
        std::lock_guard lock(viewerCursorMutex);
        const auto found=viewerCursorCache.find(frame.hash);
        if(found!=viewerCursorCache.end())icon=found->second;
        else {
            // Do not destroy a cursor still referenced by the UI thread, or
            // allocate uncached handles forever for animated/custom cursors.
            if(viewerCursorCache.size()<CursorCacheLimit){
                icon=createCursorFromFrame(frame);
                if(icon)viewerCursorCache.emplace(frame.hash,icon);
            }else icon=LoadCursorW(nullptr,IDC_ARROW); // shared OS fallback, no allocation
        }
    }
    if(!icon){cursorLog("VIEWER_ICON_FAILED","size="+std::to_string(frame.width)+'x'+std::to_string(frame.height));return;}
    viewerCursorIcon=icon;viewerCursorMode=1;
    cursorLog("VIEWER_SHAPE","size="+std::to_string(frame.width)+'x'+std::to_string(frame.height)
        +" hotspot="+std::to_string(frame.hotspotX)+','+std::to_string(frame.hotspotY)
        +" hash="+std::to_string(frame.hash));
}
inline void resetViewerCursor(){viewerCursorIcon=nullptr;viewerCursorMode=0;}
// Host sampling for the local-cursor mode.
//
// GetCursorInfo is a cheap syscall and runs at 50 Hz so a shape change reaches
// the viewer within 20 ms. The bitmap is only copied when the shape actually
// changed: a different HCURSOR, a DXGI pointer-shape revision, or an explicit
// invalidate (session negotiation). Shapes are prepared as a pending message
// and only committed by confirm() after the channel accepted them, so a failed
// or congested send is retried instead of silently losing the shape until the
// next change. Windows refusing a shape (protected cursors) is retried at a
// lower rate rather than pinning the previous one forever.
inline bool cursorHasInk(const RemoteCursorFrame& frame){
    for(size_t i=3;i<frame.pixels.size();i+=4)if(frame.pixels[i])return true;
    return false;
}
inline bool nestedRdpAt(POINT point){
    HWND hit=WindowFromPoint(point);
    if(!hit)return false;
    auto root=GetAncestor(hit,GA_ROOT);
    wchar_t name[96]{};
    return root && GetClassNameW(root,name,96) &&
        (wcscmp(name,L"TscShellContainerClass")==0 || wcscmp(name,L"TscShellAxHostClass")==0);
}
inline bool useRdpArrow(bool showing,bool hasInk,bool nested){
    return nested && (!showing || !hasInk);
}
struct CursorSampler {
    HCURSOR transparentHandle=nullptr;
    uint64_t transparentRevision=0;
    HCURSOR handle=nullptr;
    uint64_t hash=0;
    bool visible=false,sent=false,dirty=true,forceResend=false;
    int64_t nextProbe=0;
    uint64_t lastRevision=0;
    std::vector<uint8_t> pending;
    bool havePending=false;
    HCURSOR pendingHandle=nullptr;
    uint64_t pendingHash=0;
    bool pendingVisible=false;
    uint64_t pendingRevision=0;
    int64_t retryAt=0;
    uint64_t sentShapes=0,sentHidden=0,tooLarge=0,captureFailures=0;
    void invalidate(){dirty=true;forceResend=true;nextProbe=0;}
    void retry(int64_t now){retryAt=now+20000;}
    void confirm(){
        if(!havePending)return;
        havePending=false;
        handle=pendingHandle;hash=pendingHash;visible=pendingVisible;sent=true;
        if(pendingRevision>lastRevision)lastRevision=pendingRevision;
        forceResend=false;
        const std::string detail=pendingVisible
            ?"size="+std::to_string(pendingWidth)+'x'+std::to_string(pendingHeight)
                +" hotspot="+std::to_string(pendingHotspotX)+','+std::to_string(pendingHotspotY)
                +" hash="+std::to_string(pendingHash)+" bytes="+std::to_string(pending.size())
            :std::string("mode=hidden");
        pending.clear();
        if(pendingVisible){++sentShapes;cursorLog("SHAPE_SENT",detail);}
        else{++sentHidden;cursorLog("HIDDEN_SENT",detail);}
    }
    bool sample(int64_t now,std::vector<uint8_t>& wire,uint64_t revision=0){
        if(havePending){if(now<retryAt)return false;wire=pending;return true;}
        // Dirty state must not bypass the backoff after a failed bitmap read.
        if(now<nextProbe)return false;
        if(revision!=lastRevision)dirty=true; // DXGI reported a new pointer shape
        nextProbe=now+20000;
        dirty=false;
        CURSORINFO info{};info.cbSize=sizeof(info);
        if(!GetCursorInfo(&info)){dirty=true;return false;}
        const bool showing=(info.flags&CURSOR_SHOWING)!=0;
        const bool blank=showing && info.hCursor && info.hCursor==transparentHandle && revision==transparentRevision;
        if((!showing || blank) && useRdpArrow(showing,!blank,nestedRdpAt(info.ptScreenPos))){
            info.hCursor=LoadCursorW(nullptr,IDC_ARROW);
        }else if(!showing){
            if(sent && !visible && !forceResend)return false;
            return begin(RemoteCursorFrame{},nullptr,0,revision,wire);
        }
        const bool sameHandle=sent && visible && info.hCursor==handle;
        if(sameHandle && !forceResend && revision==lastRevision)return false;
        RemoteCursorFrame frame;
        if(!captureCursorFromHandle(info.hCursor,frame)){
            // Protected or transiently unavailable shape. Retry, but not at the
            // full polling rate: the bitmap copy is the expensive part.
            ++captureFailures;dirty=true;nextProbe=now+180000;
            cursorLog("CAPTURE_RETRY","failures="+std::to_string(captureFailures));
            return false;
        }
        if(showing && !blank){
            transparentHandle=nullptr;
            if(!cursorHasInk(frame)){
                transparentHandle=info.hCursor;
                transparentRevision=revision;
                if(nestedRdpAt(info.ptScreenPos)){
                    info.hCursor=LoadCursorW(nullptr,IDC_ARROW);
                    if(!captureCursorFromHandle(info.hCursor,frame))return false;
                }
            }
        }
        if(sameHandle && !forceResend && frame.hash==hash){lastRevision=revision;return false;}
        return begin(std::move(frame),info.hCursor,frame.hash,revision,wire);
    }
private:
    uint16_t pendingWidth=0,pendingHeight=0;int16_t pendingHotspotX=0,pendingHotspotY=0;
    bool begin(RemoteCursorFrame frame,HCURSOR cursor,uint64_t value,uint64_t revision,std::vector<uint8_t>& wire){
        auto encoded=encodeCursorFrame(frame);
        if(encoded.size()>CursorWireLimit){
            // Commit the state anyway: re-capturing a shape that cannot be sent
            // would burn CPU for the rest of the session.
            handle=cursor;hash=value;visible=frame.visible;sent=true;lastRevision=revision;forceResend=false;
            ++tooLarge;
            cursorLog("SHAPE_TOO_LARGE","size="+std::to_string(frame.width)+'x'+std::to_string(frame.height)
                +" bytes="+std::to_string(encoded.size()));
            return false;
        }
        pending=std::move(encoded);
        pendingHandle=cursor;pendingHash=value;pendingVisible=frame.visible;pendingRevision=revision;
        pendingWidth=frame.width;pendingHeight=frame.height;
        pendingHotspotX=frame.hotspotX;pendingHotspotY=frame.hotspotY;
        havePending=true;retryAt=0;
        wire=pending;
        return true;
    }
};
}
