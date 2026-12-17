#include "capture.h"
namespace nova {
void Capture::initialize(UINT globalOutput) {
    release(); duplication_.Reset();
    cursor_={}; cursorRevision=0; pointerPosition={}; pointerShape={}; cursorHotspot={};
    ComPtr<IDXGIFactory1> factory; check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)), "Capture factory");
    UINT current = 0;
    for (UINT a=0;;++a) {
        ComPtr<IDXGIAdapter1> adapter;
        HRESULT hr = factory->EnumAdapters1(a,&adapter); if (hr == DXGI_ERROR_NOT_FOUND) break; check(hr,"Capture adapters");
        for (UINT o=0;;++o) {
            ComPtr<IDXGIOutput> output;
            hr=adapter->EnumOutputs(o,&output); if(hr==DXGI_ERROR_NOT_FOUND) break; check(hr,"Capture outputs");
            DXGI_OUTPUT_DESC od{}; check(output->GetDesc(&od),"Capture output description");
            if(!od.AttachedToDesktop) continue;
            if(current++ != globalOutput) continue;
            ComPtr<IDXGIOutput1> output1; check(output.As(&output1),"IDXGIOutput1");
            check(output1->DuplicateOutput(graphics_.device.Get(),&duplication_),"DuplicateOutput");
            DXGI_OUTDUPL_DESC d{}; duplication_->GetDesc(&d);
            rotation=d.Rotation;
            desktop=od.DesktopCoordinates;
            width=static_cast<UINT>(od.DesktopCoordinates.right-od.DesktopCoordinates.left);
            height=static_cast<UINT>(od.DesktopCoordinates.bottom-od.DesktopCoordinates.top);
            std::cout << "capture=" << width << 'x' << height << " output=" << utf8(od.DeviceName) << " rotation=" << rotation << '\n';
            return;
        }
    }
    throw std::runtime_error("Capture output disappeared");
}
std::optional<ComPtr<ID3D11Texture2D>> Capture::acquire(FrameTiming& t,UINT timeoutMs) {
    release(); DXGI_OUTDUPL_FRAME_INFO info{}; ComPtr<IDXGIResource> resource;
    const int64_t start=ticks();
    HRESULT hr=duplication_->AcquireNextFrame(timeoutMs,&info,&resource);
    t.acquired=ticks(); t.acquireMs=ms(t.acquired-start);
    if(hr==DXGI_ERROR_WAIT_TIMEOUT) return std::nullopt;
    check(hr,"AcquireNextFrame"); held_=true;
    t.desktop=info.LastPresentTime.QuadPart;
    t.coalesced=info.AccumulatedFrames?info.AccumulatedFrames-1:0;
    if (info.LastMouseUpdateTime.QuadPart) pointerPosition=info.PointerPosition;
    if (info.PointerShapeBufferSize) {
        if(info.PointerShapeBufferSize>32*1024*1024) throw std::runtime_error("Oversized pointer metadata");
        pointer_.resize(info.PointerShapeBufferSize); UINT required=0;
        check(duplication_->GetFramePointerShape(static_cast<UINT>(pointer_.size()),pointer_.data(),&required,&pointerShape),"GetFramePointerShape");
        if(required>pointer_.size()) throw std::runtime_error("Pointer metadata grew during acquisition");
        // A single malformed shape must not end the session: keep the previous
        // cursor image (the viewer has the matching local shape) and log it.
        try {
            auto decoded=decodeCursor(pointerShape,std::span<const BYTE>(pointer_.data(),required));
            cursor_=std::move(decoded);
            cursorHotspot=pointerShape.HotSpot;
            ++cursorRevision;
        } catch(const std::exception&) {
            std::cout<<"CURSOR_SHAPE_REJECTED reason=invalid_dxgi_shape type="<<pointerShape.Type
                <<" size="<<pointerShape.Width<<'x'<<pointerShape.Height<<'\n';
        }
    }
    if(info.TotalMetadataBufferSize) {
        metadata_.resize(info.TotalMetadataBufferSize); UINT bytes=0;
        check(duplication_->GetFrameMoveRects(static_cast<UINT>(metadata_.size()),reinterpret_cast<DXGI_OUTDUPL_MOVE_RECT*>(metadata_.data()),&bytes),"GetFrameMoveRects");
        t.moved=bytes/sizeof(DXGI_OUTDUPL_MOVE_RECT);
        t.moveRects.clear();
        if(bytes) {
            const auto* moves=reinterpret_cast<const DXGI_OUTDUPL_MOVE_RECT*>(metadata_.data());
            t.moveRects.assign(moves,moves+std::min<size_t>(bytes/sizeof(DXGI_OUTDUPL_MOVE_RECT),64));
        }
        check(duplication_->GetFrameDirtyRects(static_cast<UINT>(metadata_.size()),reinterpret_cast<RECT*>(metadata_.data()),&bytes),"GetFrameDirtyRects");
        t.dirty=bytes/sizeof(RECT);
        t.dirtyRects.clear();
        if(bytes) {
            const auto* rects=reinterpret_cast<const RECT*>(metadata_.data());
            t.dirtyRects.assign(rects,rects+std::min<size_t>(bytes/sizeof(RECT),64));
        }
    }
    // A cursor-only event still needs a new composed image. Timestamp it as a pointer event, not a desktop refresh.
    t.pointerOnly=info.LastPresentTime.QuadPart==0;
    if(t.pointerOnly) t.desktop=info.LastMouseUpdateTime.QuadPart;
    if(!t.desktop) { release(); return std::nullopt; }
    ComPtr<ID3D11Texture2D> tex; check(resource.As(&tex),"Captured D3D texture"); return tex;
}
void Capture::release() noexcept { if(held_) { duplication_->ReleaseFrame(); held_=false; } }
}
