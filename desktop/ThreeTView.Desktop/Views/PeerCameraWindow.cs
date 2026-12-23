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
    internal PeerCameraWindow(string peer){
        Title="3TViewer • Camera";
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowActivated=false;
        Topmost=true;ShowInTaskbar=false;Width=320;Height=216;
        Left=SystemParameters.WorkArea.Right-Width-18;Top=SystemParameters.WorkArea.Top+18;
        Background=new SolidColorBrush(Color.FromRgb(18,40,61));
        var layout=new DockPanel();
        var top=new DockPanel{Height=36,Background=Brushes.White};
        var stop=new Button{Content="Tắt camera",FontSize=12,Padding=new Thickness(9,2,9,2),Margin=new Thickness(4),
            Background=new SolidColorBrush(Color.FromRgb(255,235,237)),Foreground=Brushes.Firebrick};
        stop.Click+=(_,_)=>Close();
        DockPanel.SetDock(stop,Dock.Right);top.Children.Add(stop);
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
        Show();return Protected;
    }
    internal void Pause(){video.Source=null;hint.Visibility=Visibility.Visible;Hide();}
    internal void Display(byte[] jpeg){
        if(!Protected||jpeg.Length>10000||jpeg.Length<4||jpeg[0]!=255||jpeg[1]!=216)return;
        using var bytes=new MemoryStream(jpeg,false);
        var decoder=new JpegBitmapDecoder(bytes,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
        if(decoder.Frames.Count!=1)return;
        var frame=decoder.Frames[0];
        if(frame.PixelWidth!=320||frame.PixelHeight!=180)return;
        var bitmap=new WriteableBitmap(frame);bitmap.Freeze();
        video.Source=bitmap;hint.Visibility=Visibility.Collapsed;
    }
}
