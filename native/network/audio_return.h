#pragma once
#include <wrl/implements.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <array>
#pragma comment(lib,"mmdevapi.lib")

namespace nova::net {
inline DWORD audioOwnerPid=GetCurrentProcessId();
inline std::atomic<int64_t> chatVoiceUntil{0};
#ifdef NOVA_WIN7
// Windows 7 cannot import ActivateAudioInterfaceAsync. Reuse the regular
// WASAPI speaker endpoint and the existing voice return gate.
struct ReturnFreeAudio {
    static ComPtr<IAudioClient> open(){return {};}
};
#else
// The project still builds with the 19041 SDK. Use the process-loopback
// activation ABI on systems that provide the virtual endpoint.
class ReturnFreeAudio final : public Microsoft::WRL::RuntimeClass<Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>,IActivateAudioInterfaceCompletionHandler,Microsoft::WRL::FtmBase> {
    HANDLE ready=CreateEvent(nullptr,FALSE,FALSE,nullptr);
    ComPtr<IAudioClient> client;
    struct ProcessParams {UINT32 activationType,pid,mode;} params{1,audioOwnerPid,1};
public:
    ~ReturnFreeAudio(){if(ready)CloseHandle(ready);}
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation* operation) override{
        HRESULT status=E_FAIL;
        ComPtr<IUnknown> object;
        if(SUCCEEDED(operation->GetActivateResult(&status,&object))&&SUCCEEDED(status)&&object)object.As(&client);
        SetEvent(ready);return S_OK;
    }
    static ComPtr<IAudioClient> open(){
        auto request=Microsoft::WRL::Make<ReturnFreeAudio>();
        if(!request||!request->ready)return {};
        PROPVARIANT options{};options.vt=VT_BLOB;
        options.blob.cbSize=sizeof(ProcessParams);options.blob.pBlobData=reinterpret_cast<BYTE*>(&request->params);
        ComPtr<IActivateAudioInterfaceAsyncOperation> operation;
        if(FAILED(ActivateAudioInterfaceAsync(L"VAD\\Process_Loopback",__uuidof(IAudioClient),&options,request.Get(),&operation))
           ||WaitForSingleObject(request->ready,1200)!=WAIT_OBJECT_0||!request->client)return {};
        WAVEFORMATEX fmt{WAVE_FORMAT_PCM,2,48000,192000,4,16,0};
        if(FAILED(request->client->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK,600000,0,&fmt,nullptr)))return {};
        return request->client;
    }
};
#endif
// Fallback for Windows versions without process loopback. Only duck the
// desktop mix while remote voice is audible; never gate the outgoing mic.
struct VoiceReturnGate {
    std::atomic<int64_t> until=0;
    void played(const int16_t* pcm,size_t count,int64_t now){
        for(size_t i=0;i<count;++i)if(std::abs(int(pcm[i]))>64){until=now+180000;break;}
    }
    bool duck(int64_t now)const{return now<until.load()||now<chatVoiceUntil.load();}
};
}
