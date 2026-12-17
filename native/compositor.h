#pragma once
#include "graphics.h"
#include "cursor.h"
namespace nova {
// Rotation and color/monochrome/XOR cursors are composed before NV12 conversion; no desktop CPU readback.
class DesktopCompositor {
    Graphics& g_;
    ComPtr<ID3D11VertexShader> vertex_;
    ComPtr<ID3D11PixelShader> pixel_,colorPixel_;
    ComPtr<ID3D11BlendState> alphaBlend_;
    ComPtr<ID3D11Buffer> constants_;
    ComPtr<ID3D11RasterizerState> rasterizer_;
    ComPtr<ID3D11Texture2D> source_,target_,cursor_;
    ComPtr<ID3D11ShaderResourceView> sourceView_,cursorView_;
    ComPtr<ID3D11RenderTargetView> targetView_;
    uint64_t cursorRevision_=UINT64_MAX;
public:
    uint64_t passes=0,cursorFrames=0;
    explicit DesktopCompositor(Graphics& graphics);
    ComPtr<ID3D11Texture2D> process(ID3D11Texture2D* source,DXGI_MODE_ROTATION rotation,
        const DXGI_OUTDUPL_POINTER_POSITION& position,const CursorImage& image,uint64_t revision,bool drawCursor=true);
};
}
