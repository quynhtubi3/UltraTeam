using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Real WPF containers and HWND visibility, no native engine/capture/SendInput.
internal static class ViewerTabMouseChecks {
    public static void Run(){
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-tab-mouse-fixture"),Dispatcher.CurrentDispatcher);
        var first=new RemoteSession("12345678","Tab A",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var second=new RemoteSession("23456789","Tab B",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        model.Sessions.Add(first);model.Sessions.Add(second);model.SelectedSession=first;
        var viewer=new ViewerWindow(model);
        try{
            viewer.Show();viewer.Activate();Pump();
            var readyA=viewer.AddSessionAsync(first);var readyB=viewer.AddSessionAsync(second);Pump();
            Assert.True(readyA.IsCompletedSuccessfully);Assert.True(readyB.IsCompletedSuccessfully);
            Assert.NotEqual(readyA.Result,readyB.Result);
            var list=(ListBox)viewer.FindName("SessionTabs");list.UpdateLayout();
            var tabA=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(first);
            var tabB=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(second);
            var host=(Grid)viewer.FindName("SurfaceHost");
            Assert.True(host.AllowDrop && list.AllowDrop);
            Assert.Same(first,viewer.TabAtDropPoint(tabA.TranslatePoint(new Point(tabA.ActualWidth/2,20),list)));
            Assert.Same(second,viewer.TabAtDropPoint(tabB.TranslatePoint(new Point(tabB.ActualWidth/2,20),list)));
            Assert.Null(viewer.TabAtDropPoint(new Point(-1,-1)));
            Assert.Same(first,model.SelectedSession);
            Assert.True(first.PlaybackEnabled);
            Assert.False(second.PlaybackEnabled);
            var speaker=Visuals(tabA).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single();
            speaker.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,true);Pump();
            Assert.True(first.AudioMuted);
            Assert.False(first.PlaybackEnabled);
            var nativeHosts=host.Children.OfType<NativeSurface>().ToArray();
            var surfaceA=nativeHosts[0];
            var surfaceB=nativeHosts[1];
            for(int index=0;index<8;index++){
                var next=index%2==0?second:first;
                var container=ReferenceEquals(next,first)?tabA:tabB;
                // Route mouse-down from the actual title, not IsSelected/Select().
                var title=Visuals(container).OfType<TextBlock>().First();
                title.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.MouseDownEvent});Pump();
                Assert.False(first.PlaybackEnabled);
                Assert.Equal(next==second,second.PlaybackEnabled);
                Assert.Same(next,list.SelectedItem);Assert.Same(next,model.SelectedSession);
                Assert.Equal(next==first?Visibility.Visible:Visibility.Hidden,surfaceA.Visibility);
                Assert.Equal(next==second?Visibility.Visible:Visibility.Hidden,surfaceB.Visibility);
                Assert.Equal(readyA.Result,surfaceA.HandleValue);Assert.Equal(readyB.Result,surfaceB.HandleValue);
            }
        }finally{
            first.CloseAsync().GetAwaiter().GetResult();second.CloseAsync().GetAwaiter().GetResult();
            viewer.RemoveSession(first);viewer.RemoveSession(second);model.Sessions.Clear();model.SelectedSession=null;
            viewer.CloseFromEngine();Pump();model.DisposeAsync().GetAwaiter().GetResult();
        }
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static IEnumerable<DependencyObject> Visuals(DependencyObject root){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);yield return child;
            foreach(var nested in Visuals(child))yield return nested;
        }
    }
}
