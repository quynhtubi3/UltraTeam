#include "compositor.h"
#include <d3dcompiler.h>
namespace nova {
namespace {
constexpr char shader[]=R"hlsl(
cbuffer Frame : register(b0) { uint rw,rh,rotation,kind; int cx,cy; uint cw,ch; };
Texture2D<float4> desktop : register(t0);
Texture2D<uint4> cursorImage : register(t1);
float4 vertex(uint id:SV_VertexID):SV_Position {
    float2 p=float2((id<<1)&2,id&2); return float4(p*float2(2,-2)+float2(-1,1),0,1);
}
float4 pixel(float4 position:SV_Position):SV_Target {
    int2 p=int2(position.xy), raw=p;
    if(rotation==2) raw=int2(p.y,int(rh)-1-p.x);
    else if(rotation==3) raw=int2(int(rw)-1-p.x,int(rh)-1-p.y);
    else if(rotation==4) raw=int2(int(rw)-1-p.y,p.x);
    float3 base=desktop.Load(int3(raw,0)).rgb;
    int2 local=p-int2(cx,cy);
    if(kind!=0 && local.x>=0 && local.y>=0 && local.x<int(cw) && local.y<int(ch)) {
        uint4 c=cursorImage.Load(int3(local,0));
        uint3 b=uint3(round(saturate(base)*255));
        if(kind==1) base=float3((b & c.rrr) ^ c.ggg)/255.0;
        else if(kind==4) base=c.a==255 ? float3(b ^ c.rgb)/255.0 : float3(c.rgb)/255.0;
        else base=lerp(base,float3(c.rgb)/255.0,float(c.a)/255.0);
    }
    return float4(base,1);
}
float4 colorCursor(float4 position:SV_Position):SV_Target {
    int2 local=int2(position.xy)-int2(cx,cy);
    return float4(cursorImage.Load(int3(local,0)))/255.0;
}
)hlsl";
ComPtr<ID3DBlob> compile(const char* entry,const char* target) {
    ComPtr<ID3DBlob> code,errors;
    HRESULT hr=D3DCompile(shader,sizeof(shader)-1,"ThreeTViewDesktop",nullptr,nullptr,entry,target,
        D3DCOMPILE_OPTIMIZATION_LEVEL3|D3DCOMPILE_ENABLE_STRICTNESS,0,&code,&errors);
    if(FAILED(hr) && errors) std::cerr.write(static_cast<const char*>(errors->GetBufferPointer()),static_cast<std::streamsize>(errors->GetBufferSize()));
    check(hr,"Compile desktop compositor shader"); return code;
}
}
DesktopCompositor::DesktopCompositor(Graphics& g) : g_(g) {
    auto vs=compile("vertex","vs_4_0"),ps=compile("pixel","ps_4_0"),color=compile("colorCursor","ps_4_0");
    check(g.device->CreateVertexShader(vs->GetBufferPointer(),vs->GetBufferSize(),nullptr,&vertex_),"Compositor vertex shader");
    check(g.device->CreatePixelShader(ps->GetBufferPointer(),ps->GetBufferSize(),nullptr,&pixel_),"Compositor pixel shader");
    check(g.device->CreatePixelShader(color->GetBufferPointer(),color->GetBufferSize(),nullptr,&colorPixel_),"Color cursor shader");
    D3D11_BLEND_DESC blend{};
    auto& b=blend.RenderTarget[0]; b.BlendEnable=TRUE; b.SrcBlend=D3D11_BLEND_SRC_ALPHA; b.DestBlend=D3D11_BLEND_INV_SRC_ALPHA;
    b.BlendOp=b.BlendOpAlpha=D3D11_BLEND_OP_ADD; b.SrcBlendAlpha=D3D11_BLEND_ONE; b.DestBlendAlpha=D3D11_BLEND_INV_SRC_ALPHA;
    b.RenderTargetWriteMask=D3D11_COLOR_WRITE_ENABLE_ALL;
    check(g.device->CreateBlendState(&blend,&alphaBlend_),"Cursor alpha blend");
    D3D11_BUFFER_DESC d{}; d.ByteWidth=32; d.Usage=D3D11_USAGE_DEFAULT; d.BindFlags=D3D11_BIND_CONSTANT_BUFFER;
    check(g.device->CreateBuffer(&d,nullptr,&constants_),"Compositor constant buffer");
    D3D11_RASTERIZER_DESC r{}; r.FillMode=D3D11_FILL_SOLID; r.CullMode=D3D11_CULL_NONE; r.DepthClipEnable=TRUE; r.ScissorEnable=TRUE;
    check(g.device->CreateRasterizerState(&r,&rasterizer_),"Compositor rasterizer");
}
ComPtr<ID3D11Texture2D> DesktopCompositor::process(ID3D11Texture2D* source,DXGI_MODE_ROTATION rotation,
    const DXGI_OUTDUPL_POINTER_POSITION& position,const CursorImage& image,uint64_t revision,bool drawCursor) {
    const bool cursorVisible=drawCursor && position.Visible && !image.pixels.empty();
    if(rotation<=DXGI_MODE_ROTATION_IDENTITY && !cursorVisible) return ComPtr<ID3D11Texture2D>(source);
    D3D11_TEXTURE2D_DESC d{}; source->GetDesc(&d);
    if(d.Format!=DXGI_FORMAT_B8G8R8A8_UNORM || d.ArraySize!=1 || d.MipLevels!=1) throw std::runtime_error("Unsupported captured desktop surface");
    UINT ow=d.Width,oh=d.Height;
    if(rotation==DXGI_MODE_ROTATION_ROTATE90 || rotation==DXGI_MODE_ROTATION_ROTATE270) std::swap(ow,oh);
    const bool identity=rotation<=DXGI_MODE_ROTATION_IDENTITY;
    const bool alphaOnly=identity && image.type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR;
    const bool needsBackground=!alphaOnly;
    D3D11_TEXTURE2D_DESC old{}; if(source_) source_->GetDesc(&old);
    if(needsBackground && (!source_ || old.Width!=d.Width || old.Height!=d.Height)) {
        sourceView_.Reset(); source_.Reset();
        d.Usage=D3D11_USAGE_DEFAULT; d.CPUAccessFlags=0; d.MiscFlags=0; d.BindFlags=D3D11_BIND_SHADER_RESOURCE;
        check(g_.device->CreateTexture2D(&d,nullptr,&source_),"Compositor source texture");
        check(g_.device->CreateShaderResourceView(source_.Get(),nullptr,&sourceView_),"Compositor source view");
    }
    if(target_) target_->GetDesc(&old);
    if(!target_ || old.Width!=ow || old.Height!=oh) {
        targetView_.Reset(); target_=g_.texture(ow,oh,DXGI_FORMAT_B8G8R8A8_UNORM);
        check(g_.device->CreateRenderTargetView(target_.Get(),nullptr,&targetView_),"Compositor target view");
    }
    if(cursorVisible && (cursorRevision_!=revision || !cursor_)) {
        cursorView_.Reset(); cursor_.Reset();
        D3D11_TEXTURE2D_DESC cd{}; cd.Width=image.width; cd.Height=image.height; cd.MipLevels=1; cd.ArraySize=1;
        cd.Format=DXGI_FORMAT_R8G8B8A8_UINT; cd.SampleDesc.Count=1; cd.Usage=D3D11_USAGE_IMMUTABLE; cd.BindFlags=D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA data{image.pixels.data(),image.width*4,0};
        check(g_.device->CreateTexture2D(&cd,&data,&cursor_),"Cursor GPU texture");
        check(g_.device->CreateShaderResourceView(cursor_.Get(),nullptr,&cursorView_),"Cursor GPU view"); cursorRevision_=revision;
    }
    if(needsBackground) g_.context->CopyResource(source_.Get(),source);
    // The common color-cursor case needs one GPU background copy and a tiny scissored alpha draw,
    // not a fullscreen pixel pass. Mono/masked cursors sample the original background for AND/XOR.
    if(identity) g_.context->CopyResource(target_.Get(),source);
    struct Constants { UINT rw,rh,rotation,kind; LONG x,y; UINT w,h; } c{
        d.Width,d.Height,static_cast<UINT>(rotation),cursorVisible?image.type:0,position.Position.x,position.Position.y,image.width,image.height};
    g_.context->UpdateSubresource(constants_.Get(),0,nullptr,&c,0,0);
    D3D11_VIEWPORT vp{0,0,static_cast<FLOAT>(ow),static_cast<FLOAT>(oh),0,1};
    g_.context->RSSetViewports(1,&vp); g_.context->RSSetState(rasterizer_.Get());
    RECT clip{0,0,static_cast<LONG>(ow),static_cast<LONG>(oh)};
    if(identity) {
        clip.left=std::max<LONG>(0,c.x); clip.top=std::max<LONG>(0,c.y);
        clip.right=static_cast<LONG>(std::min<int64_t>(ow,static_cast<int64_t>(c.x)+c.w));
        clip.bottom=static_cast<LONG>(std::min<int64_t>(oh,static_cast<int64_t>(c.y)+c.h));
        if(clip.left>=clip.right || clip.top>=clip.bottom) return target_;
    }
    g_.context->RSSetScissorRects(1,&clip);
    ID3D11RenderTargetView* rt=targetView_.Get(); g_.context->OMSetRenderTargets(1,&rt,nullptr);
    g_.context->OMSetBlendState(alphaOnly?alphaBlend_.Get():nullptr,nullptr,0xffffffff);
    g_.context->IASetInputLayout(nullptr); g_.context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    g_.context->VSSetShader(vertex_.Get(),nullptr,0); g_.context->PSSetShader(alphaOnly?colorPixel_.Get():pixel_.Get(),nullptr,0);
    ID3D11Buffer* cb=constants_.Get(); g_.context->PSSetConstantBuffers(0,1,&cb);
    ID3D11ShaderResourceView* resources[]{needsBackground?sourceView_.Get():nullptr,cursorVisible?cursorView_.Get():nullptr};
    g_.context->PSSetShaderResources(0,2,resources); g_.context->Draw(3,0);
    ID3D11ShaderResourceView* empty[]{nullptr,nullptr}; g_.context->PSSetShaderResources(0,2,empty);
    g_.context->OMSetRenderTargets(0,nullptr,nullptr);
    ++passes; if(cursorVisible) ++cursorFrames;
    return target_;
}
}
