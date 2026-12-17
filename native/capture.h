#pragma once
#include "graphics.h"
#include "cursor.h"
namespace nova {
class Capture {
    Graphics& graphics_;
    ComPtr<IDXGIOutputDuplication> duplication_;
    bool held_ = false;
    std::vector<BYTE> metadata_, pointer_;
    CursorImage cursor_;
public:
    UINT width = 0, height = 0;
    RECT desktop{};
    DXGI_OUTDUPL_POINTER_POSITION pointerPosition{};
    DXGI_OUTDUPL_POINTER_SHAPE_INFO pointerShape{};
    // Shape-space hotspot, kept for diagnostics. The compositor draws the shape
    // at the pointer position, which is already the hotspot on screen.
    POINT cursorHotspot{};
    DXGI_MODE_ROTATION rotation=DXGI_MODE_ROTATION_IDENTITY;
    uint64_t cursorRevision=0;
    const CursorImage& cursor() const { return cursor_; }
    explicit Capture(Graphics& g) : graphics_(g) {}
    Capture(const Capture&)=delete;
    Capture& operator=(const Capture&)=delete;
    ~Capture() { release(); }
    void initialize(UINT globalOutput);
    std::optional<ComPtr<ID3D11Texture2D>> acquire(FrameTiming& timing, UINT timeoutMs=10);
    void release() noexcept;
};
}
