#include "capture.h"
#include "compositor.h"

namespace {
struct MapRead {
    ID3D11DeviceContext* context; ID3D11Texture2D* texture; D3D11_MAPPED_SUBRESOURCE data{};
    MapRead(ID3D11DeviceContext* c,ID3D11Texture2D* t):context(c),texture(t) {
        nova::check(context->Map(texture,0,D3D11_MAP_READ,0,&data),"readback bench Map");
    }
    ~MapRead(){ context->Unmap(texture,0); }
    MapRead(const MapRead&)=delete;
};
void benchLine(const char* label,const std::vector<double>& cost,size_t bytes) {
    std::cout<<std::fixed<<std::setprecision(3)<<label
        <<" p50_ms="<<nova::percentile(cost,.50)<<" p95_ms="<<nova::percentile(cost,.95)
        <<" p99_ms="<<nova::percentile(cost,.99)
        <<" effective_MBps="<<(static_cast<double>(bytes)/1e6)/(nova::percentile(cost,.50)/1000.0)<<'\n';
}
// Opt-in driver measurement: how expensive is each software-encoder input preparation
// path on this adapter? Correctness of partial NV12 copies is verified against a full
// readback rather than assumed; the result decides whether a dirty-region readback is
// safe to ship on this driver family.
int readbackBenchmark() {
    nova::ComRuntime runtime;
    nova::Graphics g; g.initialize(0);
    nova::Capture capture(g); capture.initialize(0);
    nova::DesktopCompositor compositor(g);
    nova::ComPtr<ID3D11Texture2D> frame; nova::FrameTiming timing;
    const auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(5);
    while(std::chrono::steady_clock::now()<deadline) { auto candidate=capture.acquire(timing); if(candidate) { frame=*candidate; break; } }
    if(!frame) throw std::runtime_error("No desktop frame for readback benchmark");
    D3D11_TEXTURE2D_DESC raw{}; frame->GetDesc(&raw);
    const UINT w=raw.Width,h=raw.Height;
    auto desktop=g.texture(w,h,DXGI_FORMAT_B8G8R8A8_UNORM);
    g.context->CopyResource(desktop.Get(),frame.Get());
    const auto rotation=capture.rotation;
    capture.release();
    // Compose from the stable desktop copy: with identity rotation and no cursor the
    // compositor returns its source, which must outlive the released duplication frame.
    auto composed=compositor.process(desktop.Get(),rotation,capture.pointerPosition,capture.cursor(),capture.cursorRevision,false);
    auto nv12=g.texture(w,h,DXGI_FORMAT_NV12);
    auto nv12Staging=g.texture(w,h,DXGI_FORMAT_NV12,true);
    auto nv12Partial=g.texture(w,h,DXGI_FORMAT_NV12,true);
    auto bgraStaging=g.texture(w,h,DXGI_FORMAT_B8G8R8A8_UNORM,true);
    g.blit(composed.Get(),0,nv12.Get(),w,h);
    const size_t nv12Bytes=static_cast<size_t>(w)*h*3/2,bgraBytes=static_cast<size_t>(w)*h*4;
    std::vector<double> prepareNv12,prepareBgra,partialFull,partialQuarter,partialSmall,noCopy;
    const RECT full{0,0,static_cast<LONG>(w),static_cast<LONG>(h)};
    const RECT quarter{0,0,static_cast<LONG>(w/2&~1u),static_cast<LONG>(h/2&~1u)};
    const RECT tiny{static_cast<LONG>(w/2&~1u),static_cast<LONG>(h/2&~1u),static_cast<LONG>((w/2&~1u)+320),static_cast<LONG>((h/2&~1u)+180)};
    for(int i=0;i<60;++i) {
        g.context->CopyResource(bgraStaging.Get(),desktop.Get());
        { MapRead m(g.context.Get(),bgraStaging.Get()); }
        auto t=nova::ticks();
        g.blit(composed.Get(),0,nv12.Get(),w,h);
        g.context->CopyResource(nv12Staging.Get(),nv12.Get());
        { MapRead m(g.context.Get(),nv12Staging.Get()); } prepareNv12.push_back(nova::ms(nova::ticks()-t));
        t=nova::ticks(); { MapRead m(g.context.Get(),bgraStaging.Get()); } prepareBgra.push_back(nova::ms(nova::ticks()-t));
        t=nova::ticks(); { MapRead m(g.context.Get(),nv12Staging.Get()); } noCopy.push_back(nova::ms(nova::ticks()-t));
        for(const auto& rect : {std::pair{&partialFull,full},std::pair{&partialQuarter,quarter},std::pair{&partialSmall,tiny}}) {
            t=nova::ticks();
            D3D11_BOX box{static_cast<UINT>(rect.second.left),static_cast<UINT>(rect.second.top),0,
                static_cast<UINT>(rect.second.right),static_cast<UINT>(rect.second.bottom),1};
            g.context->CopySubresourceRegion(nv12Partial.Get(),0,rect.second.left,rect.second.top,0,nv12.Get(),0,&box);
            { MapRead m(g.context.Get(),nv12Partial.Get()); } rect.first->push_back(nova::ms(nova::ticks()-t));
        }
    }
    auto validate=[&](const RECT& r,const char* label) {
        std::vector<BYTE> expected,actual; UINT expectedPitch=0,actualPitch=0;
        auto snapshot=[&](ID3D11Texture2D* staging,std::vector<BYTE>& out,UINT& pitch) {
            MapRead m(g.context.Get(),staging); pitch=m.data.RowPitch;
            out.assign(static_cast<size_t>(pitch)*h*3/2,0); memcpy(out.data(),m.data.pData,out.size());
        };
        g.context->CopyResource(nv12Staging.Get(),nv12.Get()); snapshot(nv12Staging.Get(),expected,expectedPitch);
        D3D11_BOX box{static_cast<UINT>(r.left),static_cast<UINT>(r.top),0,static_cast<UINT>(r.right),static_cast<UINT>(r.bottom),1};
        g.context->CopySubresourceRegion(nv12Partial.Get(),0,r.left,r.top,0,nv12.Get(),0,&box);
        snapshot(nv12Partial.Get(),actual,actualPitch);
        const size_t width=static_cast<size_t>(r.right-r.left),chromaOffset=static_cast<size_t>(expectedPitch)*h;
        bool same=true;
        for(LONG y=r.top;y<r.bottom && same;++y)
            same=!memcmp(expected.data()+static_cast<size_t>(y)*expectedPitch+r.left,actual.data()+static_cast<size_t>(y)*actualPitch+r.left,width);
        for(LONG y=r.top/2;y<r.bottom/2 && same;++y)
            same=!memcmp(expected.data()+chromaOffset+static_cast<size_t>(y)*expectedPitch+r.left,actual.data()+chromaOffset+static_cast<size_t>(y)*actualPitch+r.left,width);
        std::cout<<"partial_nv12_validation rect="<<r.left<<','<<r.top<<' '<<r.right<<','<<r.bottom<<(same?" PASSED":" FAILED")<<'\n';
        if(!same) throw std::runtime_error(std::string("Partial NV12 copy mismatched the full readback: ")+label);
    };
    validate(quarter,"quarter"); validate(tiny,"tiny");
    benchLine("prepare_nv12_blit_copy_map",prepareNv12,nv12Bytes);
    benchLine("readback_nv12_full",partialFull,nv12Bytes);
    benchLine("readback_nv12_quarter_area",partialQuarter,static_cast<size_t>(quarter.right-quarter.left)*(quarter.bottom-quarter.top)*3/2);
    benchLine("readback_nv12_320x180",partialSmall,320u*180u*3/2);
    benchLine("readback_bgra_full",prepareBgra,bgraBytes);
    benchLine("readback_nv12_no_new_copy",noCopy,0);
    return 0;
}
// Desktop Duplication returns an unrotated surface while the pointer position and
// the dirty/move metadata are in rotated display space (the same split WebRTC
// documents in its DXGI duplicator). The host pointer is therefore drawn upright
// at the pointer position for every rotation, over a reversely rotated desktop.
// This check pins that contract with a synthetic shape so a rotation regression
// cannot silently move or rotate the cursor.
int compositorCursorPlacement() {
    nova::Graphics g; g.initialize(0);
    nova::DesktopCompositor compositor(g);
    const UINT w=80,h=48;
    const uint32_t background=0xFF804020u; // BGRA bytes: 20 40 80 FF
    std::vector<uint32_t> base(static_cast<size_t>(w)*h,background);
    auto desktop=g.texture(w,h,DXGI_FORMAT_B8G8R8A8_UNORM);
    g.context->UpdateSubresource(desktop.Get(),0,nullptr,base.data(),w*4,0);
    nova::CursorImage image; image.width=6; image.height=4; image.type=DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR;
    // Packed as the decoder produces: bits 0-7 red, 8-15 green, 16-23 blue, 24-31 alpha.
    const uint32_t rows[4]={0xFF0000FFu,0xFF00FF00u,0xFFFFFFFFu,0xFFFF0000u};
    // The render target is B8G8R8A8, so a read-back word stores B in bits 0-7.
    auto targetWord=[](uint32_t rgba) {
        return ((rgba>>24)<<24)|(((rgba>>16)&255)<<0)|(((rgba>>8)&255)<<8)|((rgba&255)<<16);
    };
    image.pixels.resize(static_cast<size_t>(image.width)*image.height);
    for(UINT y=0;y<image.height;++y)for(UINT x=0;x<image.width;++x)image.pixels[static_cast<size_t>(y)*image.width+x]=rows[y];
    DXGI_OUTDUPL_POINTER_POSITION position{}; position.Visible=TRUE; position.Position={10,12};
    auto readback=[&](ID3D11Texture2D* texture,std::vector<uint32_t>& out,UINT& width,UINT& height) {
        D3D11_TEXTURE2D_DESC d{}; texture->GetDesc(&d); width=d.Width; height=d.Height;
        auto staging=g.texture(width,height,DXGI_FORMAT_B8G8R8A8_UNORM,true);
        g.context->CopyResource(staging.Get(),texture);
        D3D11_MAPPED_SUBRESOURCE map{}; nova::check(g.context->Map(staging.Get(),0,D3D11_MAP_READ,0,&map),"Cursor placement readback");
        out.assign(static_cast<size_t>(width)*height,0);
        for(UINT y=0;y<height;++y) memcpy(out.data()+static_cast<size_t>(y)*width,static_cast<BYTE*>(map.pData)+static_cast<size_t>(y)*map.RowPitch,width*4);
        g.context->Unmap(staging.Get(),0);
    };
    for(auto rotation:{DXGI_MODE_ROTATION_IDENTITY,DXGI_MODE_ROTATION_ROTATE90,DXGI_MODE_ROTATION_ROTATE180,DXGI_MODE_ROTATION_ROTATE270}) {
        auto output=compositor.process(desktop.Get(),rotation,position,image,1,true);
        std::vector<uint32_t> pixels; UINT ow=0,oh=0; readback(output.Get(),pixels,ow,oh);
        const bool quarter=rotation==DXGI_MODE_ROTATION_ROTATE90 || rotation==DXGI_MODE_ROTATION_ROTATE270;
        if(ow!=(quarter?h:w) || oh!=(quarter?w:h)) throw std::runtime_error("Composited cursor output dimensions invalid");
        auto at=[&](UINT x,UINT y){return pixels[static_cast<size_t>(y)*ow+x];};
        for(UINT y=0;y<4;++y) for(UINT x=0;x<6;++x)
            if(at(10+x,12+y)!=targetWord(rows[y])) throw std::runtime_error("Composited cursor is not upright at the pointer position for this rotation");
        if(at(9,12)!=background || at(16,12)!=background || at(10,16)!=background)
            throw std::runtime_error("Composited cursor painted outside its own shape");
        std::cout<<"compositor_cursor_rotation="<<static_cast<int>(rotation)<<" placement=upright PASSED\n";
    }
    return 0;
}
}
int main(int argc,char** argv) {
    try {
        if(argc>1 && std::string(argv[1])=="--readback-bench") return readbackBenchmark();
        compositorCursorPlacement();
        nova::ComRuntime runtime; nova::Graphics g; g.initialize(0);
        nova::Capture capture(g); capture.initialize(0);
        auto texture=g.texture(64,64,DXGI_FORMAT_NV12);
        nova::DesktopCompositor compositor(g);
        nova::ComPtr<ID3D11Texture2D> capturedDesktop;
        bool captured=false;
        const auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(5);
        while(std::chrono::steady_clock::now()<deadline) {
            nova::FrameTiming timing; auto frame=capture.acquire(timing); if(!frame) continue;
            D3D11_TEXTURE2D_DESC raw{}; frame->Get()->GetDesc(&raw);
            capturedDesktop=g.texture(raw.Width,raw.Height,DXGI_FORMAT_B8G8R8A8_UNORM);
            g.context->CopyResource(capturedDesktop.Get(),frame->Get());
            auto normalized=compositor.process(frame->Get(),capture.rotation,capture.pointerPosition,capture.cursor(),capture.cursorRevision);
            g.blit(normalized.Get(),0,texture.Get(),capture.width,capture.height); capture.release(); captured=true; break;
        }
        if(!captured) throw std::runtime_error("No real desktop captured during resource test");
        auto pixels=[&](ID3D11Texture2D* source) {
            D3D11_TEXTURE2D_DESC d{}; source->GetDesc(&d);
            auto staging=g.texture(d.Width,d.Height,DXGI_FORMAT_B8G8R8A8_UNORM,true);
            g.context->CopyResource(staging.Get(),source);
            std::vector<BYTE> result(static_cast<size_t>(d.Width)*d.Height*4);
            D3D11_MAPPED_SUBRESOURCE map{}; nova::check(g.context->Map(staging.Get(),0,D3D11_MAP_READ,0,&map),"Test desktop map");
            for(UINT y=0;y<d.Height;++y) memcpy(result.data()+static_cast<size_t>(y)*d.Width*4,static_cast<BYTE*>(map.pData)+static_cast<size_t>(y)*map.RowPitch,d.Width*4);
            g.context->Unmap(staging.Get(),0); return result;
        };
        auto original=pixels(capturedDesktop.Get()); D3D11_TEXTURE2D_DESC raw{}; capturedDesktop->GetDesc(&raw);
        for(auto rotation:{DXGI_MODE_ROTATION_IDENTITY,DXGI_MODE_ROTATION_ROTATE90,DXGI_MODE_ROTATION_ROTATE180,DXGI_MODE_ROTATION_ROTATE270}) {
            auto output=compositor.process(capturedDesktop.Get(),rotation,{},nova::CursorImage{},0);
            auto actual=pixels(output.Get()); D3D11_TEXTURE2D_DESC d{}; output->GetDesc(&d);
            const bool quarter=rotation==DXGI_MODE_ROTATION_ROTATE90 || rotation==DXGI_MODE_ROTATION_ROTATE270;
            if(d.Width!=(quarter?raw.Height:raw.Width) || d.Height!=(quarter?raw.Width:raw.Height)) throw std::runtime_error("Rotated GPU dimensions invalid");
            for(UINT y=0;y<d.Height;++y) for(UINT x=0;x<d.Width;++x) {
                const POINT source=nova::sourcePixel(x,y,raw.Width,raw.Height,rotation);
                for(size_t channel=0;channel<3;++channel)
                    if(actual[(static_cast<size_t>(y)*d.Width+x)*4+channel]!=original[(static_cast<size_t>(source.y)*raw.Width+source.x)*4+channel])
                        throw std::runtime_error("GPU rotation mismatch on real desktop pixels");
            }
        }
        std::cout << "GPU rotation identity/90/180/270 pixel comparisons PASSED on actual captured desktop (not a physical rotated-monitor test)\n";
        const auto& cursor=capture.cursor();
        if(!cursor.pixels.empty()) {
            DXGI_OUTDUPL_POINTER_POSITION position{}; position.Visible=TRUE;
            position.Position={static_cast<LONG>(raw.Width/2),static_cast<LONG>(raw.Height/2)};
            auto output=compositor.process(capturedDesktop.Get(),DXGI_MODE_ROTATION_IDENTITY,position,cursor,capture.cursorRevision);
            auto actual=pixels(output.Get());
            for(UINT y=0;y<cursor.height && y+raw.Height/2<raw.Height;++y) for(UINT x=0;x<cursor.width && x+raw.Width/2<raw.Width;++x) {
                uint32_t c=cursor.pixels[static_cast<size_t>(y)*cursor.width+x];
                size_t index=((static_cast<size_t>(y)+raw.Height/2)*raw.Width+x+raw.Width/2)*4;
                for(UINT channel=0;channel<3;++channel) {
                    UINT base=original[index+channel],color=(c>>((2-channel)*8))&255,alpha=c>>24,expected=0;
                    if(cursor.type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME) expected=(base&(c&255))^((c>>8)&255);
                    else if(cursor.type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR) expected=alpha==255?base^color:color;
                    else expected=static_cast<UINT>(std::lround((base*(255-alpha)+color*alpha)/255.0));
                    if(std::abs(static_cast<int>(actual[index+channel])-static_cast<int>(expected))>1) throw std::runtime_error("GPU cursor mismatch against actual DXGI shape");
                }
            }
            std::cout << "Actual DXGI cursor GPU pixel comparison PASSED type=" << cursor.type << '\n';
        } else std::cout << "Actual cursor comparison NOT EXECUTED: no separate DXGI cursor shape in this acquisition\n";
        auto gpuSample=g.sample(texture.Get(),12345,333333,true);
        auto cpuSample=g.sample(texture.Get(),12345,333333,false);
        DWORD gpuLength=0,cpuLength=0;
        nova::check(gpuSample->GetTotalLength(&gpuLength),"GPU sample length");
        nova::check(cpuSample->GetTotalLength(&cpuLength),"CPU sample length");
        std::cout << "NV12 surface sample length=" << gpuLength << " CPU sample length=" << cpuLength << " expected=6144\n";
        if(gpuLength!=6144 || cpuLength!=6144) throw std::runtime_error("NV12 sample current length invalid");
        LONGLONG time=0; nova::check(gpuSample->GetSampleTime(&time),"GPU timestamp");
        if(time!=12345) throw std::runtime_error("GPU sample timestamp changed");
        texture.Reset(); // The sample must own the underlying surface after the caller releases it.
        nova::ComPtr<IMFMediaBuffer> buffer; nova::check(gpuSample->GetBufferByIndex(0,&buffer),"GPU buffer");
        nova::ComPtr<IMFDXGIBuffer> dxgi; nova::check(buffer.As(&dxgi),"GPU DXGI interface");
        nova::ComPtr<ID3D11Texture2D> retained; nova::check(dxgi->GetResource(IID_PPV_ARGS(&retained)),"Retained GPU surface");
        D3D11_TEXTURE2D_DESC desc{}; retained->GetDesc(&desc);
        if(desc.Width!=64 || desc.Height!=64) throw std::runtime_error("Surface lifetime invalid");
        std::cout << "Real desktop GPU conversion, sample length/timestamp/ownership checks PASSED\n"; return 0;
    } catch(const nova::Error& e) { nova::logHr(e.what(),e.hr); return 2; }
      catch(const std::exception& e) { std::cerr << "FAILED: " << e.what() << '\n'; return 2; }
}
