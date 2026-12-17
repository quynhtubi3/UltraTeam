#pragma once
#include "common.h"
#include <span>
namespace nova {
// Packed RGBA bytes for UINT shader loads. Mono: R=AND, G=XOR; color/masked: RGBA.
struct CursorImage { UINT width=0,height=0,type=0; std::vector<uint32_t> pixels; };
inline CursorImage decodeCursor(const DXGI_OUTDUPL_POINTER_SHAPE_INFO& shape,std::span<const BYTE> bytes) {
    CursorImage image;
    image.width=shape.Width; image.height=shape.Height; image.type=shape.Type;
    const bool mono=shape.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME;
    if(mono) image.height/=2;
    if(!image.width || !image.height || image.width>2048 || image.height>2048 || (mono && shape.Height%2) ||
        (!mono && shape.Type!=DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR && shape.Type!=DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR) ||
        shape.Pitch<(mono?(image.width+7)/8:image.width*4) || static_cast<uint64_t>(shape.Pitch)*shape.Height>bytes.size())
        throw std::runtime_error("Invalid or oversized DXGI pointer shape");
    image.pixels.resize(static_cast<size_t>(image.width)*image.height);
    for(UINT y=0;y<image.height;++y) for(UINT x=0;x<image.width;++x) {
        const size_t index=static_cast<size_t>(y)*shape.Pitch;
        uint32_t value;
        if(mono) {
            const BYTE bit=static_cast<BYTE>(0x80>>(x%8));
            const UINT a=(bytes[index+x/8]&bit)?255:0;
            const UINT b=(bytes[index+static_cast<size_t>(image.height)*shape.Pitch+x/8]&bit)?255:0;
            value=a|(b<<8);
        } else {
            size_t i=index+static_cast<size_t>(x)*4;
            value=static_cast<uint32_t>(bytes[i+2])|(static_cast<uint32_t>(bytes[i+1])<<8)|
                (static_cast<uint32_t>(bytes[i])<<16)|(static_cast<uint32_t>(bytes[i+3])<<24);
            if(shape.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR && bytes[i+3]!=0 && bytes[i+3]!=255)
                throw std::runtime_error("Invalid masked cursor alpha");
        }
        image.pixels[static_cast<size_t>(y)*image.width+x]=value;
    }
    return image;
}
inline POINT sourcePixel(UINT x,UINT y,UINT rawWidth,UINT rawHeight,DXGI_MODE_ROTATION rotation) {
    switch(rotation) {
    case DXGI_MODE_ROTATION_ROTATE90:return {static_cast<LONG>(y),static_cast<LONG>(rawHeight-1-x)};
    case DXGI_MODE_ROTATION_ROTATE180:return {static_cast<LONG>(rawWidth-1-x),static_cast<LONG>(rawHeight-1-y)};
    case DXGI_MODE_ROTATION_ROTATE270:return {static_cast<LONG>(rawWidth-1-y),static_cast<LONG>(x)};
    default:return {static_cast<LONG>(x),static_cast<LONG>(y)};
    }
}
}
