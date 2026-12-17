using System.Reflection;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
internal static class MultiSessionChecks {
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private static void Complete(Task task){
        if(task.IsCompleted){task.GetAwaiter().GetResult();return;}
        var dispatcher=Dispatcher.CurrentDispatcher;var frame=new DispatcherFrame();
        var bounded=task.WaitAsync(TimeSpan.FromSeconds(10));
        _=bounded.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.Default);
        // Pump real WPF continuations without a wall-clock busy loop burning CPU.
        Dispatcher.PushFrame(frame);bounded.GetAwaiter().GetResult();
    }
    public static void Run(MainViewModel model){
        // A manually pumped STA is not WPF's Application.Run: install its UI
        // synchronization context while async view-model continuations run.
        var previous=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try{RunCore(model);}finally{SynchronizationContext.SetSynchronizationContext(previous);}
    }
    private static void RunCore(MainViewModel model){
        var hostField=typeof(MainViewModel).GetField("engine",Private)!;
        var remoteField=typeof(RemoteSession).GetField("engine",Private)!;
        var onRemoved=typeof(MainViewModel).GetMethod("OnSessionRemoved",Private)!;
        var onEvent=typeof(RemoteSession).GetMethod("OnEngineEvent",Private)!;
        var focusField=typeof(RemoteSession).GetField("desiredFocus",Private)!;
        var host=new NativeEngine();hostField.SetValue(model,host);
        var enrollmentField=typeof(MainViewModel).GetField("enrollment",Private)!;
        var previousEnrollment=enrollmentField.GetValue(model);
        enrollmentField.SetValue(model,new Enrollment(new string('D',24),"1234",DateTimeOffset.UtcNow.AddMinutes(5),DateTimeOffset.UtcNow.AddMinutes(5),"host","host-token","viewer","viewer-token","12345678",true));
        RemoteSession Create(char id)=>new(new string(id,24),$"PC {id}",Dispatcher.CurrentDispatcher,s=>(Task)onRemoved.Invoke(model,[s])!,CancellationToken.None);
        var first=Create('A');var second=Create('B');
        var viewer=new ViewerWindow(model);
        try{
            model.Sessions.Add(first);model.Sessions.Add(second);model.SelectedSession=first;
            Assert.Equal(12,model.MaxRemoteSessions);Assert.True(model.Connect.CanExecute(null));
            var extra="0123456789".Select(Create).ToArray();
            foreach(var session in extra){Assert.True(model.CanAddSession);model.Sessions.Add(session);}
            Assert.False(model.CanAddSession);Assert.False(model.Connect.CanExecute(null));
            foreach(var session in extra)Complete(session.CloseAsync());
            Assert.True(model.Connect.CanExecute(null));
            viewer.Show();Complete(viewer.AddSessionAsync(first));Complete(viewer.AddSessionAsync(second));
            Assert.Equal("Đang kết nối",first.TabTitle);
            first.Chat.SetPeerComputerName("HOST-FIXTURE-A");
            Assert.Equal("HOST-FIXTURE-A",first.TabTitle);
            Assert.Equal("HOST-FIXTURE-A",first.DisplayTitle);Assert.Equal("PC A",first.Title);
            Assert.Equal("PC B",second.DisplayTitle);
            first.Chat.SetReady(false);Assert.Equal("PC A",first.DisplayTitle);
            // Two real WPF surfaces; only synthetic metadata, no capture/input.
            var metadataEngine=new NativeEngine();remoteField.SetValue(first,metadataEngine);
            try{
                for(int cycle=0;cycle<20;cycle++){
                    
                    first.Chat.SetPeerComputerName("HOST-FIXTURE-A");
                    var header=((Panel)viewer.FindName("SurfaceHost")).Children.OfType<Button>().Single(b=>ReferenceEquals(b.Tag,first));
                    Assert.Contains("HOST-FIXTURE-A",header.Content.ToString());
                    for(int sample=0;sample<10;sample++)onEvent.Invoke(first,[metadataEngine,JsonSerializer.SerializeToElement(new{type="metrics",fps=29.5,cpu=12.0,privateBytes=1048576UL,rttMs=(double?)null})]);
                    first.Chat.SetReady(false);
                    Assert.False(first.IsClosed);Assert.False(second.IsClosed);Assert.Equal(2,model.Sessions.Count);
                }
            }finally{remoteField.SetValue(first,null);Complete(metadataEngine.DisposeAsync().AsTask());}
            model.CloseViewer=viewer.RemoveSession;
            model.SelectedSession=first;model.SetViewerInputActive(true);
            Complete((Task)typeof(MainViewModel).GetField("inputFocusTask",Private)!.GetValue(model)!);
            Assert.True((bool)focusField.GetValue(first)!);Assert.False((bool)focusField.GetValue(second)!);
            var surfaces=((System.Windows.Controls.Panel)viewer.FindName("SurfaceHost")).Children.OfType<NativeSurface>().ToArray();
            Assert.Equal(2,surfaces.Length);Assert.NotEqual(surfaces[0].HandleValue,surfaces[1].HandleValue);
            Assert.Equal(Visibility.Visible,surfaces[0].Visibility);Assert.Equal(Visibility.Hidden,surfaces[1].Visibility);
            first.Chat.SetReady(true);second.Chat.SetReady(true);
            viewer.UpdateLayout();
            var tabs=(ListBox)viewer.FindName("SessionTabs");
            var secondTab=(ListBoxItem)tabs.ItemContainerGenerator.ContainerFromItem(second);
            var tabWidth=secondTab.ActualWidth;
            Assert.True(tabWidth>0);
            var close=(Button)secondTab.Template.FindName("Close",secondTab);
            Assert.Equal(1d,close.Opacity);Assert.True(close.IsHitTestVisible);
            var badgeChanged=false;second.Chat.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(ChatViewModel.BadgeCount))badgeChanged=true;};
            first.Chat.Add(false,"Xin chào máy A");second.Chat.Add(false,"Tin riêng máy B");
            Assert.True(badgeChanged);Assert.Equal(1,second.Chat.BadgeCount);
            viewer.UpdateLayout();Assert.Equal(tabWidth,secondTab.ActualWidth);
            Assert.NotSame(first.Chat.Files,second.Chat.Files);Assert.Empty(model.Chat.Messages);
            Assert.Equal("Xin chào máy A",Assert.Single(first.Chat.Messages).Text);
            Assert.Equal("Tin riêng máy B",Assert.Single(second.Chat.Messages).Text);
            var badge=(ChatHoverPreview)secondTab.Template.FindName("UnreadBadge",secondTab);
            var preview=(System.Windows.Controls.Primitives.Popup)badge.FindName("Preview");
            preview.IsOpen=true;Pump();
            var lines=(ItemsControl)badge.FindName("Lines");
            Assert.Same(secondTab,preview.PlacementTarget);
            var card=(Border)badge.FindName("Card");
            Assert.Equal(secondTab.ActualWidth,card.ActualWidth,1);
            second.Chat.SetPeerComputerName("HOST-FIXTURE-B");Pump();
            second.Chat.Add(false,"Tin mới hơn");second.Chat.Add(true,"Tin gửi đi");Pump();
            Assert.Equal(new[]{"Tin gửi đi","Tin mới hơn","Tin riêng máy B"},lines.Items.Cast<ChatLine>().Select(line=>line.Text));
            Assert.Equal("Tin riêng máy B",second.Chat.Messages[0].Text);
            Assert.Equal(0,((ScrollViewer)badge.FindName("Transcript")).VerticalOffset);
            Assert.Equal(2,second.Chat.UnreadCount);Assert.Same(first,model.SelectedSession);
            second.Chat.MarkViewed();Pump();Assert.False(preview.IsOpen);
            model.SelectedSession=second;
            typeof(MainViewModel).GetMethod("ActivateRemoteSession",Private)!.Invoke(model,[first]);
            Assert.Same(second,model.SelectedSession);
            Complete((Task)typeof(MainViewModel).GetField("inputFocusTask",Private)!.GetValue(model)!);
            Assert.False((bool)focusField.GetValue(first)!);Assert.True((bool)focusField.GetValue(second)!);
            var dock=Application.Current.Windows.OfType<SharingWindow>().Single();Assert.Same(second,dock.DataContext);
            var dockTitle=(Button)dock.FindName("OpenSessionButton");
            Assert.Equal("Segoe UI",dockTitle.FontFamily.Source);
            Assert.Equal(FontWeights.SemiBold,dockTitle.FontWeight);
            Assert.Equal(11d,dockTitle.FontSize);
            model.SetViewerInputActive(false);
            Complete((Task)typeof(MainViewModel).GetField("inputFocusTask",Private)!.GetValue(model)!);
            Assert.False((bool)focusField.GetValue(first)!);Assert.False((bool)focusField.GetValue(second)!);
            var probe=new NativeEngine();remoteField.SetValue(first,probe);
            onEvent.Invoke(first,[probe,JsonSerializer.SerializeToElement(new{type="permission",permission="view-control",chatAllowed=true,inputEpoch=1})]);
            Assert.True(first.CanControl);Assert.False(second.CanControl);Assert.False(model.CanControl);
            onEvent.Invoke(first,[host,JsonSerializer.SerializeToElement(new{type="permission",permission="view-only",chatAllowed=false,inputEpoch=2})]);
            Assert.True(first.CanControl);
            remoteField.SetValue(first,null);Complete(probe.DisposeAsync().AsTask());
            var serverStatus=model.ServerStatus;var connected=model.ServerConnected;
            typeof(MainViewModel).GetMethod("ConnectFailed",Private)!.Invoke(model,[new InvalidOperationException("fixture failure")]);
            Assert.Equal("fixture failure",model.LastConnectionError);
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Assert.Null(viewer.FindName("ConnectionErrorBanner"));
            Assert.Equal(serverStatus,model.ServerStatus);Assert.Equal(connected,model.ServerConnected);Assert.Same(host,hostField.GetValue(model));
            var lostEngine=new NativeEngine();remoteField.SetValue(first,lostEngine);
            onEvent.Invoke(first,[lostEngine,JsonSerializer.SerializeToElement(new{type="state",state="Negotiating"})]);
            onEvent.Invoke(first,[lostEngine,JsonSerializer.SerializeToElement(new{type="failure",code="video-startup-timeout"})]);
            onEvent.Invoke(first,[lostEngine,JsonSerializer.SerializeToElement(new{type="exited"})]);
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Assert.True(first.IsEnded);Assert.False(first.IsClosed);Assert.False(first.CanControl);
            Assert.Equal(2,viewer.WindowSessions.Count);Assert.Equal(1,first.CloseShortcutSlot);Assert.Equal(2,second.CloseShortcutSlot);
            var shortcut=typeof(ViewerWindow).GetMethod("HandleSessionShortcut",Private)!;
            var modifiers=System.Windows.Input.ModifierKeys.Control|System.Windows.Input.ModifierKeys.Shift;
            Assert.True((bool)shortcut.Invoke(viewer,[System.Windows.Input.Key.F1,modifiers,true,false])!);
            Assert.False(first.IsClosed);
            Assert.True((bool)shortcut.Invoke(viewer,[System.Windows.Input.Key.F1,modifiers,false,false])!);
            Assert.True(first.IsClosed);Complete(first.CloseAsync());
            Assert.Same(second,Assert.Single(model.Sessions));Assert.Same(second,model.SelectedSession);
            Assert.False(second.IsClosed);
            Assert.Equal(new[]{"Tin riêng máy B","Tin mới hơn","Tin gửi đi"},second.Chat.Messages.Select(line=>line.Text));
            Assert.Same(host,hostField.GetValue(model));
            Task<bool> RestoreOrRetire(string target)=>(Task<bool>)typeof(MainViewModel).GetMethod("RestoreOrRetireViewerAsync",Private)!.Invoke(model,[target])!;
            Assert.True(RestoreOrRetire(second.TargetId).GetAwaiter().GetResult());
            var stale=Create('C');model.Sessions.Add(stale);
            typeof(RemoteSession).GetProperty(nameof(RemoteSession.IsEnded))!.SetValue(stale,true);
            Assert.False(model.RestoreRecentSession(stale.TargetId));
            var retire=RestoreOrRetire(stale.TargetId);Complete(retire);
            Assert.False(retire.Result);Assert.True(stale.IsClosed);
            Assert.Same(second,Assert.Single(model.Sessions));Assert.False(second.IsClosed);
            Assert.Single(((Panel)viewer.FindName("SurfaceHost")).Children.OfType<NativeSurface>());
            Complete(model.CloseRemoteSessionsAsync());Assert.Empty(model.Sessions);Assert.Null(model.SelectedSession);Assert.Same(host,hostField.GetValue(model));
        }finally{
            model.CloseViewer=null;remoteField.SetValue(first,null);Complete(first.CloseAsync());Complete(second.CloseAsync());
            viewer.CloseFromEngine();hostField.SetValue(model,null);enrollmentField.SetValue(model,previousEnrollment);Complete(host.DisposeAsync().AsTask());
        }
        FileDialogOwnership();
        ConnectionSurvivesLeaseRenewal(model);
    }
    private sealed class PresenceHandler:System.Net.Http.HttpMessageHandler {
        public TaskCompletionSource<System.Net.Http.HttpResponseMessage> Response {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken cancellation)=>Response.Task.WaitAsync(cancellation);
    }
    private static void ConnectionSurvivesLeaseRenewal(MainViewModel model){
        var identityField=typeof(MainViewModel).GetField("identity",Private)!;
        var enrollmentField=typeof(MainViewModel).GetField("enrollment",Private)!;
        var clientField=typeof(MainViewModel).GetField("client",Private)!;
        var previousIdentity=identityField.GetValue(model);var previousEnrollment=enrollmentField.GetValue(model);var previousClient=clientField.GetValue(model);var previousOpen=model.OpenViewer;
        var previousId=model.RemoteId;var previousPassword=model.RemotePassword;
        var root=Path.Combine(Path.GetTempPath(),"3tview-renewal-"+Guid.NewGuid().ToString("N"));
        using var identity=new DeviceIdentity(new LocalStore(root));
        try{
            identityField.SetValue(model,identity);
            foreach(var revoke in new[]{false,true}){
                using var client=new EnrollmentClient(new ServiceProfile("wss://localhost/ws",new string('0',64),Development:true));
                var httpField=typeof(EnrollmentClient).GetField("http",Private)!;
                ((System.Net.Http.HttpClient)httpField.GetValue(client)!).Dispose();
                using var handler=new PresenceHandler();httpField.SetValue(client,new System.Net.Http.HttpClient(handler));clientField.SetValue(model,client);
                var current=new Enrollment(identity.DeviceId,"1234",DateTimeOffset.UtcNow.AddMinutes(1),DateTimeOffset.UtcNow.AddMinutes(2),identity.DeviceId+"_h","fixture-host",identity.DeviceId+"_v","fixture-viewer","12345678",true);
                enrollmentField.SetValue(model,current);model.RemoteId="87654321";model.RemotePassword="1234";
                var ended=new RemoteSession("ABCDEFABCDEFABCDEFABCDEF","8765 4321",Dispatcher.CurrentDispatcher,
                    session=>{model.Sessions.Remove(session);return Task.CompletedTask;},CancellationToken.None);
                typeof(RemoteSession).GetProperty(nameof(RemoteSession.IsEnded))!.SetValue(ended,true);
                model.Sessions.Add(ended);
                var opened=0;
                model.OpenViewer=async session=>{opened++;await session.CloseAsync();return 0;};
                var connection=(Task)typeof(MainViewModel).GetMethod("ConnectAsync",Private)!.Invoke(model,null)!;
                Assert.False(connection.IsCompleted);
                enrollmentField.SetValue(model,current with{CredentialExpires=current.CredentialExpires.AddSeconds(20)});
                if(revoke)Complete(model.CloseRemoteSessionsAsync());
                handler.Response.SetResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new System.Net.Http.StringContent("{\"deviceId\":\"ABCDEFABCDEFABCDEFABCDEF\",\"online\":true}")});
                Complete(connection);Assert.Equal(revoke?0:1,opened);Assert.True(ended.IsClosed);Assert.Empty(model.Sessions);
            }
        }finally{
            identityField.SetValue(model,previousIdentity);enrollmentField.SetValue(model,previousEnrollment);clientField.SetValue(model,previousClient);model.OpenViewer=previousOpen;
            model.RemoteId=previousId;model.RemotePassword=previousPassword;Directory.Delete(root,true);
        }
    }
    private static void FileDialogOwnership(){
        var offered=new List<string>();
        FileTransferViewModel Files(string name)=>new(path=>{offered.Add(name+path);return Task.CompletedTask;},(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
        var first=Files("A");var second=Files("B");first.SetReady(true);second.SetReady(true);
        var firstChat=new ChatViewModel(_=>Task.CompletedTask){Files=first};var secondChat=new ChatViewModel(_=>Task.CompletedTask){Files=second};
        var panel=new ChatPanel{DataContext=firstChat};var window=new Window{Content=panel,Width=320,Height=400};
        var path=Path.Combine(Path.GetTempPath(),"3tview-dialog-with-a-long-filename-to-check-horizontal-scrolling-"+Guid.NewGuid().ToString("N")+".txt");File.WriteAllText(path,"fixture");
        var removedPath=Path.GetTempFileName();
        static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject {
            for(var i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);i++){
                var child=System.Windows.Media.VisualTreeHelper.GetChild(root,i);
                if(child is T item)yield return item;
                foreach(var nested in Visuals<T>(child))yield return nested;
            }
        }
        try{
            window.Show();Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            var offer=typeof(ChatPanel).GetMethod("OfferAll",Private)!;var stamp=first.Generation;
            panel.DataContext=secondChat;
            offer.Invoke(panel,[first,stamp,new[]{path}]);Assert.Empty(offered);
            panel.DataContext=firstChat;first.SetReady(false);first.SetReady(true);
            offer.Invoke(panel,[first,stamp,new[]{path}]);Assert.Empty(offered);
            var message=new TextBlock();
            ChatLinks.SetMessage(message,"Xem https://example.org/a, www.example.org. file:///C:/local");
            var links=message.Inlines.OfType<System.Windows.Documents.Hyperlink>().ToArray();
            Assert.Equal(new[]{"https://example.org/a","https://www.example.org/"},links.Select(link=>link.NavigateUri.AbsoluteUri));
            Assert.Equal("Xem https://example.org/a, www.example.org. file:///C:/local",new System.Windows.Documents.TextRange(message.ContentStart,message.ContentEnd).Text);
            // Only this synthetic local-file modal is driven. Never automate an
            // IncomingWindow/Host consent or real user's file receive prompt.
            void Preview(Action<FileOfferPreviewWindow> action)=>Dispatcher.CurrentDispatcher.BeginInvoke(new Action(()=>{
                var preview=Application.Current.Windows.OfType<FileOfferPreviewWindow>().Single();Assert.Same(window,preview.Owner);Assert.Equal(ResizeMode.NoResize,preview.ResizeMode);Assert.Equal(window.ActualWidth,preview.ActualWidth,1);Assert.Equal(WindowStyle.None,preview.WindowStyle);Assert.Equal(window.ActualHeight,preview.ActualHeight,1);
                Assert.Equal(window.Left,preview.Left,1);Assert.Equal(window.Top,preview.Top,1);
                var header=(ContentControl)preview.FindName("FileOfferTitle");
                var title=Visuals<TextBlock>(header).Single();
                Assert.Equal("Segoe UI",title.FontFamily.Source);
                Assert.Equal(FontWeights.SemiBold,title.FontWeight);
                Assert.Equal(11d,title.FontSize);
                Assert.NotNull(Visuals<System.Windows.Controls.Image>(header).Single().Source);
                Assert.Equal(new[]{0},preview.SelectedIndices);
                var scroll=(ScrollViewer)preview.FindName("FileScroller");
                var icon=Visuals<FileTypeIcon>(scroll).First();var before=icon.TranslatePoint(new Point(),scroll).X;
                var remove=Visuals<Button>((ItemsControl)preview.FindName("FileList")).First();
                var right=remove.TranslatePoint(new Point(),scroll).X;
                Assert.InRange(scroll.ViewportWidth-right-remove.ActualWidth,0d,4d);
                var footer=(Border)preview.FindName("FileComposer");
                var send=(Button)preview.FindName("SendButton");
                var cancel=(Button)preview.FindName("AddFilesButton");
                Assert.Equal(34d,footer.ActualHeight,1);
                Assert.Equal(28d,send.ActualWidth);
                Assert.Equal(send.ActualWidth,cancel.ActualWidth);
                Assert.Equal(cancel.TranslatePoint(new Point(),footer).X,footer.ActualWidth-send.TranslatePoint(new Point(),footer).X-send.ActualWidth,1);
                Assert.True(send.IsDefault && !cancel.IsCancel);
                Assert.True(((Button)preview.FindName("CloseOffers")).IsCancel);
                Assert.IsType<TextBlock>(send.Content);
                Assert.True(scroll.ScrollableWidth>0);scroll.ScrollToRightEnd();preview.UpdateLayout();
                Assert.Equal(before,icon.TranslatePoint(new Point(),scroll).X,1);
                Assert.Equal(right,remove.TranslatePoint(new Point(),scroll).X,1);
                Assert.True(scroll.HorizontalOffset>0);action(preview);
            }),DispatcherPriority.ApplicationIdle);
            {
                var group=new FileOfferPreviewWindow([path],["A","B","B","D"]){Owner=window,Width=290,Height=335,ShowActivated=false};
                try{
                    group.Show();group.UpdateLayout();
                    var scroll=(ScrollViewer)group.FindName("RecipientScroll");
                    Assert.Equal(78d,scroll.ViewportHeight);
                    Assert.True(scroll.ScrollableHeight>0);
                    var rows=Visuals<CheckBox>(scroll).ToArray();
                    Assert.Equal(4,rows.Length);
                    void Toggle(int index){
                        rows[index].IsChecked=!rows[index].IsChecked;
                        rows[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    Toggle(1);Assert.Equal(new[]{0,2,3},group.SelectedIndices);
                    group.AppendFiles([path,removedPath,removedPath]);
                    Assert.Equal(new[]{path,removedPath},group.SelectedPaths);
                    Assert.StartsWith("2 tệp",((TextBlock)group.FindName("TotalSize")).Text);
                    Assert.Equal(new[]{0,2,3},group.SelectedIndices);
                    Toggle(1);Toggle(0);Toggle(2);Toggle(3);
                    Assert.Equal(new[]{1},group.SelectedIndices);
                    Assert.True(((Button)group.FindName("SendButton")).IsEnabled);
                    Assert.True(group.IsVisible);
                    Toggle(1);
                    Assert.Empty(group.SelectedIndices);
                    Assert.False(group.IsVisible);
                    Assert.NotEqual(true,group.DialogResult);
                    Assert.True(window.IsVisible);
                }finally{group.Close();}
            }
            Preview(preview=>{
                Visuals<Button>((ItemsControl)preview.FindName("FileList")).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(((Button)preview.FindName("SendButton")).IsEnabled);
                Assert.False(preview.IsVisible);
                Assert.Empty(preview.SelectedPaths);
            });
            offer.Invoke(panel,[first,first.Generation,new[]{path}]);Assert.Empty(offered);
            Preview(preview=>{panel.DataContext=secondChat;preview.DialogResult=true;});
            offer.Invoke(panel,[first,first.Generation,new[]{path}]);Assert.Empty(offered);
            panel.DataContext=firstChat;
            Preview(preview=>{
                Visuals<Button>((ItemsControl)preview.FindName("FileList")).Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                preview.DialogResult=true;
            });
            offer.Invoke(panel,[first,first.Generation,new[]{path,removedPath}]);Assert.Equal("A"+path,Assert.Single(offered));
        }finally{window.Close();File.Delete(path);File.Delete(removedPath);}
    }
}
