#pragma once
#include "common.h"
#include "gpu_timer.h"
namespace nova {
struct SampleTiming {
    double readbackSubmitMs=NAN,mapWaitMs=NAN,bufferAllocationMs=NAN,nv12CopyMs=NAN;
    bool readbackFull=true;UINT readbackRects=0;uint64_t readbackBytes=0;
    GpuTimer* gpuCopy=nullptr;LONGLONG frameId=0;
};
class Graphics {
public:
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGIAdapter1> adapter;
    ComPtr<ID3D11VideoDevice> videoDevice;
    ComPtr<ID3D11VideoContext> videoContext;
    ComPtr<IMFDXGIDeviceManager> manager;
    ComPtr<IDXGISwapChain1> swap;
    UINT width = 0, height = 0;
    void initialize(UINT outputIndex);
    void createSwap(HWND window, UINT w, UINT h);
    ComPtr<ID3D11Texture2D> texture(UINT w, UINT h, DXGI_FORMAT format, bool staging = false, UINT cpuAccess = D3D11_CPU_ACCESS_READ);
    void blit(ID3D11Texture2D* source, UINT slice, ID3D11Texture2D* target, UINT sourceWidth, UINT sourceHeight, bool letterbox = false);
    // regions == nullptr/empty reads back the whole frame. A non-empty list copies
    // only those even-aligned NV12 rectangles into the persistent staging surface,
    // which is verified against a full readback once per device generation.
    ComPtr<IMFSample> sample(ID3D11Texture2D* texture, LONGLONG pts, LONGLONG duration, bool gpu,SampleTiming* timing=nullptr,
        const std::vector<RECT>* regions=nullptr);
    bool partialReadbackEnabled() const { return !partialDisabled_; }
    uint64_t partialReadbacks=0,fullReadbacks=0;
    bool render(IMFSample* sample, UINT w, UINT h, UINT codedWidth, UINT codedHeight, LONG cpuStride,
        ID3D11Texture2D* reference = nullptr, const std::filesystem::path& snapshot = {});
private:
    HWND window_ = nullptr;
    struct Processor {
        UINT iw = 0, ih = 0, ow = 0, oh = 0;
        ComPtr<ID3D11VideoProcessorEnumerator> enumerator;
        ComPtr<ID3D11VideoProcessor> processor;
    } convert_, render_;
    ComPtr<ID3D11Texture2D> readback_, upload_, uploadStaging_, validation_;
    bool partialValidated_=false,partialDisabled_=false;
    UINT validatedSince_=0;
};
}
