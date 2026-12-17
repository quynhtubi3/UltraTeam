#include "graphics.h"
namespace nova {
namespace {
struct ReadMap {
    ID3D11DeviceContext* context; ID3D11Texture2D* texture;
    D3D11_MAPPED_SUBRESOURCE data{};
    ReadMap(ID3D11DeviceContext* c,ID3D11Texture2D* t,D3D11_MAP mode=D3D11_MAP_READ) : context(c),texture(t) { check(c->Map(t,0,mode,0,&data),"GPU staging Map"); }
    ~ReadMap() { context->Unmap(texture,0); }
    ReadMap(const ReadMap&)=delete;
};
bool matches(ID3D11Texture2D* t,UINT w,UINT h) {
    if(!t) return false;
    D3D11_TEXTURE2D_DESC d{}; t->GetDesc(&d); return d.Width==w && d.Height==h;
}
}
void Graphics::initialize(UINT outputIndex) {
    ComPtr<IDXGIFactory1> factory;
    check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)), "CreateDXGIFactory1");
    // Global output index walks attached monitors across adapters; create the device on its owner.
    UINT current = 0;
    for (UINT a = 0; ; ++a) {
        ComPtr<IDXGIAdapter1> candidate;
        HRESULT hr = factory->EnumAdapters1(a, &candidate);
        if (hr == DXGI_ERROR_NOT_FOUND) break;
        check(hr, "EnumAdapters1");
        for (UINT o = 0; ; ++o) {
            ComPtr<IDXGIOutput> output;
            hr = candidate->EnumOutputs(o, &output);
            if (hr == DXGI_ERROR_NOT_FOUND) break;
            check(hr, "EnumOutputs");
            DXGI_OUTPUT_DESC desc{}; check(output->GetDesc(&desc), "Output description");
            if (!desc.AttachedToDesktop) continue;
            if (current++ == outputIndex) { adapter = candidate; break; }
        }
        if (adapter) break;
    }
    if (!adapter) throw std::runtime_error("Requested attached display does not exist");
    DXGI_ADAPTER_DESC1 desc{}; check(adapter->GetDesc1(&desc), "Adapter description");
    std::cout << "adapter=" << utf8(desc.Description) << " vendor=0x" << std::hex << desc.VendorId << std::dec << '\n';
    D3D_FEATURE_LEVEL level;
    check(D3D11CreateDevice(adapter.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr,
        D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT,
        nullptr, 0, D3D11_SDK_VERSION, &device, &level, &context), "D3D11CreateDevice (hardware only)");
    std::cout << "feature_level=0x" << std::hex << level << std::dec << '\n';
    ComPtr<ID3D10Multithread> multi;
    if (SUCCEEDED(context.As(&multi))) multi->SetMultithreadProtected(TRUE);
    check(device.As(&videoDevice), "ID3D11VideoDevice unavailable");
    check(context.As(&videoContext), "ID3D11VideoContext unavailable");
    UINT token;
    check(MFCreateDXGIDeviceManager(&token, &manager), "MFCreateDXGIDeviceManager");
    check(manager->ResetDevice(device.Get(), token), "DXGI device manager ResetDevice");
}
void Graphics::createSwap(HWND hwnd, UINT w, UINT h) {
    window_=hwnd;
    RECT client{}; check(GetClientRect(hwnd,&client)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Initial client rectangle");
    if(client.right>0 && client.bottom>0) { w=static_cast<UINT>(client.right); h=static_cast<UINT>(client.bottom); }
    width = w; height = h;
    ComPtr<IDXGIFactory2> factory; check(adapter->GetParent(IID_PPV_ARGS(&factory)), "IDXGIFactory2");
    DXGI_SWAP_CHAIN_DESC1 d{}; d.Width = w; d.Height = h; d.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    d.SampleDesc.Count = 1; d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; d.BufferCount = 2;
    d.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL; d.Scaling = DXGI_SCALING_STRETCH;
    check(factory->CreateSwapChainForHwnd(device.Get(), hwnd, &d, nullptr, nullptr, &swap), "CreateSwapChainForHwnd");
    ComPtr<IDXGIDevice1> dxgi; check(device.As(&dxgi), "IDXGIDevice1");
    check(dxgi->SetMaximumFrameLatency(1), "SetMaximumFrameLatency");
    check(factory->MakeWindowAssociation(hwnd, DXGI_MWA_NO_ALT_ENTER), "MakeWindowAssociation");
}
ComPtr<ID3D11Texture2D> Graphics::texture(UINT w, UINT h, DXGI_FORMAT format, bool staging,UINT cpuAccess) {
    D3D11_TEXTURE2D_DESC d{}; d.Width = w; d.Height = h; d.MipLevels = 1; d.ArraySize = 1;
    d.Format = format; d.SampleDesc.Count = 1; d.Usage = staging ? D3D11_USAGE_STAGING : D3D11_USAGE_DEFAULT;
    d.BindFlags = staging ? 0 : D3D11_BIND_RENDER_TARGET;
    d.CPUAccessFlags = staging ? cpuAccess : 0;
    ComPtr<ID3D11Texture2D> result; check(device->CreateTexture2D(&d, nullptr, &result), "CreateTexture2D"); return result;
}
void Graphics::blit(ID3D11Texture2D* source, UINT slice, ID3D11Texture2D* target, UINT sw, UINT sh,bool letterbox) {
    D3D11_TEXTURE2D_DESC td{}; target->GetDesc(&td);
    Processor& p = td.Format == DXGI_FORMAT_NV12 ? convert_ : render_;
    if (!p.processor || p.iw != sw || p.ih != sh || p.ow != td.Width || p.oh != td.Height) {
        p = {}; p.iw = sw; p.ih = sh; p.ow = td.Width; p.oh = td.Height;
        D3D11_VIDEO_PROCESSOR_CONTENT_DESC d{};
        d.InputFrameFormat = D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE;
        d.InputWidth = sw; d.InputHeight = sh; d.OutputWidth = td.Width; d.OutputHeight = td.Height;
        d.InputFrameRate = {30,1}; d.OutputFrameRate = {30,1}; d.Usage = D3D11_VIDEO_USAGE_PLAYBACK_NORMAL;
        check(videoDevice->CreateVideoProcessorEnumerator(&d, &p.enumerator), "CreateVideoProcessorEnumerator");
        check(videoDevice->CreateVideoProcessor(p.enumerator.Get(), 0, &p.processor), "CreateVideoProcessor");
    }
    D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC in{}; in.ViewDimension = D3D11_VPIV_DIMENSION_TEXTURE2D;
    in.Texture2D.ArraySlice = slice;
    ComPtr<ID3D11VideoProcessorInputView> iv;
    check(videoDevice->CreateVideoProcessorInputView(source, p.enumerator.Get(), &in, &iv), "CreateVideoProcessorInputView");
    D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC out{}; out.ViewDimension = D3D11_VPOV_DIMENSION_TEXTURE2D;
    ComPtr<ID3D11VideoProcessorOutputView> ov;
    check(videoDevice->CreateVideoProcessorOutputView(target, p.enumerator.Get(), &out, &ov), "CreateVideoProcessorOutputView");
    RECT src{0,0,static_cast<LONG>(sw),static_cast<LONG>(sh)}, dst{0,0,static_cast<LONG>(td.Width),static_cast<LONG>(td.Height)};
    const RECT targetRect=dst;
    if(letterbox) dst=fitRect(sw,sh,td.Width,td.Height);
    videoContext->VideoProcessorSetStreamSourceRect(p.processor.Get(), 0, TRUE, &src);
    videoContext->VideoProcessorSetStreamDestRect(p.processor.Get(), 0, TRUE, &dst);
    videoContext->VideoProcessorSetOutputTargetRect(p.processor.Get(), TRUE, &targetRect);
    D3D11_VIDEO_COLOR black{}; black.RGBA.A=1;
    videoContext->VideoProcessorSetOutputBackgroundColor(p.processor.Get(),FALSE,&black);
    videoContext->VideoProcessorSetStreamFrameFormat(p.processor.Get(), 0, D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
    // BGRA full range, NV12 limited range BT.709, for both conversion directions.
    D3D11_TEXTURE2D_DESC sd{}; source->GetDesc(&sd);
    D3D11_VIDEO_PROCESSOR_COLOR_SPACE input{}, output{};
    input.YCbCr_Matrix = 1; output.YCbCr_Matrix = 1;
    input.Nominal_Range = sd.Format == DXGI_FORMAT_NV12 ? 1 : 2;
    output.Nominal_Range = td.Format == DXGI_FORMAT_NV12 ? 1 : 2;
    videoContext->VideoProcessorSetStreamColorSpace(p.processor.Get(), 0, &input);
    videoContext->VideoProcessorSetOutputColorSpace(p.processor.Get(), &output);
    videoContext->VideoProcessorSetStreamAutoProcessingMode(p.processor.Get(), 0, FALSE);
    D3D11_VIDEO_PROCESSOR_STREAM stream{}; stream.Enable = TRUE; stream.pInputSurface = iv.Get();
    check(videoContext->VideoProcessorBlt(p.processor.Get(), ov.Get(), 0, 1, &stream), "VideoProcessorBlt");
}
ComPtr<IMFSample> Graphics::sample(ID3D11Texture2D* tex, LONGLONG pts, LONGLONG duration, bool gpu,SampleTiming* timing,
    const std::vector<RECT>* regions) {
    ComPtr<IMFSample> s; check(MFCreateSample(&s), "MFCreateSample");
    ComPtr<IMFMediaBuffer> buffer;
    if (gpu) {
        check(MFCreateDXGISurfaceBuffer(__uuidof(ID3D11Texture2D), tex, 0, FALSE, &buffer), "MFCreateDXGISurfaceBuffer");
        ComPtr<IMF2DBuffer> two; check(buffer.As(&two),"GPU IMF2DBuffer"); DWORD length=0;
        check(two->GetContiguousLength(&length),"GPU NV12 contiguous length");
        check(buffer->SetCurrentLength(length),"GPU NV12 current length");
    }
    else {
        D3D11_TEXTURE2D_DESC d{}; tex->GetDesc(&d);
        bool full = !regions || regions->empty() || partialDisabled_;
        if (!full) for (const RECT& r : *regions)
            if (r.left<0 || r.top<0 || r.right>static_cast<LONG>(d.Width) || r.bottom>static_cast<LONG>(d.Height) ||
                r.right<=r.left || r.bottom<=r.top || (r.left&1) || (r.top&1) || (r.right&1) || (r.bottom&1)) { full=true; break; }
        if (!matches(readback_.Get(),d.Width,d.Height)) { readback_ = texture(d.Width, d.Height, DXGI_FORMAT_NV12, true); full=true; }
        if(timing && timing->gpuCopy)timing->gpuCopy->begin(timing->frameId);
        auto copyStart=timing?ticks():0;
        if(full) context->CopyResource(readback_.Get(), tex);
        else {
            // CopySubresourceRegion reports nothing for planar surfaces; a driver
            // that mishandles the box is caught by the one-time validation below.
            for(const RECT& r : *regions) {
                D3D11_BOX box{static_cast<UINT>(r.left),static_cast<UINT>(r.top),0,
                    static_cast<UINT>(r.right),static_cast<UINT>(r.bottom),1};
                context->CopySubresourceRegion(readback_.Get(),0,r.left,r.top,0,tex,0,&box);
            }
        }
        if(timing)timing->readbackSubmitMs=ms(ticks()-copyStart);
        if(timing && timing->gpuCopy)timing->gpuCopy->end();
        const DWORD size = d.Width * d.Height * 3 / 2;
        auto pack=[&](const D3D11_MAPPED_SUBRESOURCE& mapped) {
            auto allocationStart=timing?ticks():0;
            buffer.Reset();
            check(MFCreateMemoryBuffer(size, &buffer), "MFCreateMemoryBuffer NV12");
            BYTE* data; check(buffer->Lock(&data, nullptr, nullptr), "Lock NV12");
            if(timing)timing->bufferAllocationMs=ms(ticks()-allocationStart);
            auto nv12Start=timing?ticks():0;
            for (UINT y = 0; y < d.Height * 3 / 2; ++y)
                memcpy(data + static_cast<size_t>(y) * d.Width, static_cast<BYTE*>(mapped.pData) + static_cast<size_t>(y) * mapped.RowPitch, d.Width);
            if(timing)timing->nv12CopyMs=ms(ticks()-nv12Start);
            check(buffer->Unlock(), "Unlock NV12"); check(buffer->SetCurrentLength(size), "NV12 length");
        };
        bool valid=true;
        {
            auto mapStart=timing?ticks():0;ReadMap mapped(context.Get(),readback_.Get());
            if(timing)timing->mapWaitMs=ms(ticks()-mapStart);
            if(!full && (!partialValidated_ || ++validatedSince_>=300)) {
                // Proof on real content: the partial staging must match a fresh full
                // readback inside every copied rectangle. Runs on the first partial
                // frame and then periodically, so a driver that starts under-reporting
                // changes cannot silently ship stale pixels.
                validatedSince_=0;
                if(!validation_) validation_=texture(d.Width,d.Height,DXGI_FORMAT_NV12,true);
                context->CopyResource(validation_.Get(),tex);
                bool same=true;
                {
                    ReadMap expected(context.Get(),validation_.Get());
                    const BYTE* actual=static_cast<const BYTE*>(mapped.data.pData);
                    const BYTE* reference=static_cast<const BYTE*>(expected.data.pData);
                    const size_t actualChroma=static_cast<size_t>(mapped.data.RowPitch)*d.Height;
                    const size_t referenceChroma=static_cast<size_t>(expected.data.RowPitch)*d.Height;
                    for(const RECT& r : *regions) {
                        const size_t rectWidth=static_cast<size_t>(r.right-r.left);
                        for(LONG y=r.top;y<r.bottom && same;++y)
                            same=!memcmp(actual+static_cast<size_t>(y)*mapped.data.RowPitch+r.left,
                                         reference+static_cast<size_t>(y)*expected.data.RowPitch+r.left,rectWidth);
                        for(LONG y=r.top/2;y<r.bottom/2 && same;++y)
                            same=!memcmp(actual+actualChroma+static_cast<size_t>(y)*mapped.data.RowPitch+r.left,
                                         reference+referenceChroma+static_cast<size_t>(y)*expected.data.RowPitch+r.left,rectWidth);
                        if(!same) break;
                    }
                }
                validation_.Reset();
                if(same) partialValidated_=true;
                else { partialDisabled_=true; valid=false; }
            }
            if(valid) pack(mapped.data);
        }
        if(!valid) {
            // Only reachable once per generation: repair with a complete readback
            // before handing a frame that could contain stale pixels to the encoder.
            std::cout<<"READBACK_PARTIAL_DISABLED reason=validation_mismatch\n";
            full=true;
            context->CopyResource(readback_.Get(), tex);
            auto mapStart=ticks();ReadMap repaired(context.Get(),readback_.Get());
            if(timing)timing->mapWaitMs=std::max(timing->mapWaitMs,ms(ticks()-mapStart));
            pack(repaired.data);
        }
        if(timing) {
            timing->readbackFull=full;
            timing->readbackRects=full?0:static_cast<UINT>(regions->size());
            if(full) timing->readbackBytes=static_cast<uint64_t>(d.Width)*d.Height*3/2;
            else { uint64_t pixels=0; for(const RECT& r : *regions) pixels+=static_cast<uint64_t>(r.right-r.left)*(r.bottom-r.top); timing->readbackBytes=pixels*3/2; }
        }
        if(full) ++fullReadbacks; else ++partialReadbacks;
    }
    check(s->AddBuffer(buffer.Get()), "AddBuffer"); check(s->SetSampleTime(pts), "SetSampleTime");
    check(s->SetSampleDuration(duration), "SetSampleDuration"); return s;
}
bool Graphics::render(IMFSample* s, UINT w, UINT h, UINT codedWidth, UINT codedHeight,LONG cpuStride,
    ID3D11Texture2D* reference, const std::filesystem::path& snapshot) {
    ComPtr<IMFMediaBuffer> buffer; check(s->GetBufferByIndex(0, &buffer), "Decoded buffer");
    ComPtr<IMFDXGIBuffer> dxgi; ComPtr<ID3D11Texture2D> tex; UINT slice = 0;
    if (SUCCEEDED(buffer.As(&dxgi))) {
        check(dxgi->GetResource(IID_PPV_ARGS(&tex)), "Decoded DXGI resource");
        check(dxgi->GetSubresourceIndex(&slice), "Decoded subresource");
        D3D11_TEXTURE2D_DESC d{}; tex->GetDesc(&d); slice /= d.MipLevels;
    } else {
        const bool firstUpload=!upload_;
        if(firstUpload) std::cout << "cpu_upload coded=" << codedWidth << 'x' << codedHeight << " declared_stride=" << cpuStride << " path=write-staging-copy\n";
        if (!matches(upload_.Get(),codedWidth,codedHeight)) upload_ = texture(codedWidth,codedHeight,DXGI_FORMAT_NV12);
        if (!matches(uploadStaging_.Get(),codedWidth,codedHeight)) uploadStaging_ = texture(codedWidth,codedHeight,DXGI_FORMAT_NV12,true,D3D11_CPU_ACCESS_WRITE);
        auto uploadPixels=[&](const BYTE* pixels,UINT pitch) {
            // UpdateSubresource on NV12 hangs inside the installed legacy Intel driver.
            // A mapped write-staging surface also lets us honor both the CPU and GPU row pitches.
            {
                ReadMap mapped(context.Get(),uploadStaging_.Get(),D3D11_MAP_WRITE);
                if(mapped.data.RowPitch<codedWidth) throw std::runtime_error("Short GPU upload row pitch");
                for(UINT y=0;y<codedHeight*3/2;++y)
                    memcpy(static_cast<BYTE*>(mapped.data.pData)+static_cast<size_t>(y)*mapped.data.RowPitch,pixels+static_cast<size_t>(y)*pitch,codedWidth);
            }
            context->CopyResource(upload_.Get(),uploadStaging_.Get());
        };
        // IMF2DBuffer exposes the decoder's true stride (including padded surfaces).
        ComPtr<IMF2DBuffer> two; BYTE* data = nullptr; LONG stride = static_cast<LONG>(codedWidth);
        if (SUCCEEDED(buffer.As(&two))) {
            check(two->Lock2D(&data, &stride), "Decoded Lock2D");
            struct Unlock { IMF2DBuffer* buffer; ~Unlock(){ buffer->Unlock2D(); } } unlock{two.Get()};
            if (stride < static_cast<LONG>(codedWidth)) throw std::runtime_error("Unsupported decoded NV12 stride");
            uploadPixels(data,static_cast<UINT>(stride));
        } else {
            DWORD length = 0; check(buffer->Lock(&data,nullptr,&length), "Decoded Lock");
            struct Unlock { IMFMediaBuffer* buffer; ~Unlock(){ buffer->Unlock(); } } unlock{buffer.Get()};
            const uint64_t required=cpuStride>0?static_cast<uint64_t>(cpuStride)*codedHeight*3/2:UINT64_MAX;
            if (cpuStride<static_cast<LONG>(codedWidth) || length<required) throw std::runtime_error("Short or invalid-stride decoded NV12 buffer");
            uploadPixels(data,static_cast<UINT>(cpuStride));
        }
        tex = upload_;
    }
    if(reference) {
        // This opt-in content check deliberately stalls the GPU once; do not use this run for latency acceptance.
        auto readPixels=[&](ID3D11Texture2D* source) {
            auto staging=texture(w,h,DXGI_FORMAT_B8G8R8A8_UNORM,true);
            context->CopyResource(staging.Get(),source);
            ReadMap map(context.Get(),staging.Get());
            std::vector<BYTE> pixels(static_cast<size_t>(w)*h*4);
            for(UINT y=0;y<h;++y) memcpy(pixels.data()+static_cast<size_t>(y)*w*4,static_cast<BYTE*>(map.data.pData)+static_cast<size_t>(y)*map.data.RowPitch,w*4);
            return pixels;
        };
        auto decodedRgb=texture(w,h,DXGI_FORMAT_B8G8R8A8_UNORM);
        blit(tex.Get(),slice,decodedRgb.Get(),w,h); auto decoded=readPixels(decodedRgb.Get());
        auto refRgb=texture(w,h,DXGI_FORMAT_B8G8R8A8_UNORM);
        blit(reference,0,refRgb.Get(),w,h); auto expected=readPixels(refRgb.Get());
        double error=0,sum=0,squares=0;
        for(size_t i=0;i<decoded.size();++i) if(i%4!=3) {
            double a=expected[i],delta=static_cast<double>(decoded[i])-a;
            error+=delta*delta; sum+=a; squares+=a*a;
        }
        const double n=static_cast<double>(w)*h*3;
        double psnr=error?10*std::log10(255.0*255.0/(error/n)):INFINITY;
        double deviation=std::sqrt(std::max(0.0,squares/n-(sum/n)*(sum/n)));
        BITMAPFILEHEADER fh{}; BITMAPINFOHEADER ih{};
        fh.bfType=0x4d42; fh.bfOffBits=sizeof(fh)+sizeof(ih); fh.bfSize=fh.bfOffBits+static_cast<DWORD>(decoded.size());
        ih.biSize=sizeof(ih); ih.biWidth=static_cast<LONG>(w); ih.biHeight=-static_cast<LONG>(h);
        ih.biPlanes=1; ih.biBitCount=32; ih.biCompression=BI_RGB;
        std::ofstream file(snapshot,std::ios::binary);
        file.write(reinterpret_cast<const char*>(&fh),sizeof(fh)); file.write(reinterpret_cast<const char*>(&ih),sizeof(ih));
        file.write(reinterpret_cast<const char*>(decoded.data()),static_cast<std::streamsize>(decoded.size()));
        if(!file) throw std::runtime_error("Snapshot write failed");
        std::cout << "CONTENT_CHECK RGB_PSNR_dB=" << psnr << " reference_stddev=" << deviation << " saved=" << snapshot.string() << '\n';
        if(deviation<1 || psnr<20) throw std::runtime_error("Content check rejected blank reference or severe decode mismatch");
    }
    RECT client{}; check(GetClientRect(window_,&client)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Preview client rectangle");
    if(IsIconic(window_) || client.right<=0 || client.bottom<=0) return false;
    const UINT targetWidth=static_cast<UINT>(client.right),targetHeight=static_cast<UINT>(client.bottom);
    if(width!=targetWidth || height!=targetHeight) {
        // No back-buffer references or views survive this function; all ownership stays on the media worker.
        check(swap->ResizeBuffers(0,targetWidth,targetHeight,DXGI_FORMAT_UNKNOWN,0),"Preview ResizeBuffers");
        width=targetWidth; height=targetHeight;
        std::cout << "preview_resize=" << width << 'x' << height << '\n';
    }
    ComPtr<ID3D11Texture2D> back; check(swap->GetBuffer(0,IID_PPV_ARGS(&back)), "Swap chain buffer");
    blit(tex.Get(),slice,back.Get(),w,h,true);
    HRESULT hr=swap->Present(0,0); check(hr, "Present");
    return hr!=DXGI_STATUS_OCCLUDED;
}
}
