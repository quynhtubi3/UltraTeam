#include "network/media.h"
namespace {
std::atomic_bool stopped=false;
LRESULT CALLBACK procedure(HWND window,UINT message,WPARAM w,LPARAM l){
    if(message==WM_CLOSE){stopped=true;return 0;}
    return DefWindowProcW(window,message,w,l);
}
void pump(){MSG message{};while(PeekMessageW(&message,nullptr,0,0,PM_REMOVE)){TranslateMessage(&message);DispatchMessageW(&message);}}
void require(bool value,const char* reason){if(!value)throw std::runtime_error(reason);}
}
int main(){
    HWND window=nullptr;int result=0;
    try{
        WNDCLASSW type{};type.lpfnWndProc=procedure;type.hInstance=GetModuleHandleW(nullptr);type.lpszClassName=L"ThreeTViewStaticRecoveryDiagnostic";
        require(RegisterClassW(&type)!=0,"Cannot register diagnostic window");
        window=CreateWindowW(type.lpszClassName,L"3TView — Local REAL desktop / H264 retained-frame recovery test",WS_OVERLAPPEDWINDOW,CW_USEDEFAULT,CW_USEDEFAULT,680,440,nullptr,nullptr,type.hInstance,nullptr);
        require(window!=nullptr,"Cannot create visible diagnostic");ShowWindow(window,SW_SHOW);UpdateWindow(window);pump();
        nova::ComRuntime runtime;
        nova::Options options;options.allowSoftware=true;options.softwareDecoder=true;
        options.width=640;options.height=360;options.widthExplicit=options.heightExplicit=true;
        options.result=std::filesystem::path(L"artifacts/engine")/(L"static-recovery-"+std::to_wstring(GetTickCount64()))/L"media.csv";
        std::filesystem::create_directories(options.result.parent_path());
        nova::net::HostMedia host(options);
        require(!host.repeatLast(stopped),"No frame may be fabricated before real capture");
        std::optional<nova::net::AccessUnit> first;
        auto until=std::chrono::steady_clock::now()+std::chrono::seconds(5);
        while(!first&&std::chrono::steady_clock::now()<until){pump();first=host.next(stopped,true);if(!first)Sleep(2);}
        require(bool(first)&&!first->bytes.empty(),"Real desktop capture/encode unavailable");
        // An overdue periodic refresh may encode newly captured pixels, but
        // must never replace a stationary desktop with a retained-frame IDR.
        auto refreshUntil=std::chrono::steady_clock::now()+std::chrono::milliseconds(250);
        while(std::chrono::steady_clock::now()<refreshUntil){
            pump();auto refresh=host.next(stopped,false,true);
            if(refresh){
                require(refresh->idr && !refresh->recoveryReplay,"Periodic refresh replayed the retained desktop");
                first=std::move(refresh);
            }
            Sleep(2);
        }
        require(host.recoveryReplays==0,"Periodic refresh must wait for capture");
        const auto captured=host.captured,submitted=host.submitted;
        // Deliberately never feed the first captured IDR to this fresh decoder.
        // Recover only from the owned, real NV12 surface; no new DXGI acquisition.
        nova::net::ViewerMedia viewer(window,host.options);
        for(int i=0;i<3;i++){
            pump();auto recovery=host.repeatLast(stopped);
            require(recovery&&recovery->idr&&recovery->recoveryReplay,"Recovery must emit a real H264 IDR");
            require(recovery->capturedUs==first->capturedUs,"Retained content must keep its original capture time");
            require(viewer.consume(*recovery,stopped)==nova::net::DecodeStep::Output,"Recovered IDR with SPS/PPS failed to decode");
        }
        require(host.captured==captured&&host.submitted==submitted+3&&host.recoveryReplays==3,"Recovery must not count synthetic new captures");
        require(viewer.presented==3&&viewer.decodeErrors==0,"Recovered frames were not presented");
        stopped=true;bool cancelled=false;try{host.repeatLast(stopped);}catch(const nova::Cancelled&){cancelled=true;}
        require(cancelled&&host.submitted==submitted+3,"Cancellation must fence retained encoding");
        host.finishProfiling();
        std::cout<<"STATIC_RECOVERY_REAL_CAPTURE_H264_PRESENT_PASS recovery_idrs=3 presented="<<viewer.presented<<" hardware_encoder_mft="<<host.hardware<<" software_decoder_requested=1\n";
    }catch(const std::exception& e){std::cerr<<"STATIC_RECOVERY_FAILED "<<e.what()<<'\n';result=1;}
    if(window)DestroyWindow(window);return result;
}
