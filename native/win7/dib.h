#pragma once
#include "common.h"

// Fixed-size offscreen surface for the Windows 7 software media path.
// No window handles, display acquisition or input permissions here.
namespace nova::win7 {
class Dib {
    HDC dc_=nullptr;
    HBITMAP bitmap_=nullptr;
    HGDIOBJ previous_=nullptr;
    BYTE* bits_=nullptr;
    const UINT width_,height_;

    void reset() noexcept {
        if (previous_ && previous_!=HGDI_ERROR) SelectObject(dc_,previous_);
        if (dc_) DeleteDC(dc_);
        if (bitmap_) DeleteObject(bitmap_);
    }

    static BYTE clip(int v) { return static_cast<BYTE>(std::clamp(v,0,255)); }
public:
    Dib(UINT width,UINT height) : width_(width),height_(height) {
        if(!width || !height || width>8192 || height>8192 || ((width|height)&1u)!=0 ||
           width*height>16777216u) throw std::invalid_argument("NV12 geometry");
        BITMAPINFO info{};
        auto& header=info.bmiHeader;
        header.biSize=sizeof(header);
        header.biWidth=static_cast<LONG>(width);
        header.biHeight=-static_cast<LONG>(height); // top-down, no point inversion
        header.biPlanes=1;
        header.biBitCount=32;
        header.biCompression=BI_RGB;
        void* bits=nullptr;
        dc_=CreateCompatibleDC(nullptr);
        if(dc_)bitmap_=CreateDIBSection(dc_,&info,DIB_RGB_COLORS,&bits,nullptr,0);
        if(bitmap_)previous_=SelectObject(dc_,bitmap_);
        if(!bits || !previous_ || previous_==HGDI_ERROR){
            reset();
            throw std::runtime_error("GDI bitmap");
        }
        bits_=static_cast<BYTE*>(bits);
    }
    ~Dib(){reset();}
    Dib(const Dib&)=delete;
    Dib& operator=(const Dib&)=delete;
    BYTE* pixels() { return bits_; }
    HDC dc() const { return dc_; }
    UINT width()const{return width_;}
    UINT height()const{return height_;}
    UINT nv12Bytes() const {return width_*height_*3/2;}

    void copyFrom(const Dib& source) {
        if(source.width_!=width_ || source.height_!=height_)throw std::invalid_argument("DIB size");
        if(!BitBlt(dc_,0,0,width_,height_,source.dc_,0,0,SRCCOPY) || !GdiFlush())
            throw std::runtime_error("DIB copy");
    }

    // Full-range BGRX to limited-range BT.709 (same colorimetry as graphics.cpp).
    // Average all four pixels before rounding each chroma sample.
    bool toNV12(BYTE* dest,UINT capacity) const noexcept {
        if(!dest || capacity<nv12Bytes())return false;
        BYTE* uv=dest+width_*height_;
        for(UINT y=0;y<height_;y+=2) {
            for(UINT x=0;x<width_;x+=2) {
                int sumR=0,sumG=0,sumB=0;
                for(UINT row=0;row<2;++row) {
                    UINT index=(y+row)*width_+x;
                    for(UINT col=0;col<2;++col,++index) {
                        const BYTE* p=bits_+4*index;
                        const int r=p[2],g=p[1],b=p[0];
                        dest[index]=static_cast<BYTE>(16+((47*r+157*g+16*b+128)>>8));
                        sumR+=r;sumG+=g;sumB+=b;
                    }
                }
                *uv++=static_cast<BYTE>(128+((-26*sumR-86*sumG+112*sumB+512)>>10));
                *uv++=static_cast<BYTE>(128+((112*sumR-102*sumG-10*sumB+512)>>10));
            }
        }
        return true;
    }

    bool fromNV12(const BYTE* src,UINT length) noexcept {
        if(!src || length<nv12Bytes())return false;
        for(UINT y=0;y<height_;++y) {
            const BYTE* uv=src+width_*(height_+y/2);
            for(UINT x=0;x<width_;++x) {
                const UINT i=y*width_+x;
                const int luma=298*(src[i]-16)+128;
                const int u=uv[x&~1u]-128,v=uv[x|1u]-128;
                auto* p=bits_+4*i;
                p[0]=clip((luma+541*u)>>8);
                p[1]=clip((luma-55*u-136*v)>>8);
                p[2]=clip((luma+459*v)>>8);
                p[3]=255;
            }
        }
        return true;
    }
};
}
