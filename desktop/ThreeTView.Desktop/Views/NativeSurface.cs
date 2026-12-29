using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
namespace ThreeTView.Desktop.Views;
public sealed class NativeSurface:HwndHost {
    internal event Action<string[]>? FilesDropped;
    private SurfaceFileDrop? dropTarget;
    private void EnableDrop(){
        var target=new SurfaceFileDrop(paths=>FilesDropped?.Invoke(paths));
        if(SurfaceFileDrop.RegisterDragDrop(HandleValue,target)==0)dropTarget=target;
        // Keep shell HDROP available alongside OLE for legacy drag sources.
        DragAcceptFiles(HandleValue,true);
    }
    [DllImport("shell32.dll")] private static extern void DragAcceptFiles(nint window,bool accept);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern uint DragQueryFileW(nint drop,uint index,System.Text.StringBuilder? path,uint length);
    [DllImport("shell32.dll")] private static extern void DragFinish(nint drop);
    private void ReceiveDrop(nint drop){
        try{
            var paths=ReadShellDrop(drop);
            if(paths==null){
                Dispatcher.BeginInvoke(new Action(()=>ViewerDialog.Show(DirectFiles.Invalid,"3TViewer")));return;
            }
            FilesDropped?.Invoke(paths);
        }finally{DragFinish(drop);}
    }
    internal static string[]? ReadShellDrop(nint drop){
            var count=DragQueryFileW(drop,uint.MaxValue,null,0);
            if(count==0 || count>ViewModels.FileTransferViewModel.MaximumQueuedFiles)return null;
            var paths=new List<string>();
            for(uint i=0;i<count;i++){
                uint size=DragQueryFileW(drop,i,null,0);
                if(size==0 || size>32767)return null;
                var path=new System.Text.StringBuilder((int)size+1);
                if(DragQueryFileW(drop,i,path,size+1)!=size)return null;
                paths.Add(path.ToString());
            }
            return paths.ToArray();
    }
    public nint HandleValue {get;private set;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern nint CreateWindowExW(uint ex,string cls,string text,uint style,int x,int y,int width,int height,nint parent,nint menu,nint instance,nint data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern nint FindWindowExW(nint parent,nint after,string cls,string? title);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window,int command);
    private const int SwHide=0,SwShowNoActivate=8;
    // The native child renders above every WPF visual in this window, so an
    // in-window overlay can only be reached after the child HWND is hidden.
    public void SetNativeVisible(bool visible){if(HandleValue!=0)ShowWindow(HandleValue,visible?SwShowNoActivate:SwHide);}
    [StructLayout(LayoutKind.Sequential)] private struct Bounds {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window,out Bounds bounds);
    private HwndSource? loading;
    private string? waitingText;
    private bool animate;
    private readonly TextBlock loadingLabel=new(){Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    private readonly ProgressBar progress=new(){Height=3,Margin=new Thickness(0,8,0,0)};
    public NativeSurface(){IsVisibleChanged+=(_,_)=>progress.IsIndeterminate=IsVisible && animate && loading!=null;}
    public void SetWaiting(string? status,bool pending=true){
        animate=pending;
        waitingText=status;
        if(status is null){ClearLoading();return;}
        loadingLabel.Text=status;
        progress.Visibility=pending?Visibility.Visible:Visibility.Collapsed;
        progress.IsIndeterminate=IsVisible && pending && loading!=null;
        if(HandleValue==0)return;
        if(loading!=null){PositionLoading();return;}
        // A small sibling HWND can appear above native video without hiding the
        // render target while the decoder prepares its first presentation.
        var panel=new StackPanel{Margin=new Thickness(12,6,12,6),VerticalAlignment=VerticalAlignment.Center};
        panel.Children.Add(loadingLabel);panel.Children.Add(progress);
        loading=new HwndSource(new HwndSourceParameters("3TViewer loading"){
            ParentWindow=HandleValue,WindowStyle=0x54000000,ExtendedWindowStyle=0x08000000,Width=1,Height=1
        });
        loading.RootVisual=new Border{Background=new SolidColorBrush(Color.FromRgb(26,37,54)),CornerRadius=new CornerRadius(8),Child=panel};
        progress.IsIndeterminate=IsVisible && pending;
        PositionLoading();
    }
    private void PositionLoading(){
        if(loading==null || !GetClientRect(HandleValue,out var area))return;
        var dpi=VisualTreeHelper.GetDpi(this);
        int w=Math.Min(area.Right,(int)(360*dpi.DpiScaleX));
        ((FrameworkElement)loading.RootVisual).Measure(new Size(Math.Max(1,w/dpi.DpiScaleX),double.PositiveInfinity));
        int h=Math.Min(area.Bottom,(int)Math.Ceiling(((FrameworkElement)loading.RootVisual).DesiredSize.Height*dpi.DpiScaleY));
        SetWindowPos(loading.Handle,0,(area.Right-w)/2,(area.Bottom-h)/2,w,h,0x10);
    }
    [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd,nint region,bool redraw);
    private bool rounded;
    private (int Width,int Height,int Diameter) lastRegion;
    public void SetRounded(bool value){rounded=value;UpdateRegion();}
    private void UpdateRegion(){
        if(HandleValue==0 || !GetClientRect(HandleValue,out var rect))return;
        int diameter=rounded?(int)Math.Round(12*VisualTreeHelper.GetDpi(this).DpiScaleX):0;
        var next=(rect.Right,rect.Bottom,diameter);
        if(lastRegion==next)return;
        nint region=rounded?CreateRoundRectRgn(0,0,rect.Right+1,rect.Bottom+1,diameter,diameter):0;
        if(rounded && region==0)return;
        if(SetWindowRgn(HandleValue,region,true)!=0)lastRegion=next;
        else if(region!=0)DeleteObject(region);
    }
    private void ClearLoading(){
        if(loading==null)return;
        progress.IsIndeterminate=false;
        ((StackPanel)((Border)loading.RootVisual).Child).Children.Clear();
        loading.Dispose();loading=null;
    }
    // A queued WPF HWND move can arrive after the tab has been restored.
    // Recheck before the next input pass, using current layout rather than saved fullscreen bounds.
    private bool positionPending, synchronizing;
    private void CheckPositionAfterLayout(){
        if(positionPending || synchronizing || !IsLoaded || !IsVisible)return;
        positionPending=true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
            positionPending=false;
            if(IsLoaded && Window.GetWindow(this) is {WindowState:not WindowState.Minimized})
                SyncToLayout();
        }));
    }
    protected override nint WndProc(nint hwnd,int msg,nint wp,nint lp,ref bool handled){
        // A deferred SWP_SHOWWINDOW from fullscreen must not revive a hidden tab.
        if(msg==0x46 && lp!=0 && Visibility!=Visibility.Visible){
            const int show=0x40,hide=0x80;
            int offset=2*IntPtr.Size+4*sizeof(int); // WINDOWPOS.flags
            int flags=Marshal.ReadInt32(lp,offset);
            if((flags & show)!=0)Marshal.WriteInt32(lp,offset,(flags & ~show)|hide);
        }
        if(msg==0x47)CheckPositionAfterLayout(); // WM_WINDOWPOSCHANGED
        if(msg==0x233 && wp!=0){handled=true;ReceiveDrop(wp);return 0;}
        // WM_PARENTNOTIFY / WM_CREATE: restore the card above a newly attached engine.
        if(msg==0x210 && (wp.ToInt64()&0xffff)==1 && loading!=null)Dispatcher.BeginInvoke(new Action(PositionLoading));
        return base.WndProc(hwnd,msg,wp,lp,ref handled);
    }
    [DllImport("user32.dll",SetLastError=true)] private static extern nint SetParent(nint child,nint parent);
    private nint pendingHandle;
    // The engine requires a visible application owner even during authentication.
    // Keep its parent HWND stable. Only the empty wrapper moves, before video starts.
    internal nint Prepare(nint owner){
        if(owner==0 || !IsWindowVisible(owner) || pendingHandle!=0 || HandleValue!=0)
            throw new InvalidOperationException("Không tìm thấy cửa sổ kết nối.");
        pendingHandle=CreateWindowExW(0,"STATIC","",0x42000004,0,0,1,1,owner,0,0,0);
        if(pendingHandle==0)throw new InvalidOperationException("Không tạo được vùng hiển thị native.");
        return pendingHandle;
    }
    internal void CancelPreparation(){
        if(pendingHandle!=0){DestroyWindow(pendingHandle);pendingHandle=0;}
    }
    protected override HandleRef BuildWindowCore(HandleRef parent){
        if(pendingHandle!=0){
            if(SetParent(pendingHandle,parent.Handle)==0)
                throw new InvalidOperationException("Không thể gắn màn hình điều khiển.");
            HandleValue=pendingHandle;
            pendingHandle=0;
        }else HandleValue=CreateWindowExW(0,"STATIC","",0x52000004,0,0,1,1,parent.Handle,0,0,0);
        if(HandleValue==0)throw new InvalidOperationException("Không tạo được vùng hiển thị native.");
        EnableDrop();SetWaiting(waitingText,animate);return new(this,HandleValue);
    }
    protected override void DestroyWindowCore(HandleRef handle){ClearLoading();
        if(dropTarget!=null){SurfaceFileDrop.RevokeDragDrop(handle.Handle);dropTarget=null;}
        DragAcceptFiles(handle.Handle,false);
        DestroyWindow(handle.Handle);HandleValue=0;}
    // The hidden tab can still have its previous fullscreen HWND bounds after WPF
    // restores chrome. Reconcile physical coordinates after the final layout pass.
    [DllImport("user32.dll")] private static extern nint GetParent(nint window);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window,ref NativePoint point);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint{public int X,Y;}
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window,out Bounds bounds);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    internal void SyncToLayout(){
        if(HandleValue==0 || !IsLoaded)return;
        if(!IsVisible){SetNativeVisible(false);return;}
        if(ActualWidth<=0 || ActualHeight<=0 || PresentationSource.FromVisual(this)==null)return;
        var from=PointToScreen(new Point());
        var to=PointToScreen(new Point(ActualWidth,ActualHeight));
        var origin=new NativePoint{X=(int)Math.Round(from.X),Y=(int)Math.Round(from.Y)};
        int left=origin.X,top=origin.Y;
        int width=(int)Math.Round(to.X)-origin.X,height=(int)Math.Round(to.Y)-origin.Y;
        if(width<=0 || height<=0 || !ScreenToClient(GetParent(HandleValue),ref origin))return;
        synchronizing=true;
        try{
            if(!GetWindowRect(HandleValue,out var current) || current.Left!=left || current.Top!=top ||
               current.Right-left!=width || current.Bottom-top!=height || !IsWindowVisible(HandleValue))
                SetWindowPos(HandleValue,0,origin.X,origin.Y,width,height,0x54); // show without restoring stale placement
            ResizeVideo();
        }finally{synchronizing=false;}
    }
    protected override void OnWindowPositionChanged(Rect bounds){base.OnWindowPositionChanged(bounds);ResizeVideo();}
    private void ResizeVideo(){UpdateRegion();var child=FindWindowExW(HandleValue,0,"ThreeTViewNetworkVideo",null);if(child!=0 && GetClientRect(HandleValue,out var actual))SetWindowPos(child,0,0,0,Math.Max(1,actual.Right),Math.Max(1,actual.Bottom),0x14);PositionLoading();}
}
