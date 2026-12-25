#pragma once
#include "shared.h"
#include <mfreadwrite.h>
#include <wincodec.h>
#include <wrl/implements.h>
#include <wincrypt.h>
#include <optional>
#include <thread>
#pragma comment(lib,"mfreadwrite.lib")
#pragma comment(lib,"windowscodecs.lib")

namespace nova::net {
// One outstanding sample. The callback never touches a Peer or a UI object.
class CameraSample final : public Microsoft::WRL::RuntimeClass<Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>,IMFSourceReaderCallback> {
public:
    HANDLE event=CreateEvent(nullptr,FALSE,FALSE,nullptr);
    ComPtr<IMFSample> sample;
    HRESULT status=S_OK;
    ~CameraSample(){if(event)CloseHandle(event);}
    HRESULT STDMETHODCALLTYPE OnReadSample(HRESULT hr,DWORD,DWORD flags,LONGLONG,IMFSample* next) override{
        status=(flags&(MF_SOURCE_READERF_ERROR|MF_SOURCE_READERF_ENDOFSTREAM|MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED))?E_FAIL:hr;
        sample=next;SetEvent(event);return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnFlush(DWORD) override{return S_OK;}
    HRESULT STDMETHODCALLTYPE OnEvent(DWORD,IMFMediaEvent*) override{return S_OK;}
};

class CameraCapture {
    std::atomic<int64_t> lease{0};
    std::atomic_bool done{true},failed{false};
    std::thread worker;
    Queue<std::string,1> frames;
    static constexpr UINT w=320,h=180;
    bool active()const{return microseconds()<lease.load();}
    static std::string encode(IWICImagingFactory* factory,std::vector<BYTE>& bgr,float quality){
        ComPtr<IStream> stream;
        check(CreateStreamOnHGlobal(nullptr,TRUE,&stream),"camera stream");
        ComPtr<IWICBitmapEncoder> encoder;
        check(factory->CreateEncoder(GUID_ContainerFormatJpeg,nullptr,&encoder),"camera encoder");
        check(encoder->Initialize(stream.Get(),WICBitmapEncoderNoCache),"camera encoding");
        ComPtr<IWICBitmapFrameEncode> frame;ComPtr<IPropertyBag2> options;
        check(encoder->CreateNewFrame(&frame,&options),"camera frame");
        PROPBAG2 prop{};prop.pstrName=const_cast<wchar_t*>(L"ImageQuality");
        VARIANT value{};value.vt=VT_R4;value.fltVal=quality;
        check(options->Write(1,&prop,&value),"camera quality");
        check(frame->Initialize(options.Get()),"camera format");
        check(frame->SetSize(w,h),"camera size");
        auto fmt=GUID_WICPixelFormat24bppBGR;
        check(frame->SetPixelFormat(&fmt),"camera pixels");
        if(fmt!=GUID_WICPixelFormat24bppBGR)return {};
        check(frame->WritePixels(h,w*3,static_cast<UINT>(bgr.size()),bgr.data()),"camera encode");
        check(frame->Commit(),"camera commit");check(encoder->Commit(),"camera jpeg");
        STATSTG stat{};check(stream->Stat(&stat,STATFLAG_NONAME),"camera length");
        if(!stat.cbSize.QuadPart||stat.cbSize.QuadPart>10000)return {};
        std::string bytes(stat.cbSize.LowPart,'\0');
        check(stream->Seek({},STREAM_SEEK_SET,nullptr),"camera seek");
        ULONG read=0;check(stream->Read(bytes.data(),stat.cbSize.LowPart,&read),"camera bytes");
        return read==bytes.size()?bytes:std::string{};
    }
    // Keep the same session lease and remote receive path without opening a local source.
    void receiveOnly(){
        int64_t next=0;
        while(active()){
            const auto now=microseconds();
            if(now>=next){frames.push(std::string("3TV:no-camera"));next=now+1000000;}
            Sleep(50);
        }
    }
    void run(){
        ComRuntime runtime;
        ComPtr<IMFAttributes> attrs;
        check(MFCreateAttributes(&attrs,3),"camera settings");
        check(attrs->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE,MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID),"camera type");
        IMFActivate** devices=nullptr;UINT32 count=0;
        check(MFEnumDeviceSources(attrs.Get(),&devices,&count),"camera enumeration");
        ComPtr<IMFActivate> device;
        if(count)device=devices[0];
        for(UINT32 i=0;i<count;++i)devices[i]->Release();
        CoTaskMemFree(devices);
        if(!active())return;
        if(!device){receiveOnly();return;}
        ComPtr<IMFMediaSource> source;
        check(device->ActivateObject(IID_PPV_ARGS(&source)),"camera access");
        struct Shutdown {IMFMediaSource* source;~Shutdown(){source->Shutdown();}} shutdown{source.Get()};
        auto cb=Microsoft::WRL::Make<CameraSample>();
        if(!cb||!cb->event)throw std::runtime_error("camera event");
        check(attrs->SetUnknown(MF_SOURCE_READER_ASYNC_CALLBACK,cb.Get()),"camera callback");
        check(attrs->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING,TRUE),"camera rgb");
        ComPtr<IMFSourceReader> reader;
        check(MFCreateSourceReaderFromMediaSource(source.Get(),attrs.Get(),&reader),"camera reader");
        constexpr DWORD index=static_cast<DWORD>(MF_SOURCE_READER_FIRST_VIDEO_STREAM);
        ComPtr<IMFMediaType> type;
        check(MFCreateMediaType(&type),"camera type");
        check(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video),"camera video");
        check(type->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_RGB32),"camera rgb32");
        check(reader->SetCurrentMediaType(index,nullptr,type.Get()),"camera conversion");
        ComPtr<IMFMediaType> actual;
        check(reader->GetCurrentMediaType(index,&actual),"camera actual format");
        UINT32 width=0,height=0;
        check(MFGetAttributeSize(actual.Get(),MF_MT_FRAME_SIZE,&width,&height),"camera dimensions");
        if(!width||!height||width>8192||height>8192)throw std::runtime_error("camera size");
        LONG stride=static_cast<LONG>(MFGetAttributeUINT32(actual.Get(),MF_MT_DEFAULT_STRIDE,width*4));
        const auto pitch=std::abs(static_cast<int64_t>(stride));
        if(pitch<width*4||pitch>65536)throw std::runtime_error("camera stride");
        const double scale=std::min(double(width)/w,double(height)/h);
        std::vector<BYTE> pixels(w*h*3);
        ComPtr<IWICImagingFactory> factory;
        check(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory)),"camera WIC");
        int64_t next=0,last=microseconds();
        while(active()){
            cb->sample.Reset();
            check(reader->ReadSample(index,0,nullptr,nullptr,nullptr,nullptr),"camera read");
            while(WaitForSingleObject(cb->event,40)!=WAIT_OBJECT_0){
                if(!active())return;
                if(microseconds()-last>8000000)throw std::runtime_error("camera timeout");
            }
            check(cb->status,"camera frame");
            const auto now=microseconds();
            if(now-last>8000000)throw std::runtime_error("camera stalled");
            if(!active()||!cb->sample||now<next)continue;
            next=now+96000;
            ComPtr<IMFMediaBuffer> data;
            check(cb->sample->ConvertToContiguousBuffer(&data),"camera buffer");
            BYTE* ptr=nullptr;DWORD len=0;
            check(data->Lock(&ptr,nullptr,&len),"camera lock");
            if(!ptr||pitch*height>len){data->Unlock();throw std::runtime_error("camera bounds");}
            for(UINT y=0;y<h;++y){
                UINT sy=static_cast<UINT>((height-h*scale)*.5+y*scale);
                const auto row=ptr+pitch*(stride<0?height-1-sy:sy);
                for(UINT x=0;x<w;++x){
                    UINT sx=static_cast<UINT>((width-w*scale)*.5+x*scale);
                    memcpy(&pixels[(y*w+x)*3],row+sx*4,3);
                }
            }
            data->Unlock();
            auto jpeg=encode(factory.Get(),pixels,.64f);
            if(jpeg.empty())jpeg=encode(factory.Get(),pixels,.32f);
            if(active()&&!jpeg.empty()){frames.push(std::move(jpeg));last=now;}
        }
    }
public:
#ifdef THREE_TVIEW_AUDIO_TEST
    void fixtureNoCamera(){
        lease=microseconds()+5000000;
        worker=std::thread([this]{receiveOnly();});
    }
    static std::string fixture(IWICImagingFactory* factory,BYTE color){
        std::vector<BYTE> pixels(w*h*3,color);
        return encode(factory,pixels,.64f);
    }
#endif
    void stop(){lease=0;frames.clear();}
    bool tick(int64_t until){
        if(done){
            if(worker.joinable())worker.join();
            if(failed.exchange(false))return false;
            lease=until;done=false;
            worker=std::thread([this]{try{run();}catch(...){failed=active();}done=true;});
        }else if(lease!=0)lease=until;
        return true;
    }
    std::optional<std::string> pop(){return frames.pop();}
    ~CameraCapture(){stop();if(worker.joinable())worker.join();}
};
}
