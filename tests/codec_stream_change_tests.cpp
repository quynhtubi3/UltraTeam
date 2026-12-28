#include "codec.h"
#include <wrl/implements.h>
// MFT control-flow fixtures, not generated video and not hardware acceptance.
namespace {
void require(bool value,const char* text){if(!value)throw std::runtime_error(text);}
using namespace nova;
using Microsoft::WRL::RuntimeClass;
using Microsoft::WRL::RuntimeClassFlags;
using Microsoft::WRL::ClassicCom;
class Transform final:public RuntimeClass<RuntimeClassFlags<ClassicCom>,IMFTransform,IMFMediaEventGenerator>{
public:
    ComPtr<IMFMediaType> offered,current;
    ComPtr<IMFMediaEventQueue> queue;
    std::vector<ComPtr<IMFSample>> samples;
    std::vector<ComPtr<IMFCollection>> collections;
    unsigned changes=1,calls=0,sets=0;
    unsigned enumerations=0;
    DWORD enumerationLimit=1,streamFlags=MFT_OUTPUT_STREAM_PROVIDES_SAMPLES;
    HRESULT setResult=S_OK,outputResult=S_OK,eventResult=S_OK;
    DWORD outputStatus=0;
    bool asynchronous=false,signalAfterSet=true;
    Transform(){check(MFCreateEventQueue(&queue),"Fixture event queue");}
    ~Transform(){queue->Shutdown();}
    void ready(){check(queue->QueueEventParamVar(METransformHaveOutput,GUID_NULL,S_OK,nullptr),"Fixture output event");}
    HRESULT STDMETHODCALLTYPE GetEvent(DWORD flags,IMFMediaEvent** event)override{return queue->GetEvent(flags,event);}
    HRESULT STDMETHODCALLTYPE BeginGetEvent(IMFAsyncCallback* callback,IUnknown* state)override{return queue->BeginGetEvent(callback,state);}
    HRESULT STDMETHODCALLTYPE EndGetEvent(IMFAsyncResult* result,IMFMediaEvent** event)override{return queue->EndGetEvent(result,event);}
    HRESULT STDMETHODCALLTYPE QueueEvent(MediaEventType type,REFGUID guid,HRESULT status,const PROPVARIANT* value)override{return queue->QueueEventParamVar(type,guid,status,value);}
    HRESULT STDMETHODCALLTYPE GetOutputAvailableType(DWORD,DWORD index,IMFMediaType** type)override{
        ++enumerations;if(index>=enumerationLimit)return MF_E_NO_MORE_TYPES;return offered.CopyTo(type);
    }
    HRESULT STDMETHODCALLTYPE SetOutputType(DWORD,IMFMediaType* type,DWORD)override{
        released(); // Previous output samples/events must be gone before reconfiguration.
        ++sets;if(FAILED(setResult))return setResult;
        current=type;if(asynchronous&&signalAfterSet)ready();return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetOutputStreamInfo(DWORD,MFT_OUTPUT_STREAM_INFO* info)override{
        *info={};info->dwFlags=streamFlags;info->cbSize=1024;return S_OK;
    }
    HRESULT STDMETHODCALLTYPE ProcessOutput(DWORD,DWORD,MFT_OUTPUT_DATA_BUFFER* output,DWORD* status)override{
        ++calls;*status=0;output->dwStatus=outputStatus;
        // Supply objects even on STREAM_CHANGE: Codec must release them.
        check(MFCreateCollection(&output->pEvents),"Fixture collection");
        if(!output->pSample)check(MFCreateSample(&output->pSample),"Fixture sample");
        if(FAILED(eventResult)){
            ComPtr<IMFMediaEvent> event;check(MFCreateMediaEvent(MEError,GUID_NULL,eventResult,nullptr,&event),"Fixture error event");
            check(output->pEvents->AddElement(event.Get()),"Fixture in-band error");
        }
        samples.emplace_back(output->pSample);collections.emplace_back(output->pEvents);
        if(calls<=changes)return MF_E_TRANSFORM_STREAM_CHANGE;
        return outputResult;
    }
    HRESULT STDMETHODCALLTYPE ProcessMessage(MFT_MESSAGE_TYPE,ULONG_PTR)override{return S_OK;}
    HRESULT STDMETHODCALLTYPE GetStreamLimits(DWORD*,DWORD*,DWORD*,DWORD*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetStreamCount(DWORD*,DWORD*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetStreamIDs(DWORD,DWORD*,DWORD,DWORD*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetInputStreamInfo(DWORD,MFT_INPUT_STREAM_INFO*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetAttributes(IMFAttributes**)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetInputStreamAttributes(DWORD,IMFAttributes**)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetOutputStreamAttributes(DWORD,IMFAttributes**)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE DeleteInputStream(DWORD)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE AddInputStreams(DWORD,DWORD*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetInputAvailableType(DWORD,DWORD,IMFMediaType**)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE SetInputType(DWORD,IMFMediaType*,DWORD)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetInputCurrentType(DWORD,IMFMediaType**)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetOutputCurrentType(DWORD,IMFMediaType** type)override{return current.CopyTo(type);}
    HRESULT STDMETHODCALLTYPE GetInputStatus(DWORD,DWORD*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetOutputStatus(DWORD*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE SetOutputBounds(LONGLONG,LONGLONG)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE ProcessEvent(DWORD,IMFMediaEvent*)override{return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE ProcessInput(DWORD,IMFSample*,DWORD)override{return E_NOTIMPL;}
    void released(){
        for(auto& sample:samples){auto refs=sample->AddRef();sample->Release();require(refs==2,"Output sample reference leaked");}
        for(auto& collection:collections){auto refs=collection->AddRef();collection->Release();require(refs==2,"Output event collection reference leaked");}
    }
};
}
namespace nova {
struct CodecTestAccess {
    static void setup(Codec& codec,Transform* transform,bool asynchronous){
        Options options;options.width=640;options.height=360;
        codec.transform_=transform;codec.encoding_=true;codec.width_=640;codec.height_=360;
        codec.encoderOutput_=Codec::h264Type(options);
        codec.asynchronous_=asynchronous;
        if(asynchronous){check(transform->QueryInterface(IID_PPV_ARGS(&codec.events_)),"Fixture events");transform->ready();}
    }
};
}
namespace {
void compatible(bool asynchronous,unsigned changes){
    Codec codec;auto transform=Microsoft::WRL::Make<Transform>();
    Options options;options.width=640;options.height=360;
    transform->offered=Codec::h264Type(options);transform->asynchronous=asynchronous;transform->changes=changes;
    CodecTestAccess::setup(codec,transform.Get(),asynchronous);
    require(bool(codec.receive()),"Compatible initial type must resume output");
    require(transform->sets==changes&&transform->calls==changes+1,"Unexpected startup output calls");
    // No stream renegotiation after the first produced sample.
    transform->changes=transform->calls+1;if(asynchronous)transform->ready();
    bool rejected=false;try{codec.receive();}catch(const Error& error){rejected=error.hr==MF_E_TRANSFORM_STREAM_CHANGE;}
    require(rejected,"Running encoder format change must be rejected");
    transform->released();
}
void rejected(unsigned variant){
    Codec codec;auto transform=Microsoft::WRL::Make<Transform>();Options options;options.width=640;options.height=360;
    transform->offered=Codec::h264Type(options);
    if(variant==0)MFSetAttributeSize(transform->offered.Get(),MF_MT_FRAME_SIZE,1280,720);
    if(variant==1)transform->offered->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_NV12);
    if(variant==2)MFSetAttributeRatio(transform->offered.Get(),MF_MT_FRAME_RATE,60,1);
    if(variant==3)transform->offered->SetUINT32(MF_MT_MPEG2_PROFILE,eAVEncH264VProfile_High);
    if(variant==4)transform->changes=3;
    if(variant==5)transform->offered->SetUINT32(MF_MT_INTERLACE_MODE,MFVideoInterlace_FieldInterleavedUpperFirst);
    if(variant==6)MFSetAttributeRatio(transform->offered.Get(),MF_MT_PIXEL_ASPECT_RATIO,2,1);
    if(variant==7)transform->offered->SetString(MF_MT_MPEG2_PROFILE,L"invalid-profile-type");
    if(variant==8)transform->offered->SetString(MF_MT_INTERLACE_MODE,L"invalid-interlace-type");
    CodecTestAccess::setup(codec,transform.Get(),false);
    bool rejected=false;try{codec.receive();}catch(const Error& error){rejected=error.hr==MF_E_TRANSFORM_STREAM_CHANGE;}
    require(rejected,"Unsafe/repeated output change must fail");require(transform->sets<=2,"Unbounded output negotiation");
    transform->released();
}
void extraPaths(){
    for(DWORD flags:{DWORD(0),DWORD(MFT_OUTPUT_STREAM_PROVIDES_SAMPLES),DWORD(MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES)}){
        Codec codec;auto transform=Microsoft::WRL::Make<Transform>();Options options;options.width=640;options.height=360;
        transform->offered=Codec::h264Type(options);transform->streamFlags=flags;
        CodecTestAccess::setup(codec,transform.Get(),false);
        require(bool(codec.receive()),"Both output allocation models must work");transform->released();
    }
    {
        Codec codec;auto transform=Microsoft::WRL::Make<Transform>();Options options;options.width=640;options.height=360;
        transform->offered=Codec::h264Type(options);transform->offered->DeleteItem(MF_MT_FRAME_RATE);
        transform->offered->DeleteItem(MF_MT_FRAME_SIZE);transform->offered->DeleteItem(MF_MT_MPEG2_PROFILE);
        CodecTestAccess::setup(codec,transform.Get(),false);
        require(bool(codec.receive()),"Partial available type must preserve configured attributes");transform->released();
    }
    {
        Codec codec;auto transform=Microsoft::WRL::Make<Transform>();Options options;options.width=640;options.height=360;
        transform->offered=Codec::h264Type(options);transform->enumerationLimit=100;transform->setResult=MF_E_INVALIDMEDIATYPE;
        CodecTestAccess::setup(codec,transform.Get(),false);
        bool rejected=false;try{codec.receive();}catch(const Error& error){rejected=error.hr==MF_E_TRANSFORM_STREAM_CHANGE;}
        require(rejected&&transform->enumerations==32&&transform->sets==32,"Rejected type enumeration must be bounded");transform->released();
    }
    for(unsigned variant=0;variant<3;++variant){
        Codec codec;auto transform=Microsoft::WRL::Make<Transform>();
        transform->changes=0;transform->asynchronous=true;
        if(variant==0)transform->outputResult=MF_E_TRANSFORM_NEED_MORE_INPUT;
        if(variant==1)transform->outputStatus=MFT_OUTPUT_DATA_BUFFER_NO_SAMPLE;
        if(variant==2)transform->eventResult=E_ACCESSDENIED;
        CodecTestAccess::setup(codec,transform.Get(),true);
        bool need=false;
        bool errored=false;try{require(!codec.receive(&need),"No sample on NEED_MORE_INPUT/NO_SAMPLE");}catch(const Error& error){errored=error.hr==E_ACCESSDENIED;}
        require(need==(variant==0),"Only NEED_MORE_INPUT permits immediate resubmission");
        require(errored==(variant==2),"In-band error must propagate unchanged");
        require(!codec.receive()&&transform->calls==1,"Failed/no-sample output must consume async event");transform->released();
    }
}
void asyncWait(){
    Codec codec;auto transform=Microsoft::WRL::Make<Transform>();Options options;options.width=640;options.height=360;
    transform->offered=Codec::h264Type(options);transform->asynchronous=true;transform->signalAfterSet=false;
    CodecTestAccess::setup(codec,transform.Get(),true);
    require(!codec.receive()&&transform->calls==1,"STREAM_CHANGE must consume async event");
    require(!codec.receive()&&transform->calls==1,"No ProcessOutput without new event");
    transform->ready();require(bool(codec.receive())&&transform->calls==2,"New event must resume output");
    require(!codec.receive()&&transform->calls==2,"Successful output must consume async event");
    transform->released();
}
}
int main(){
    try{
        nova::ComRuntime runtime;
        compatible(false,1);compatible(false,2);compatible(true,1);compatible(true,2);
        for(unsigned variant=0;variant<9;++variant)rejected(variant);
        asyncWait();extraPaths();
        require(nova::startupSoftwareFallbackAllowed(MF_E_TRANSFORM_STREAM_CHANGE,true,true,0,false),"Permitted startup fallback");
        require(!nova::startupSoftwareFallbackAllowed(MF_E_TRANSFORM_STREAM_CHANGE,false,true,0,false),"No recursive software fallback");
        require(!nova::startupSoftwareFallbackAllowed(MF_E_TRANSFORM_STREAM_CHANGE,true,false,0,false),"No unpermitted software fallback");
        require(!nova::startupSoftwareFallbackAllowed(MF_E_TRANSFORM_STREAM_CHANGE,true,true,1,false),"No running stream restart");
        require(!nova::startupSoftwareFallbackAllowed(MF_E_TRANSFORM_STREAM_CHANGE,true,true,0,true),"Fallback is single use");
        require(!nova::startupSoftwareFallbackAllowed(E_FAIL,true,true,0,false),"Unrelated errors remain errors");
        std::cout<<"CODEC_STARTUP_CONTRACTS_PASS (MFT control flow only; not hardware/video acceptance)\n";return 0;
    }catch(const std::exception& error){std::cerr<<"CODEC_STARTUP_CONTRACTS_FAILED "<<error.what()<<'\n';return 1;}
}
