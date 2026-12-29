// Exercise the production software codec using memory buffers. No Desktop
// Duplication, capture, screen input, network or hardware encoder required.
#include "codec.h"
#include "dib.h"
#ifdef NOVA_WIN7
#include "session/surfaces.h"
#endif
using namespace nova;
using nova::win7::Dib;

namespace {
int checkDib() {
    for(const auto& size:std::vector<SIZE>{{0,2},{2,0},{3,2},{2,5},{8194,2},{8192,8192}}){
        try {Dib invalid(size.cx,size.cy);return 10;}
        catch(const std::invalid_argument&){}
    }
    Dib surface(2,2);
    BYTE frame[7]{};
    frame[6]=42;
    if(surface.toNV12(frame,5) || surface.fromNV12(frame,5) ||
       surface.toNV12(nullptr,6) || surface.fromNV12(nullptr,6))return 11;
    memset(surface.pixels(),255,16);
    if(!surface.toNV12(frame,6) || frame[0]!=235 || frame[4]!=128 || frame[5]!=128 ||
       frame[6]!=42 || !surface.fromNV12(frame,6) || surface.pixels()[0]!=255)return 12;
    memset(surface.pixels(),0,16);
    if(!surface.toNV12(frame,6) || frame[3]!=16 || frame[4]!=128 || frame[5]!=128)return 13;
    surface.pixels()[2]=255;
    if(!surface.toNV12(frame,6) || frame[4]!=122 || frame[5]!=156)return 14;
    return 0;
}

ComPtr<IMFSample> pattern(const Options& options, UINT index,Dib& source,Dib& copy) {
    const DWORD bytes=source.nv12Bytes();
    memset(source.pixels(),(index/6)%2?220:25,options.width*options.height*4);
    // Red in the top-left, blue in the bottom-right. Detect vertical flips
    // and UV swaps even when the encoded luminance looks plausible.
    for(UINT row=0;row<64;++row){
        for(UINT col=0;col<64;++col){
            auto* red=source.pixels()+4*(row*options.width+col);
            auto* blue=source.pixels()+4*((options.height-1-row)*options.width+options.width-1-col);
            red[0]=red[1]=blue[1]=blue[2]=0;
            red[2]=blue[0]=255;
        }
    }
    copy.copyFrom(source);
    ComPtr<IMFMediaBuffer> buffer;
    check(MFCreateMemoryBuffer(bytes,&buffer),"allocate");
    BYTE* data=nullptr;
    check(buffer->Lock(&data,nullptr,nullptr),"lock");
    const bool converted=copy.toNV12(data,bytes);
    check(buffer->Unlock(),"unlock");
    if(!converted)throw std::runtime_error("BGRX to NV12");
    check(buffer->SetCurrentLength(bytes),"length");
    ComPtr<IMFSample> sample;
    check(MFCreateSample(&sample),"sample");
    check(sample->AddBuffer(buffer.Get()),"buffer");
    const auto duration=10000000LL/options.fps;
    check(sample->SetSampleTime(index*duration),"time");
    check(sample->SetSampleDuration(duration),"duration");
    return sample;
}

int run() {
    ComRuntime runtime;
    Graphics cpu;
    Codec encoder,decoder;
    Options options;
    options.width=512; options.height=256; options.bitrate=800000;
    options.allowSoftware=options.softwareDecoder=true;
    encoder.encoder(cpu,options,true);
    if(encoder.hardwareEncoder || encoder.gpuInput)return 2;
    decoder.decoder(cpu,options,encoder.outputType().Get());
    if(decoder.gpuInput)return 2;
    const std::atomic_bool stop{false};
    Dib source(options.width,options.height),copy(options.width,options.height);
    Dib rendered(options.width,options.height),presented(options.width,options.height);
#ifdef NOVA_WIN7
    // No real desktop capture. Exercise the worker's DIB presentation to an
    // unshown, non-interactive test surface of a different aspect ratio.
    struct FixtureWindow {
        HWND hwnd=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,345,220,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        ~FixtureWindow(){if(hwnd)DestroyWindow(hwnd);}
    } fixture;
    if(!fixture.hwnd)return 15;
    win7::Display display;
#endif
    UINT encoded=0,decoded=0,bright=0,dark=0,colors=0;
    for(UINT i=0;i<90;++i){
        encoder.send(pattern(options,i,source,copy).Get(),stop);
        while(auto packet=encoder.receive()){
            if(++encoded>90)return 3;
            decoder.send(packet.Get(),stop);
            while(auto output=decoder.receive()){
                if(++decoded>encoded)return 3;
#ifdef NOVA_WIN7
                if(!display.render(fixture.hwnd,output.Get(),options.width,options.height,
                                   options.width,options.height,options.width))return 16;
#endif
                ComPtr<IMFMediaBuffer> buffer;
                check(output->ConvertToContiguousBuffer(&buffer),"contiguous");
                BYTE* pixels=nullptr;
                DWORD length=0;
                check(buffer->Lock(&pixels,nullptr,&length),"decode");
                const bool converted=length==rendered.nv12Bytes() && rendered.fromNV12(pixels,length);
                check(buffer->Unlock(),"unlock output");
                if(!converted)return 7;
                presented.copyFrom(rendered);
                const auto* frame=presented.pixels();
                const auto* red=frame+4*(32*options.width+32);
                const auto* blue=frame+4*((options.height-32)*options.width+options.width-32);
                const auto* center=frame+4*((options.height/2)*options.width+options.width/2);
                colors+=red[2]>190 && red[0]<60 && blue[2]<60 && blue[0]>190;
                bright+=center[1]>170;
                dark+=center[1]<70;
            }
        }
    }
    std::cout<<"SYNTHETIC_H264 encoded="<<encoded<<" decoded="<<decoded
             <<" bright="<<bright<<" dark="<<dark<<" colors="<<colors<<'\n';
    return (decoded>=30 && bright>=10 && dark>=10 && colors==decoded)?0:4;
}
}
int main(int argc,char** argv){
    try{
        const int bounds=checkDib();
        if(bounds!=0 || (argc==2 && std::string(argv[1])=="--check-dib"))return bounds;
        return argc==1?run():9;
    }
    catch(const Error& e){logHr("media",e.hr);return 5;}
    catch(...){return 6;}
}
