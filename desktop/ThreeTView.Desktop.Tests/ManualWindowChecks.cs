using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Real desktop windows/static HWNDs; synthetic sessions, no enrollment or input.
internal static class ManualWindowChecks {
    public static void Run(){
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-manual-window-fixture"),Dispatcher.CurrentDispatcher);
        SharingWindow? dock=null;var set=new ViewerWindowSet(model,w=>{dock??=new SharingWindow(model,w);dock.AttachViewer(w);return dock;});
        var sessions=Enumerable.Range(0,4).Select(i=>new RemoteSession((12345678+i).ToString(),"Fixture "+i,Dispatcher.CurrentDispatcher,s=>{model.Sessions.Remove(s);set.Remove(s);return Task.CompletedTask;},CancellationToken.None,i is 1 or 3)).ToArray();
        try{
            var handles=new List<nint>();
            foreach(var s in sessions){model.Sessions.Add(s);model.SelectedSession=s;var ready=set.OpenAsync(s);PumpUntil(()=>ready.IsCompleted);Assert.True(ready.IsCompletedSuccessfully);handles.Add(ready.Result);
                if(handles.Count==1){
                    var initial=set.Windows.Single();Activate(initial);
                    bool Enabled()=>(bool)typeof(MainViewModel).GetField("viewerInputActive",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(model)!;
                    Assert.True(Enabled(),"First window input disabled; keyboard focus="+System.Windows.Input.Keyboard.FocusedElement?.GetType().Name);
                    var choice=(ListBoxItem)((ListBox)initial.FindName("SessionTabs")).ItemContainerGenerator.ContainerFromIndex(0);choice.Focus();Pump();Assert.False(Enabled());
                    // Synthetic authenticated engine notification, no input injection.
                    var activate=(Action<RemoteSession>?)typeof(RemoteSession).GetField("ActivationRequested",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(s);
                    activate!.Invoke(s);Pump();Assert.True(Enabled(),"Video activation did not restore input; keyboard="+System.Windows.Input.Keyboard.FocusedElement?.GetType().Name);Assert.Same(initial.FindName("SurfaceHost"),System.Windows.Input.Keyboard.FocusedElement);
                }
            }
            Assert.Equal(3,set.Windows.Count);Assert.Equal(4,handles.Distinct().Count());
            Assert.All(set.Windows,w=>Assert.Null(w.Owner));
            var group=set.Windows.Single(w=>w.WindowSessions.Count==2);var first=set.Windows.Single(w=>w.WindowSessions.Contains(sessions[1]));var second=set.Windows.Single(w=>w.WindowSessions.Contains(sessions[3]));
            Assert.Equal(new[]{sessions[0],sessions[2]},group.WindowSessions.ToArray());
            Assert.Same(sessions[3],second.DisplayedSession);Assert.Same(sessions[2],group.DisplayedSession);
            Activate(group);group.DisplayedSession=sessions[0];Pump();Assert.True(ReferenceEquals(sessions[0],model.SelectedSession),$"active={group.IsActive}, local={Array.IndexOf(sessions,group.DisplayedSession)}, global={Array.IndexOf(sessions,model.SelectedSession)}");
            Activate(second);Assert.Same(sessions[3],model.SelectedSession);Assert.Same(sessions[0],group.DisplayedSession);
            Assert.Same(sessions[1],first.DisplayedSession);
            var same=set.OpenAsync(sessions[3]);PumpUntil(()=>same.IsCompleted);Assert.Equal(handles[3],same.Result);Assert.Equal(3,set.Windows.Count);
            var host=(Grid)group.FindName("SurfaceHost");var panes=host.Children.OfType<NativeSurface>().ToArray();
            Assert.Equal(2,panes.Length);Assert.InRange(Math.Abs(panes[0].ActualWidth-panes[1].ActualWidth),0,1);
            sessions[0].CloseAsync().GetAwaiter().GetResult();Pump();
            group.Close();PumpUntil(()=>sessions[0].IsClosed&&sessions[2].IsClosed&&!set.Windows.Contains(group));
            Assert.False(sessions[1].IsClosed);Assert.False(sessions[3].IsClosed);Assert.Equal(2,set.Windows.Count);
            Activate(second);var attached=typeof(SharingWindow).GetField("viewer",BindingFlags.Instance|BindingFlags.NonPublic)!;
            Assert.Same(second,attached.GetValue(dock));
            first.Close();PumpUntil(()=>sessions[1].IsClosed&&!set.Windows.Contains(first));
            Assert.Same(second,attached.GetValue(dock));Assert.False(sessions[3].IsClosed);
            second.WindowState=WindowState.Minimized;Pump();set.Focus(sessions[3]);Pump();Assert.NotEqual(WindowState.Minimized,second.WindowState);Assert.Equal(handles[3],second.AddSessionAsync(sessions[3]).Result);
        }finally{
            foreach(var s in sessions)s.CloseAsync().GetAwaiter().GetResult();Pump();
            Assert.Empty(set.Windows);dock?.CloseFromEngine();model.DisposeAsync().GetAwaiter().GetResult();Pump();
        }
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void Activate(Window window){window.Activate();PumpUntil(()=>window.IsActive);}
    private static void PumpUntil(Func<bool> done){var until=DateTime.UtcNow.AddSeconds(5);while(!done()&&DateTime.UtcNow<until){Pump();Thread.Sleep(5);}Assert.True(done());Pump();}
}
