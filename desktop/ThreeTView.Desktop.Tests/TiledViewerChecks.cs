using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Real WPF/HWND layout, synthetic sessions only. No capture, approval or input.
internal static class TiledViewerChecks {
    [DllImport("user32.dll")] private static extern nint GetParent(nint window);
    public static void Run(string root){
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-tiled-fixture"),Dispatcher.CurrentDispatcher);
        var sessions=Enumerable.Range(0,4).Select(i=>new RemoteSession((12345678+i).ToString(),"Máy "+(i+1)+" · fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None)).ToArray();
        foreach(var session in sessions)model.Sessions.Add(session);model.SelectedSession=sessions[0];
        var viewer=new ViewerWindow(model);viewer.Show();Pump();
        var ready=sessions.Select(viewer.AddSessionAsync).ToArray();Pump();
        var host=(Grid)viewer.FindName("SurfaceHost");var surfaces=host.Children.OfType<NativeSurface>().ToArray();var parents=surfaces.Select(s=>GetParent(s.HandleValue)).ToArray();
        var output=Path.Combine(root,"artifacts/desktop/tiled-view");Directory.CreateDirectory(output);
        try{
            Assert.All(ready,r=>Assert.True(r.IsCompletedSuccessfully));Assert.Equal(4,ready.Select(r=>r.Result).Distinct().Count());
            void Action(int index,int button){
                var panel=host.Children.OfType<StackPanel>().ElementAt(index);
                panel.Children.OfType<Button>().Where(b=>b.Visibility==Visibility.Visible && System.Windows.Automation.AutomationProperties.GetAutomationId(b)!="SwapSessionRoles").ElementAt(button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            }
            int Visible()=>surfaces.Count(surface=>surface.Visibility==Visibility.Visible);
            Assert.Equal(1,Visible());
            Assert.Null(viewer.FindName("SinglePaneRestore"));
            var topSwap=(Button)viewer.FindName("SingleRoleSwap");
            Assert.True(topSwap.IsVisible);Assert.False(topSwap.IsEnabled);Assert.Equal(1d,topSwap.Opacity);
            viewer.DisplayedSession=sessions[2];Pump();
            Assert.Single(sessions,s=>s.PaneVisible);Assert.True(sessions[2].PaneVisible);
            void SplitAll(){
                var current=viewer.DisplayedSession!;
                foreach(var other in sessions.Where(s=>s!=current))viewer.SplitWith(current,other);
                Pump();
            }
            SplitAll();Assert.Equal(4,Visible());
            Action(1,0);Assert.Equal(3,Visible());
            var areas=host.Children.OfType<Border>().Where(b=>b.IsVisible).Select(b=>(b.Width+8)*(b.Height+8)).ToArray();
            Assert.InRange(areas.Max()-areas.Min(),0,0.01);
            viewer.DisplayedSession=sessions[1];Pump();Assert.Equal(4,Visible());
            viewer.DisplayedSession=sessions[3];Pump();Assert.Equal(4,Visible());
            for(int i=0;i<4;i++){Assert.Equal(ready[i].Result,surfaces[i].HandleValue);Assert.Equal(parents[i],GetParent(surfaces[i].HandleValue));}
            var headers=host.Children.OfType<Button>().ToArray();
            viewer.Activate();Pump();
            for(int i=3;i>=0;i--){headers.Single(h=>ReferenceEquals(h.Tag,sessions[i])).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Assert.Same(sessions[i],model.SelectedSession);
                Assert.Single(host.Children.OfType<Border>(),b=>b.BorderThickness.Left==2 && ReferenceEquals(b.Tag,sessions[i]));
                Assert.Equal("",System.Windows.Automation.AutomationProperties.GetHelpText(headers.Single(h=>ReferenceEquals(h.Tag,sessions[i]))));
                Assert.All(sessions,s=>Assert.False(s.CanControl));}
            // Exercise the existing native activation event for an inactive tile.
            var fake=new NativeEngine();var engineField=typeof(RemoteSession).GetField("engine",BindingFlags.Instance|BindingFlags.NonPublic)!;
            engineField.SetValue(sessions[2],fake);
            try{
                var receive=typeof(RemoteSession).GetMethod("OnEngineEvent",BindingFlags.Instance|BindingFlags.NonPublic)!;
                void Emit(object message)=>receive.Invoke(sessions[2],[fake,JsonSerializer.SerializeToElement(message)]);
                Emit(new{type="role-invite-ready",roleEpoch=7});
                Assert.False(sessions[2].InviteRoleChange.CanExecute(null));
                Emit(new{type="permission",permission="view-control"});
                Emit(new{type="video-progress",presented=1});Pump();
                var inviteButton=host.Children.OfType<StackPanel>().SelectMany(panel=>panel.Children.OfType<Button>())
                    .Single(button=>ReferenceEquals(button.Command,sessions[2].InviteRoleChange));
                Assert.True(inviteButton.IsVisible);Assert.True(sessions[2].InviteRoleChange.CanExecute(null));
                Assert.Equal("SwapSessionRoles",System.Windows.Automation.AutomationProperties.GetAutomationId(inviteButton));
                var center=inviteButton.TranslatePoint(new Point(inviteButton.ActualWidth/2,inviteButton.ActualHeight/2),host);
                var hit=Assert.IsAssignableFrom<DependencyObject>(host.InputHitTest(center));
                Assert.True(ReferenceEquals(hit,inviteButton)||inviteButton.IsAncestorOf(hit));
                Assert.Equal("Đổi quyền điều khiển",inviteButton.ToolTip);Assert.Equal("\uE8AB",inviteButton.Content);
                sessions[2].InviteRoleChange.Execute(null);
                Assert.Equal("Hãy bấm Đổi vai trực tiếp trên máy này.",sessions[2].Status);
                Assert.False(sessions[1].InviteRoleChange.CanExecute(null));
                Emit(new{type="state",state="Suspended"});Pump();
                Assert.True(inviteButton.IsVisible);Assert.False(inviteButton.IsEnabled);Assert.Equal(1d,inviteButton.Opacity);Assert.False(sessions[2].InviteRoleChange.CanExecute(null));
                receive.Invoke(sessions[2],[fake,JsonSerializer.SerializeToElement(new{type="activate-request"})]);Pump();
                Assert.Same(sessions[2],model.SelectedSession);Assert.False(sessions[2].CanControl);
                Action(2,0);model.SelectedSession=sessions[0];
                receive.Invoke(sessions[2],[fake,JsonSerializer.SerializeToElement(new{type="activate-request"})]);Pump();Assert.Same(sessions[0],model.SelectedSession);
                CheckHostInvitation(fake);
            }finally{engineField.SetValue(sessions[2],null);fake.DisposeAsync().GetAwaiter().GetResult();}
            viewer.DisplayedSession=sessions[2];SplitAll();Capture(viewer,Path.Combine(output,"four-tiles-fixture.png"));
            viewer.WindowState=WindowState.Minimized;Pump();viewer.RestoreFromDock();Pump();Assert.Equal(4,Visible());
            Action(3,2);
            Assert.True(sessions[3].IsClosed);
            Assert.All(sessions.Take(3),s=>Assert.False(s.IsClosed));
            for(int i=3;i>=2;i--){sessions[i].CloseAsync().GetAwaiter().GetResult();viewer.RemoveSession(sessions[i]);model.Sessions.Remove(sessions[i]);Pump();}
            viewer.DisplayedSession=sessions[0];viewer.SplitWith(sessions[0],sessions[1]);Pump();
            Assert.Equal(2,host.Children.OfType<NativeSurface>().Count());
            Assert.All(host.Children.OfType<NativeSurface>(),surface=>Assert.True(surface.IsVisible));Assert.InRange(Math.Abs(surfaces[0].ActualWidth-surfaces[1].ActualWidth),0,1);
            Capture(viewer,Path.Combine(output,"two-tiles-fixture.png"));
            viewer.RemoveSession(sessions[1]);Pump();
            Assert.False(headers[0].IsVisible);
            Assert.InRange(Math.Abs(host.ActualHeight-surfaces[0].ActualHeight),0,1);
            Assert.Same(sessions[0].InviteRoleChange,((Button)viewer.FindName("SingleRoleSwap")).Command);
            Assert.Equal(ready[0].Result,surfaces[0].HandleValue);
            var retiring=new NativeEngine();
            engineField.SetValue(sessions[0],retiring);
            var observe=typeof(RemoteSession).GetMethod("OnEngineEvent",BindingFlags.Instance|BindingFlags.NonPublic)!;
            foreach(var message in new object[]{new{type="state",state="Negotiating"},new{type="session-ended",reason="role-change-released"},new{type="exited"}})
                observe.Invoke(sessions[0],[retiring,JsonSerializer.SerializeToElement(message)]);
            Pump();
            Assert.True(sessions[0].IsClosed);
            Assert.DoesNotContain("Kết nối lại",sessions[0].Status);
        }finally{
            foreach(var session in sessions){session.CloseAsync().GetAwaiter().GetResult();viewer.RemoveSession(session);model.Sessions.Remove(session);}
            model.SelectedSession=null;viewer.CloseFromEngine();Pump();model.DisposeAsync().GetAwaiter().GetResult();
        }
    }
    private static void CheckHostInvitation(NativeEngine engine){
        var prompt=new RoleInvitePrompt();var invitations=new ChatViewModel(_=>Task.CompletedTask);
        try{
            void Emit(object message)=>prompt.Observe(engine,JsonSerializer.SerializeToElement(message),"Fixture",invitations);
            Emit(new{type="role-invited",roleEpoch=7,inviteId="fixture",expires=DateTimeOffset.UtcNow.AddSeconds(25)});
            Assert.DoesNotContain(Application.Current.Windows.OfType<Window>(),w=>w.Title.Contains("Lời mời đổi vai"));
            var hostOffer=JsonSerializer.SerializeToElement(new{type="role-invited",hostInvited=true,roleEpoch=7,inviteId="from-host",expires=DateTimeOffset.UtcNow.AddSeconds(20)});
            prompt.Observe(engine,hostOffer,"PC-B",invitations);
            Assert.DoesNotContain(Application.Current.Windows.OfType<Window>(),w=>w.Title.Contains("Lời mời đổi vai"));
            prompt.Observe(engine,hostOffer,"PC-B",invitations,viewer:true);
            Assert.DoesNotContain(Application.Current.Windows.OfType<Window>(),w=>w.Title.Contains("Lời mời đổi vai"));
            Assert.IsType<ChatInvitation>(Assert.Single(invitations.History));
        }finally{prompt.Close();}
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void Capture(Window window,string path){window.UpdateLayout();var content=(FrameworkElement)window.Content;var bitmap=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);encoder.Save(file);}
}
