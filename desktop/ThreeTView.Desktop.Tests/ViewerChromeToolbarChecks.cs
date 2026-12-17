using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Real WPF chrome layout and child HWNDs; synthetic sessions, no engine/capture/input.
internal static class ViewerChromeToolbarChecks {
    public static void Run(string root){
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-chrome-toolbar-fixture"),Dispatcher.CurrentDispatcher);
        var first=new RemoteSession("12345678","Máy A",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var second=new RemoteSession("23456789","Máy B",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var third=new RemoteSession("34567890","DESKTOP-S4FTOBA · Văn phòng tầng 3",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var fourth=new RemoteSession("45678901","MAY-KE-TOAN-PHONG-HOP-CHI-NHANH",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var output=Path.Combine(root,"artifacts/desktop/viewer-chrome");Directory.CreateDirectory(output);
        var theme=App.IsLight;App.Theme(true,persist:false);
        model.Sessions.Add(first);model.Sessions.Add(second);model.SelectedSession=first;
        var viewer=new ViewerWindow(model);
        try{
            viewer.Show();viewer.Activate();Pump();
            var readyA=viewer.AddSessionAsync(first);var readyB=viewer.AddSessionAsync(second);Pump();
            Assert.True(readyA.IsCompletedSuccessfully);Assert.True(readyB.IsCompletedSuccessfully);
            var host=(Grid)viewer.FindName("SurfaceHost");
            var tabs=(ListBox)viewer.FindName("SessionTabs");tabs.UpdateLayout();
            var strip=(Border)viewer.FindName("TabStripHost");
            var right=strip.ActualWidth;
            foreach(var name in new[]{"CaptionClose","CaptionMaximize","CaptionMinimize"}){
                var button=(Button)viewer.FindName(name);
                var buttonOrigin=button.TranslatePoint(new Point(),strip);
                Assert.Equal(0d,buttonOrigin.Y,3);
                Assert.Equal(strip.ActualHeight,button.ActualHeight,3);
                Assert.Equal(right,buttonOrigin.X+button.ActualWidth,3);
                right=buttonOrigin.X;
            }
            Assert.Equal("RemoteSessions",AutomationProperties.GetAutomationId(tabs));
            Assert.Equal("AddRemoteSession",AutomationProperties.GetAutomationId((Button)viewer.FindName("AddTabButton")));
            var addButton=(Button)viewer.FindName("AddTabButton");
            var requests=0;
            model.AddRemoteSession=()=>requests++;
            addButton.Command.Execute(null);Pump();
            Assert.Equal(1,requests);
            Assert.Same(viewer,model.PendingViewerWindow);
            Assert.Equal(2,viewer.WindowSessions.Count);
            Assert.Empty(viewer.OwnedWindows.OfType<AddMachineWindow>());
            var folder=(Button)viewer.FindName("ScreenshotFolderButton");
            Assert.NotNull(viewer.Icon);
            var pulse=(Border)viewer.FindName("CapturePulse");
            Assert.False(pulse.IsHitTestVisible);
            Assert.Equal(0d,pulse.Opacity);
            viewer.ShowCaptureFeedback();
            PumpUntil(()=>pulse.Opacity>0);
            PumpUntil(()=>pulse.Opacity==0);
            Assert.Equal(0d,pulse.Opacity);
            Assert.Equal(Visibility.Visible,folder.Visibility);
            var options=(System.Windows.Controls.Primitives.ToggleButton)viewer.FindName("OptionsButton");
            Assert.True(options.IsVisible);Assert.False(options.Focusable);
            // Legacy actions remain reachable only through the closed menu.
            foreach(var id in new[]{"ToggleFullscreen","TakeScreenshot"})
                Assert.False(Buttons(viewer).Single(b=>AutomationProperties.GetAutomationId(b)==id).IsVisible,id+" is visible");
            var visible=VisibleButtons(viewer).ToArray();
            Assert.DoesNotContain(visible,b=>b.Content?.ToString() is "Chat (F1)" or "Toàn màn hình (F11)" or "Ngắt kết nối" or "Thu nhỏ");
            // The old session card's redundant status line is gone from the chrome.
            Assert.DoesNotContain(Visuals(viewer).OfType<TextBlock>().Where(t=>t.IsVisible),t=>t.Text.Contains("Host đã cấp quyền chuột/phím"));
            // Each tab carries exactly one close button and no padlock.
            foreach(var session in new[]{first,second}){
                var container=(ListBoxItem)tabs.ItemContainerGenerator.ContainerFromItem(session);
                Assert.NotNull(container);
                var visuals=Visuals(container).ToArray();
                var eye=Assert.Single(visuals.OfType<SessionEye>());
                Assert.Equal(15d,eye.ActualWidth);Assert.Equal(13d,eye.ActualHeight);
                Assert.Equal(session.PaneVisible && SystemParameters.ClientAreaAnimation,eye.HasAnimatedProperties);
                if(!session.PaneVisible)Assert.Equal(0d,eye.Opening);
                Assert.Single(visuals.OfType<Button>(),b=>AutomationProperties.GetAutomationId(b)=="CloseRemoteSession");
                Assert.DoesNotContain(visuals.OfType<Border>(),b=>AutomationProperties.GetAutomationId(b)=="ControlPermission");
            }
            Assert.InRange(tabs.ActualHeight,30,40); // compact strip, not the oversized card
            var menu=(System.Windows.Controls.Primitives.Popup)viewer.FindName("OptionsMenu");
            var before=host.ActualHeight;
            var handleA=readyA.Result;var handleB=readyB.Result;
            var surfaceA=host.Children.OfType<NativeSurface>().First(s=>s.HandleValue==handleA);
            options.IsChecked=true;Settle();Assert.True(menu.IsOpen);
            Assert.Null(viewer.FindName("LayoutSelector"));
            Assert.Equal(before,host.ActualHeight);
            options.IsChecked=false;Settle();Assert.False(menu.IsOpen);
            Assert.Equal(handleA,surfaceA.HandleValue);Assert.False(first.IsClosed);Assert.False(second.IsClosed);
            Capture(viewer,Path.Combine(output,"options-strip.png"));
            // Narrow window: long names stay safe and tabs scroll horizontally.
            viewer.Width=680;model.Sessions.Add(third);model.Sessions.Add(fourth);
            var readyC=viewer.AddSessionAsync(third);var readyD=viewer.AddSessionAsync(fourth);Pump();
            Assert.True(readyC.IsCompletedSuccessfully);Assert.True(readyD.IsCompletedSuccessfully);
            tabs.UpdateLayout();
            var lastTab=(ListBoxItem)tabs.ItemContainerGenerator.ContainerFromItem(fourth);
            Assert.NotNull(lastTab);Assert.True(lastTab.TranslatePoint(new Point(lastTab.ActualWidth,0),tabs).X>tabs.ActualWidth); // scrolls instead of overflowing
            Capture(viewer,Path.Combine(output,"tabs-narrow-overflow.png"));
            third.CloseAsync().GetAwaiter().GetResult();fourth.CloseAsync().GetAwaiter().GetResult();
            viewer.RemoveSession(third);viewer.RemoveSession(fourth);model.Sessions.Remove(third);model.Sessions.Remove(fourth);
            viewer.Width=1180;Settle();
            viewer.DisplayedSession=first;Pump();
            // Borderless maximize must stop at the monitor work area (taskbar
            // stays visible); F11 still covers the whole monitor.
            var hwnd=new System.Windows.Interop.WindowInteropHelper(viewer).Handle;
            var monitor=MonitorFromWindow(hwnd,2);var area=new NativeMonitorInfo{Size=(uint)Marshal.SizeOf<NativeMonitorInfo>()};
            Assert.True(GetMonitorInfoW(monitor,ref area));
            Rect ContentBounds()=>new(viewer.PointToScreen(new Point(0,0)),viewer.PointToScreen(new Point(viewer.ActualWidth,viewer.ActualHeight)));
            viewer.WindowState=WindowState.Maximized;Pump();
            var maximized=ContentBounds();
            Assert.True(maximized.Bottom<=area.Work.Bottom+1,$"Maximize covers taskbar: content bottom {maximized.Bottom}, work bottom {area.Work.Bottom}");
            Assert.True(maximized.Top>=area.Work.Top-1,$"Maximize above work area: {maximized.Top} < {area.Work.Top}");
            Assert.True(maximized.Left>=area.Work.Left-1);Assert.True(maximized.Right<=area.Work.Right+1);
            var source=PresentationSource.FromVisual(viewer);Assert.NotNull(source);
            void F11(bool down)=>viewer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source!,0,Key.F11){RoutedEvent=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent});
            F11(true);F11(false);Pump();
            var full=ContentBounds();
            Assert.False(((FrameworkElement)viewer.FindName("TabStripHost")).IsVisible);
            Assert.False(((FrameworkElement)viewer.FindName("MinimizedStrip")).IsVisible);
            var origin=surfaceA.PointToScreen(new Point(0,0));
            Assert.InRange(Math.Abs(origin.Y-area.Monitor.Top),0,1);
            Assert.True(full.Bottom>=area.Monitor.Bottom-1,$"F11 does not cover taskbar: content bottom {full.Bottom}, monitor bottom {area.Monitor.Bottom}");
            F11(true);F11(false);
            viewer.DisplayedSession=second;
            Assert.True(GetWindowRect(handleB,out var switched));
            Assert.True(IsWindowVisible(handleB) && !IsWindowVisible(handleA),"Wrong tab visible immediately after F11");
            Assert.InRange(Math.Abs(switched.Top-host.PointToScreen(new Point()).Y),0,1);
            Pump();
            Assert.Equal(WindowState.Maximized,viewer.WindowState);Assert.True(viewer.IsVisible);
            foreach(var target in new[]{second,first,second,first}){
                viewer.DisplayedSession=target;Settle();
                var shown=target==first?handleA:handleB;
                // Late native SHOW on the tab just hidden must never cover the toolbar.
                var hidden=target==first?handleB:handleA;
                Assert.True(SetWindowPos(hidden,0,0,0,800,450,0x50));
                Assert.False(IsWindowVisible(hidden),"Stale fullscreen surface overlaps selected tab");
                // Simulate a late fullscreen move after the normal layout has settled.
                Assert.True(SetWindowPos(shown,0,0,0,800,450,0x14));
                Settle();
                Assert.True(GetWindowRect(shown,out var bounds));
                Assert.True(IsWindowVisible(shown));
                Assert.False(IsWindowVisible(target==first?handleB:handleA));
                var start=host.PointToScreen(new Point());
                var end=host.PointToScreen(new Point(host.ActualWidth,host.ActualHeight));
                Assert.InRange(Math.Abs(start.Y-bounds.Top),0,1);
                Assert.InRange(Math.Abs(start.X-bounds.Left),0,1);
                Assert.InRange(Math.Abs(end.Y-bounds.Bottom),0,1);
                Assert.InRange(Math.Abs(end.X-bounds.Right),0,1);
            }
            // × closes only its own session; the other stays connected.
            viewer.CloseTabCommand.Execute(second);PumpUntil(()=>second.IsClosed);
            Assert.True(second.IsClosed);Assert.False(first.IsClosed);
            Assert.Equal(handleA,surfaceA.HandleValue);

        }finally{
            App.Theme(theme,persist:false);
            first.CloseAsync().GetAwaiter().GetResult();second.CloseAsync().GetAwaiter().GetResult();
            third.CloseAsync().GetAwaiter().GetResult();fourth.CloseAsync().GetAwaiter().GetResult();
            viewer.RemoveSession(first);viewer.RemoveSession(second);viewer.RemoveSession(third);viewer.RemoveSession(fourth);
            model.Sessions.Clear();model.SelectedSession=null;
            viewer.CloseFromEngine();Pump();model.DisposeAsync().GetAwaiter().GetResult();
        }
    }
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd,out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor,ref NativeMonitorInfo info);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] private struct NativeMonitorInfo{public uint Size;public NativeRect Monitor,Work;public uint Flags;}
    private static void Capture(Window window,string path){
        Pump();window.UpdateLayout();
        var content=(FrameworkElement)window.Content;
        var bitmap=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(path);encoder.Save(file);
    }
    private static void Settle(){var until=DateTime.UtcNow.AddMilliseconds(450);while(DateTime.UtcNow<until){Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Thread.Sleep(10);}}
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void PumpUntil(Func<bool> done){var until=DateTime.UtcNow.AddSeconds(5);while(!done()&&DateTime.UtcNow<until){Pump();Thread.Sleep(5);}Assert.True(done());Pump();}
    private static IEnumerable<Button> Buttons(DependencyObject root){
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()){
            if(child is Button button)yield return button;
            foreach(var nested in Buttons(child))yield return nested;
        }
    }
    private static IEnumerable<Button> VisibleButtons(DependencyObject root)=>Visuals(root).OfType<Button>().Where(b=>b.IsVisible);
    private static IEnumerable<DependencyObject> Visuals(DependencyObject root){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);yield return child;
            foreach(var nested in Visuals(child))yield return nested;
        }
    }
}
