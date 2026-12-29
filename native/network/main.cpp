#include "transport.h"
#include "desktop_pipe.h"
#include "audio_return.h"
#include "input.h"
#include "cursor_sync.h"
#include "failure_code.h"
#include <windowsx.h>
namespace {
std::atomic_bool stopped=false;
std::atomic_int windowStopReason=0;
bool destroyingAfterWorker=false;
bool desktopViewer=false;
nova::net::ViewerPointer viewerPointer;
void clearViewerPointer(HWND window){
    const bool held=viewerPointer.held();viewerPointer.reset();
    if(GetCapture()==window)ReleaseCapture();
    // A posted loss may arrive after refocus and a new press. Release that press
    // too rather than clearing its local ownership while leaving it held remotely.
    if(held)nova::net::queueViewerInput(nova::net::Json{{"t","release"}});
}
void setVideoCursor(HWND window,POINT point){
    using namespace nova::net;RECT client{};if(!GetClientRect(window,&client))return;
    // A negotiated local cursor is drawn by this window at pointer rate; hiding it
    // would reintroduce the 30 fps composited-cursor path the negotiation removed.
    if(viewerLocalCursor.load()){
        // Mirror the host's real shape (I-beam, hand, resize, app cursors).
        const int mode=viewerCursorMode.load();
        HCURSOR shape=nullptr;
        if(mode==1)shape=viewerCursorIcon.load();
        if(mode!=2 && !shape)shape=LoadCursorW(nullptr,IDC_ARROW);
        SetCursor(shape);
        return;
    }
    bool hide=hideLocalVideoCursor(true,viewerVideoPresented.load(),true,point.x,point.y,
        viewerSourceWidth.load(),viewerSourceHeight.load(),static_cast<UINT>(std::max<LONG>(0,client.right)),static_cast<UINT>(std::max<LONG>(0,client.bottom)));
    // Only this HWND's cursor. Never change the global ShowCursor count.
    SetCursor(hide?nullptr:LoadCursorW(nullptr,IDC_ARROW));
}
bool forwardViewerMouse(HWND window,UINT message,WPARAM wp,LPARAM lp) {
    using namespace nova;using namespace nova::net;
    if(!desktopViewer || !viewerMouseMessage(message))return false;
    // View-only tiles also request selection, without implicitly granting control.
    if(swallowUnfocusedViewerMouse(message))return true;
    if(!viewerControlEnabled.load())return false;
    RECT client{};GetClientRect(window,&client);
    int x=GET_X_LPARAM(lp),y=GET_Y_LPARAM(lp);
    if(message==WM_MOUSEWHEEL){POINT point{x,y};ScreenToClient(window,&point);x=point.x;y=point.y;}
    auto event=viewerPointer.translate(message,x,y,message==WM_MOUSEWHEEL?GET_WHEEL_DELTA_WPARAM(wp):0,
        viewerSourceWidth.load(),viewerSourceHeight.load(),static_cast<UINT>(std::max<LONG>(0,client.right)),static_cast<UINT>(std::max<LONG>(0,client.bottom)));
    if(!event)return true;
    auto action=event->at("a").get<std::string>();
    if(action=="down")SetCapture(window);
    queueViewerInput(std::move(*event));
    if(action=="up" && !viewerPointer.held())ReleaseCapture();
    return true;
}
LRESULT CALLBACK procedure(HWND window,UINT message,WPARAM wp,LPARAM lp) {
#ifdef NOVA_WIN7
    if(desktopViewer && message==WM_PAINT){nova::win7::Display::repaint(window);return 0;}
    if(desktopViewer && message==WM_SIZE)InvalidateRect(window,nullptr,FALSE);
#endif
    using namespace nova;using namespace nova::net;
    if(desktopViewer && (!viewerControlEnabled.load() || !viewerFocused.load()))clearViewerPointer(window);
    if(message==ViewerFocusLostMessage){if(desktopViewer)clearViewerPointer(window);return 0;}
    if(message==WM_MOUSEACTIVATE && desktopViewer){
        // A user click after using the separate chat dock must activate the WPF
        // root again, while the native child must not take keyboard focus.
        HWND root=GetAncestor(window,GA_ROOT);if(root && IsWindowVisible(root))SetForegroundWindow(root);
        return MA_NOACTIVATE;
    }
    if(message==WM_SETCURSOR && desktopViewer && LOWORD(lp)==HTCLIENT){
        POINT point{};if(GetCursorPos(&point) && ScreenToClient(window,&point)){setVideoCursor(window,point);return TRUE;}
    }
    // WM_SETCURSOR is not delivered normally while our button has capture.
    // Restore the arrow when dragging outside the video until button-up.
    if(desktopViewer && message==WM_MOUSEMOVE && GetCapture()==window)setVideoCursor(window,{GET_X_LPARAM(lp),GET_Y_LPARAM(lp)});
    if(desktopViewer && forwardViewerMouse(window,message,wp,lp))return 0;
    if(message==WM_CAPTURECHANGED && viewerPointer.held()) {
        viewerPointer.reset();queueViewerInput(Json{{"t","release"}});
    }
    if(message==WM_APP+1){auto title=diagnosticTitle.consume();SetWindowTextW(window,title.c_str());return 0;}
    if(message==WM_APP+2){std::lock_guard lock(ui.mutex);ui.displayedSession=ui.pendingSession;
        auto text=wide("View-only request from "+ui.pendingViewer+" | Session "+ui.pendingSession);
        SetWindowTextW(GetDlgItem(window,102),text.c_str());
        for(int id:{100,101,102})ShowWindow(GetDlgItem(window,id),ui.pendingSession.empty()?SW_HIDE:SW_SHOW);
        EnableWindow(GetDlgItem(window,100),!ui.pendingSession.empty());EnableWindow(GetDlgItem(window,101),!ui.pendingSession.empty());return 0;}
    if(message==WM_APP+3){
        // A new host cursor shape arrived; apply it now instead of waiting for
        // the next WM_SETCURSOR.
        POINT point{};if(desktopViewer && viewerLocalCursor.load() && GetCursorPos(&point)
            && WindowFromPoint(point)==window && ScreenToClient(window,&point))setVideoCursor(window,point);
        return 0;
    }
    if(message==WM_COMMAND && (LOWORD(wp)==100 || LOWORD(wp)==101)) {
        std::lock_guard lock(ui.mutex);
        if(!ui.displayedSession.empty() && IsWindowEnabled(GetDlgItem(window,100))) {
            if(!ui.decisions.push({ui.displayedSession,LOWORD(wp)==100}))stopped=true;
            EnableWindow(GetDlgItem(window,100),FALSE);EnableWindow(GetDlgItem(window,101),FALSE);
        }return 0;
    }
    if(message==WM_CLOSE || (!desktopViewer && message==WM_KEYDOWN && wp==VK_ESCAPE)){windowStopReason=message==WM_CLOSE?121:122;stopped=true;return 0;}
    if(message==WM_DESTROY){if(!destroyingAfterWorker)windowStopReason=123;stopped=true;PostQuitMessage(0);return 0;}
    return DefWindowProcW(window,message,wp,lp);
}
}
int wmain(int argc,wchar_t** argv) {
    // DPI awareness is set by the embedded manifest, before the owner HWND
    // is inspected and before any IPC or media threads are started.
    std::cout<<std::unitbuf;
    // Prevent Windows Error Reporting modal dialogs from turning a native crash into an endless test hang.
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX);
    try {
        // The profile owns the frame rate so "low-latency" really runs at 60 fps.
        // An explicit --profile or --fps still wins; the resolved value is applied
        // again once the display geometry is known.
        nova::Options options;options.profile=L"low-latency";
        options.fps=nova::profileSpec(nova::parseProfile(options.profile)).fps;
        options.result=L"artifacts/network/peer.csv";
        std::filesystem::path configPath;
        std::wstring pipeName;DWORD ownerPid=0;HWND parentWindow=nullptr;
        for(int i=1;i<argc;++i){std::wstring option=argv[i];auto value=[&](){if(++i>=argc)throw std::invalid_argument("Missing value");return argv[i];};
            if(option==L"--config")configPath=value();
            else if(option==L"--desktop-pipe")pipeName=value();
            else if(option==L"--owner-pid")ownerPid=std::stoul(value());
            else if(option==L"--parent-window")parentWindow=reinterpret_cast<HWND>(std::stoull(value()));
            else if(option==L"--allow-software")options.allowSoftware=true;
            else if(option==L"--software-decoder")options.softwareDecoder=true;
            else if(option==L"--seconds")options.seconds=static_cast<UINT>(std::stoul(value()));
            else if(option==L"--listen-seconds")options.listenSeconds=static_cast<UINT>(std::stoul(value()));
            else if(option==L"--csv")options.result=value();
            else if(option==L"--width"){options.width=static_cast<UINT>(std::stoul(value()));options.widthExplicit=true;}
            else if(option==L"--height"){options.height=static_cast<UINT>(std::stoul(value()));options.heightExplicit=true;}
            else if(option==L"--profile")options.profile=value();
            else if(option==L"--bitrate"){options.bitrate=static_cast<UINT>(std::stoul(value()));options.bitrateExplicit=true;}
            else throw std::invalid_argument("Usage: 3TViewer.Network --config device.json [--allow-software] [--seconds 30] [--listen-seconds 604800] [--csv path]");
        }
        nova::validate(options, pipeName.empty() ? 3600 : 18000);
        std::unique_ptr<nova::net::DesktopPipe> bridge;nova::net::Json config;
        if(!pipeName.empty()){
            if(!configPath.empty() || !ownerPid || !parentWindow)throw std::runtime_error("Exclusive desktop owner configuration required");
            // A background tab can hide its surface; the owning application must remain visible.
            HWND ownerWindow=GetAncestor(parentWindow,GA_ROOT);DWORD windowPid=0,rootPid=0;GetWindowThreadProcessId(parentWindow,&windowPid);GetWindowThreadProcessId(ownerWindow,&rootPid);
            if(windowPid!=ownerPid || rootPid!=ownerPid || !IsWindowVisible(ownerWindow))throw std::runtime_error("Visible desktop owner required");
            bridge=std::make_unique<nova::net::DesktopPipe>(pipeName,ownerPid,stopped);config=bridge->initialize();nova::net::audioOwnerPid=ownerPid;
#ifdef NOVA_WIN7
            nova::net::Signaling::bindOwner(pipeName,ownerPid);
#endif
            nova::net::desktopEvent=[&](nova::net::Json event){bridge->publish(std::move(event));};
        }else{if(configPath.empty())throw std::invalid_argument("Device configuration required");std::ifstream input(configPath);input>>config;}
        if(config.at("role")!="host" && config.at("role")!="viewer")throw std::runtime_error("Invalid device role");
        WNDCLASSW cls{};cls.hInstance=GetModuleHandleW(nullptr);cls.lpfnWndProc=procedure;cls.lpszClassName=L"ThreeTViewNetworkVideo";cls.hCursor=LoadCursorW(nullptr,IDC_ARROW);cls.hbrBackground=static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH));
        nova::check(RegisterClassW(&cls)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Network RegisterClass");
        auto title=nova::net::wide("3TViewer "+config.at("role").get<std::string>()+" | VIEW ONLY | Waiting for authorization | Esc: disconnect");
        RECT bounds{};if(parentWindow)GetClientRect(parentWindow,&bounds);
        const bool embedded=parentWindow!=nullptr,host=config.at("role")=="host";
        desktopViewer=embedded && !host;
        if(desktopViewer)nova::net::setViewerFocused(false);
        HWND window=CreateWindowExW(0,cls.lpszClassName,title.c_str(),embedded?(WS_CHILD|WS_VISIBLE|WS_CLIPSIBLINGS):WS_OVERLAPPEDWINDOW,
            embedded?0:CW_USEDEFAULT,embedded?0:CW_USEDEFAULT,embedded?(host?1:std::max<LONG>(1,bounds.right)):1000,embedded?(host?1:std::max<LONG>(1,bounds.bottom)):620,parentWindow,nullptr,cls.hInstance,nullptr);
        if(!window)throw std::runtime_error("Network window creation failed");
        if(desktopViewer)SetClassLongPtrW(window,GCLP_HCURSOR,0); // WM_SETCURSOR owns the viewport cursor.
        if(!bridge){CreateWindowW(L"BUTTON",L"Approve view-only",WS_CHILD|BS_PUSHBUTTON,20,60,180,40,window,reinterpret_cast<HMENU>(100),cls.hInstance,nullptr);
        CreateWindowW(L"BUTTON",L"Decline",WS_CHILD|BS_PUSHBUTTON,220,60,120,40,window,reinterpret_cast<HMENU>(101),cls.hInstance,nullptr);
        CreateWindowW(L"STATIC",L"",WS_CHILD,20,15,940,35,window,reinterpret_cast<HMENU>(102),cls.hInstance,nullptr);}
        ShowWindow(window,SW_SHOW);ShowWindow(window,SW_SHOWNORMAL);
        if(!IsWindowVisible(embedded?GetAncestor(window,GA_ROOT):window))throw std::runtime_error("Visible session indicator required");
        if(bridge){bridge->start(window);bridge->publish({{"type","ready"},{"role",config.at("role")}});}
        std::atomic_bool finished=false;std::exception_ptr failure;nova::net::Json failureEvent;
        std::thread worker([&]{nova::net::nameThread(L"network-worker");try{nova::net::runNetwork(window,config,options,stopped);}catch(const nova::Cancelled&){}catch(...){failure=std::current_exception();failureEvent=nova::net::desktopFailureEvent(failure,nova::net::lastFailureStage);failureEvent["role"]=host?"host":"viewer";}finished=true;PostMessageW(window,WM_APP,0,0);});
        nova::net::nameThread(L"win32-message-loop");
        MSG message{};while(!finished){if(GetMessageW(&message,nullptr,0,0)<=0){stopped=true;break;}TranslateMessage(&message);DispatchMessageW(&message);}
        stopped=true;worker.join();destroyingAfterWorker=true;DestroyWindow(window);if(bridge){if(failure)bridge->publish(std::move(failureEvent));bridge->publish({{"type","ended"},{"failed",failure!=nullptr}});bridge->flush();}nova::net::desktopEvent={};if(failure)std::rethrow_exception(failure);if(bridge && bridge->failureReason())return bridge->failureReason();if(bridge && windowStopReason)return windowStopReason;return 0;
    }catch(const nova::Error& e){nova::logHr(e.what(),e.hr);return 2;}
    catch(const std::exception& e){std::cerr<<"NETWORK FAILED: "<<e.what()<<'\n';return 2;}
}
