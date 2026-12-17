#include "pipeline.h"
#include "profiles.h"
namespace {
std::atomic_bool stopped=false;
LRESULT CALLBACK windowProc(HWND w,UINT msg,WPARAM wp,LPARAM lp) {
    if(msg==WM_APP+1) { auto title=nova::diagnosticTitle.consume(); SetWindowTextW(w,title.c_str()); return 0; }
    if(msg==WM_CLOSE || (msg==WM_KEYDOWN && wp==VK_ESCAPE)) { stopped=true; return 0; }
    if(msg==WM_DESTROY) { stopped=true; PostQuitMessage(0); return 0; }
    if(msg==WM_ERASEBKGND) return 1;
    return DefWindowProcW(w,msg,wp,lp);
}
}
int wmain(int argc,wchar_t** argv) {
    std::cout << std::unitbuf; // Preserve the last completed stage in redirected logs if a driver hangs.
    try {
        nova::Options o;
        for(int i=1;i<argc;++i) {
            std::wstring arg=argv[i];
            auto value=[&]() -> const wchar_t* { if(++i>=argc) throw std::invalid_argument("Missing option value"); return argv[i]; };
            auto number=[&]() -> UINT { std::wstring s=value(); size_t pos=0; auto n=std::stoul(s,&pos); if(pos!=s.size() || s.front()==L'-') throw std::invalid_argument("Invalid number"); return static_cast<UINT>(n); };
            if(arg==L"--probe") o.probeOnly=true;
            else if(arg==L"--allow-software") o.allowSoftware=true;
            else if(arg==L"--verify-content") o.verifyContent=true;
            else if(arg==L"--software-decoder") o.softwareDecoder=true;
            else if(arg==L"--full-readback") o.fullReadback=true;
            else if(arg==L"--profile") { o.profile=value(); nova::parseProfile(o.profile); }
            else if(arg==L"--width") { o.width=number(); o.widthExplicit=true; }
            else if(arg==L"--height") { o.height=number(); o.heightExplicit=true; }
            else if(arg==L"--fps") { o.fps=number(); o.fpsExplicit=true; }
            else if(arg==L"--bitrate") { o.bitrate=number(); o.bitrateExplicit=true; }
            else if(arg==L"--seconds") o.seconds=number();
            else if(arg==L"--output") o.output=number();
            else if(arg==L"--csv") o.result=value();
            else if(arg==L"--help") {
                std::cout << "ThreeTView.MediaProbe [--profile balanced|low-latency|high-quality] [--probe] [--allow-software] [--software-decoder] [--verify-content] [--full-readback] [--width 1920 --height 1080 --fps 30 --bitrate 8000000 --seconds 15 --output 0 --csv artifacts/latest.csv]\n"
                    << "Visible local diagnostic capture only. Close/Esc stops capture. Hardware required unless explicitly permitted.\n"; return 0;
            } else throw std::invalid_argument("Unknown option");
        }
        nova::validate(o);
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        if(o.probeOnly) { nova::probe(o); return 0; }
        WNDCLASSW wc{}; wc.lpfnWndProc=windowProc; wc.hInstance=GetModuleHandleW(nullptr); wc.lpszClassName=L"ThreeTViewLocalMediaProof";
        wc.hCursor=LoadCursorW(nullptr,IDC_ARROW); nova::check(RegisterClassW(&wc)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"RegisterClass");
        HWND window=CreateWindowExW(0,wc.lpszClassName,L"3TView | LOCAL CAPTURE ACTIVE | Esc: stop",WS_OVERLAPPEDWINDOW,
            CW_USEDEFAULT,CW_USEDEFAULT,960,580,nullptr,nullptr,wc.hInstance,nullptr);
        if(!window) throw std::runtime_error("CreateWindow failed");
        ShowWindow(window,SW_SHOW);
        // A launcher may supply STARTF_USESHOWWINDOW/SW_HIDE. The first call respects that override;
        // explicitly show again before capture so this diagnostic cannot silently run without its indicator.
        ShowWindow(window,SW_SHOWNORMAL);
        if(!IsWindowVisible(window)) { DestroyWindow(window); throw std::runtime_error("Visible capture indicator unavailable"); }
        std::atomic_bool finished=false; std::exception_ptr failure;
        std::thread worker([&] { try {
            nova::RunBudget budget;
            for(UINT attempt=0;;++attempt) {
                nova::Options current=o;
                if(attempt) current.result=o.result.parent_path()/(o.result.stem().wstring()+L"-recovery-"+std::to_wstring(attempt)+L".csv");
                try { nova::runPipeline(window,current,stopped,budget); break; }
                catch(const nova::Error& e) {
                    const bool recoverable=e.hr==DXGI_ERROR_ACCESS_LOST || e.hr==DXGI_ERROR_DEVICE_REMOVED || e.hr==DXGI_ERROR_DEVICE_RESET;
                    if(!recoverable || attempt>=3 || stopped) throw;
                    nova::logHr("Rebuilding complete media generation after display/device loss",e.hr);
                    for(int wait=0;wait<20;++wait) { nova::cancellationPoint(stopped); std::this_thread::sleep_for(std::chrono::milliseconds(25)); }
                }
            }
        } catch(const nova::Cancelled&) { std::cout << "Local capture cancelled; resources released\n"; }
          catch(...) { failure=std::current_exception(); }
            finished=true; PostMessageW(window,WM_APP,0,0); });
        MSG msg{}; DWORD messageError=0;
        while(!finished) {
            const BOOL result=GetMessageW(&msg,nullptr,0,0);
            if(result<=0) { if(result==-1) messageError=GetLastError(); stopped=true; break; }
            TranslateMessage(&msg); DispatchMessageW(&msg);
        }
        stopped=true; worker.join(); DestroyWindow(window);
        if(messageError) nova::check(HRESULT_FROM_WIN32(messageError),"GetMessageW");
        if(failure) std::rethrow_exception(failure);
        return 0;
    } catch(const nova::Error& e) { nova::logHr(e.what(),e.hr); return 2; }
      catch(const std::exception& e) { std::cerr << "FAILED: " << e.what() << '\n'; return 2; }
}
