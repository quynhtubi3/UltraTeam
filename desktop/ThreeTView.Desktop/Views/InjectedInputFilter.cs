using System.Runtime.InteropServices;
namespace ThreeTView.Desktop.Views;
// The raw-key viewer rejects only synthetic input carrying OUR marker to prevent
// loopback feedback in same-machine sessions. Local IME output (Unikey/TSF) is
// unmarked and must reach the window so committed text can be forwarded. The
// marker is an echo guard, never an authorization token.
public sealed class InjectedInputFilter:IDisposable {
    private const int KeyboardHookId=13,MouseHookId=14;
    private const uint KeyboardInjected=0x10,MouseInjected=0x1;
    public const nuint RemoteInputMarker=0x33545649;
    public static bool RejectInjected(bool injected,nuint marker)=>injected && marker==RemoteInputMarker;
    private delegate nint HookProcedure(int code,nint wParam,nint lParam);
    [StructLayout(LayoutKind.Sequential)] private struct Point{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInfo{public uint VirtualKey,ScanCode,Flags,Time;public nuint Extra;}
    [StructLayout(LayoutKind.Sequential)] private struct MouseInfo{public Point Cursor;public uint MouseData,Flags,Time;public nuint Extra;}
    [DllImport("user32.dll",SetLastError=true)] private static extern nint SetWindowsHookExW(int id,HookProcedure procedure,nint module,uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook,int code,nint wParam,nint lParam);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent,nint child);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    private readonly nint window;private readonly HookProcedure keyboardProcedure,mouseProcedure;private nint keyboard,mouse;
    public bool IsInstalled=>keyboard!=0 && mouse!=0;
    private readonly Action<int,int,bool>? captionGesture;
    public InjectedInputFilter(nint window,Action<int,int,bool>? captionGesture=null) {
        this.captionGesture=captionGesture;
        this.window=window;keyboardProcedure=KeyboardFilter;mouseProcedure=MouseFilter;var module=GetModuleHandleW(null);
        keyboard=SetWindowsHookExW(KeyboardHookId,keyboardProcedure,module,0);mouse=SetWindowsHookExW(MouseHookId,mouseProcedure,module,0);
        if(keyboard==0 || mouse==0)Dispose();
    }
    private nint KeyboardFilter(int code,nint wParam,nint lParam) {
        if(code>=0 && GetForegroundWindow()==window){var info=Marshal.PtrToStructure<KeyboardInfo>(lParam);if(RejectInjected((info.Flags&KeyboardInjected)!=0,info.Extra))return 1;}
        return CallNextHookEx(keyboard,code,wParam,lParam);
    }
    private nint MouseFilter(int code,nint wParam,nint lParam) {
        if(code>=0) {
            var info=Marshal.PtrToStructure<MouseInfo>(lParam);
            if(RejectInjected((info.Flags&MouseInjected)!=0,info.Extra)) {
                var target=WindowFromPoint(info.Cursor);
                if(target==window || (target!=0 && IsChild(window,target))){
                    if(target==window && (wParam==0x201 || wParam==0x202)){
                        try{captionGesture?.Invoke(info.Cursor.X,info.Cursor.Y,wParam==0x201);}
                        catch(InvalidOperationException){ /* Window detached during hit testing. */ }
                    }
                    return 1;
                }
            }
        }
        return CallNextHookEx(mouse,code,wParam,lParam);
    }
    // Camera windows only need the source flag. Never consume, replay or store mouse events.
    internal sealed class CameraPointer:IDisposable {
        readonly HookProcedure callback;
        readonly Action<bool,int,int> change;
        nint handle;
        bool remote;
        public CameraPointer(Action<bool,int,int> change){
            this.change=change;callback=Observe;
            handle=SetWindowsHookExW(MouseHookId,callback,GetModuleHandleW(null),0);
        }
        nint Observe(int code,nint message,nint data){
            if(code>=0){
                var info=Marshal.PtrToStructure<MouseInfo>(data);
                var next=RejectInjected((info.Flags&MouseInjected)!=0,info.Extra);
                if(next||remote){remote=next;change(next,info.Cursor.X,info.Cursor.Y);}
            }
            return CallNextHookEx(handle,code,message,data);
        }
        public void Dispose(){if(handle!=0){UnhookWindowsHookEx(handle);handle=0;}}
    }
    public void Dispose(){if(keyboard!=0){UnhookWindowsHookEx(keyboard);keyboard=0;}if(mouse!=0){UnhookWindowsHookEx(mouse);mouse=0;}}
}
