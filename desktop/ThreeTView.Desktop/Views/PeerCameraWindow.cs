using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ThreeTView.Desktop.Views;

// The only image source in this window is a frame from the authenticated peer.
internal sealed class PeerCameraWindow:Window
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(nint hwnd,uint affinity);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(nint hwnd,out uint affinity);
    const uint Exclude=0x11;
    readonly Image video=new(){Stretch=Stretch.Uniform};
    readonly TextBlock hint=new(){Text="Đang kết nối camera…",Foreground=Brushes.White,
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    nint handle;
    internal bool Protected=>handle!=0&&GetWindowDisplayAffinity(handle,out var affinity)&&affinity==Exclude;
    [StructLayout(LayoutKind.Sequential)] struct BoundsPx { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h,out BoundsPx bounds);
    [DllImport("user32.dll")] static extern int SetWindowRgn(nint h,nint region,bool redraw);
    [DllImport("gdi32.dll")] static extern nint CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll")] static extern int CombineRgn(nint dest,nint source,nint cut,int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    bool cutout;
    // Layered WPF windows cannot reliably use WDA_EXCLUDEFROMCAPTURE.
    // Exclude only the current remote pointer location from this HWND's hit area.
    internal void RoutePointer(bool remote,int x,int y){
        if(!remote||!GetWindowRect(handle,out var rect)||x<rect.Left||x>=rect.Right||y<rect.Top||y>=rect.Bottom){
            if(cutout&&SetWindowRgn(handle,0,true)!=0)cutout=false;
            return;
        }
        x-=rect.Left;y-=rect.Top;
        var full=CreateRectRgn(0,0,rect.Right-rect.Left,rect.Bottom-rect.Top);
        var point=CreateRectRgn(x-1,y-1,x+2,y+2);
        try{
            if(full!=0&&point!=0&&CombineRgn(full,full,point,4)!=0&&SetWindowRgn(handle,full,true)!=0){
                full=0;cutout=true; // Windows owns the applied region.
            }
        }finally{if(point!=0)DeleteObject(point);if(full!=0)DeleteObject(full);}
    }
    InjectedInputFilter.CameraPointer? pointer;
    static readonly List<PeerCameraWindow> tiles=[];
    static void Tile(){
        var area=SystemParameters.WorkArea;
        const double gap=6;
        int columns=Math.Max(1,(int)((area.Width+gap)/(320+gap)));
        int rows=Math.Max(1,(int)((area.Height+gap)/(216+gap)));
        int i=0;
        foreach(var w in tiles.Where(w=>w.WindowState==WindowState.Normal)){
            int slot=i++%(columns*rows);
            w.Left=area.Left+slot%columns*(320+gap);
            w.Top=area.Top+slot/columns*(216+gap);
        }
    }
    internal PeerCameraWindow(string peer){
        Title="3TViewer • Camera";
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowActivated=false;
        Topmost=true;ShowInTaskbar=true;Width=320;Height=216;
        WindowStartupLocation=WindowStartupLocation.Manual;
        SourceInitialized+=(_,_)=>{tiles.Add(this);Tile();};
        StateChanged+=(_,_)=>Tile();
        Closed+=(_,_)=>{tiles.Remove(this);Tile();};
        Background=new SolidColorBrush(Color.FromRgb(18,40,61));
        var layout=new DockPanel();
        var top=new DockPanel{Height=36,Background=Brushes.White};
        var minimize=new Button{
            Template=(ControlTemplate)FindResource("CameraMinimize"),
            Width=26,Height=26,Margin=new Thickness(5),Focusable=false,
            FocusVisualStyle=null,BorderThickness=new Thickness(0)
        };
        System.Windows.Automation.AutomationProperties.SetName(minimize,"Thu nhỏ");
        minimize.Click+=(_,_)=>WindowState=WindowState.Minimized;
        DockPanel.SetDock(minimize,Dock.Right);top.Children.Add(minimize);
        var name=new TextBlock{Text="●  "+peer,FontSize=13,FontWeight=FontWeights.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,4,0),TextTrimming=TextTrimming.CharacterEllipsis,
            Foreground=new SolidColorBrush(Color.FromRgb(6,113,107))};
        top.Children.Add(name);top.MouseLeftButtonDown+=(_,e)=>{if(e.LeftButton==System.Windows.Input.MouseButtonState.Pressed)DragMove();};
        DockPanel.SetDock(top,Dock.Top);layout.Children.Add(top);
        var stage=new Grid();stage.Children.Add(video);stage.Children.Add(hint);layout.Children.Add(stage);Content=layout;
    }
    internal bool OpenProtected(){
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,19041))return false;
        handle=new WindowInteropHelper(this).EnsureHandle();
        if(!SetWindowDisplayAffinity(handle,Exclude)||!Protected)return false;
        pointer=new InjectedInputFilter.CameraPointer(RoutePointer);
        Closed+=(_,_)=>{pointer?.Dispose();pointer=null;};
        return Protected;
    }
    internal void Pause(){video.Source=null;hint.Visibility=Visibility.Visible;Hide();}
    internal void Display(byte[] jpeg){
        if(jpeg.AsSpan().SequenceEqual("3TV:no-camera"u8)){
            Pause();
            return;
        }
        if(!Protected||jpeg.Length>10000||jpeg.Length<4||jpeg[0]!=255||jpeg[1]!=216)return;
        using var bytes=new MemoryStream(jpeg,false);
        var decoder=new JpegBitmapDecoder(bytes,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
        if(decoder.Frames.Count!=1)return;
        var frame=decoder.Frames[0];
        if(frame.PixelWidth!=320||frame.PixelHeight!=180)return;
        var bitmap=new WriteableBitmap(frame);bitmap.Freeze();
        video.Source=bitmap;hint.Visibility=Visibility.Collapsed;
        if(WindowState!=WindowState.Minimized&&!IsVisible){Show();if(!Protected)Close();}
    }
}