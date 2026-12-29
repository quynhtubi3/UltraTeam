using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Reflection;
using System.Net.Http;
using System.IO.Compression;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using System.Windows.Markup;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class SharingWindowTests {
    // Layout the disconnected shell only. Never show or enroll a device here.
    private static void CheckLoginText(MainWindow main,string root,int language){
        var originalDpi=VisualTreeHelper.GetDpi(main);
        var panel=(FrameworkElement)main.Content;
        var output=Path.Combine(root,"build","readability161");
        Directory.CreateDirectory(output);
        foreach(double scale in new[]{1,1.25,1.5,1.75,2}){
            VisualTreeHelper.SetRootDpi(main,new DpiScale(scale,scale));
            panel.Measure(new Size(main.Width-16,double.PositiveInfinity));
            panel.Arrange(new Rect(0,0,main.Width-16,panel.DesiredSize.Height));
            panel.UpdateLayout();
            Assert.Equal(UiLanguage.Text("Chưa có mật khẩu"),main.LocalPinText.Text);
            Inspect(panel);
            void Inspect(DependencyObject node){
                if(node is UIElement {Visibility:not Visibility.Visible})return;
                if(node is TextBlock label && label.Text.Length>0 && label.ActualWidth>0){
                    Assert.DoesNotContain("\uFFFD",label.Text);
                    var natural=new FormattedText(label.Text,System.Globalization.CultureInfo.CurrentUICulture,
                        label.FlowDirection,new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),
                        label.FontSize,Brushes.Black,scale);
                    if(label.TextWrapping==TextWrapping.NoWrap && label.TextTrimming==TextTrimming.None)
                        Assert.True(natural.Width<=label.ActualWidth+1.5,
                            $"Language {language}, scale {scale}, {label.Text} needs {natural.Width:F1} but has {label.ActualWidth:F1}");
                }
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);++i)Inspect(VisualTreeHelper.GetChild(node,i));
            }
            if(language!=0 && scale!=1.25)continue;
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth*scale),(int)Math.Ceiling(panel.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(panel);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create(Path.Combine(output,$"login-{language}-{scale*100:0}.png"));png.Save(file);
        }
        VisualTreeHelper.SetRootDpi(main,originalDpi);
    }
    [Fact] public void SessionDockCollapsesWithoutDisconnectAndEngineCanStillCloseIt() {
        Exception? failure=null;
        var thread=new Thread(()=>{
            Application? application=null;SharingWindow? window=null;MainViewModel? model=null;
            try {
                application=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                // Parse the shipping resource dictionary only, never instantiate
                // App: WPF Startup can run during nested dispatcher frames.
                var sourceRoot=new DirectoryInfo(AppContext.BaseDirectory);while(sourceRoot is not null&&!File.Exists(Path.Combine(sourceRoot.FullName,"AGENTS.md")))sourceRoot=sourceRoot.Parent;
                Assert.NotNull(sourceRoot);XNamespace presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
                var appSource=XDocument.Load(Path.Combine(sourceRoot!.FullName,"desktop","ThreeTView.Desktop","App.xaml"));
                var dictionary=new XElement(presentation+"ResourceDictionary",new XAttribute(XNamespace.Xmlns+"x","http://schemas.microsoft.com/winfx/2006/xaml"),appSource.Root!.Element(presentation+"Application.Resources")!.Elements());
                // Loose XAML needs the assembly qualifier and namespace from the enclosing Application.
                dictionary.SetAttributeValue(XNamespace.Xmlns+"desktop",
                    appSource.Root!.GetNamespaceOfPrefix("desktop")!.NamespaceName+";assembly="+typeof(App).Assembly.GetName().Name);
                application.Resources=(ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                UiLanguage.Apply(0);
                // No InitializeAsync: no device, native engine, network, capture or input.
                model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-sharing-fixture"),Dispatcher.CurrentDispatcher);
                var status=model.Status;
                Assert.False(model.Chat.Ready);
                var incomingChat=new IncomingWindow(model);
                incomingChat.Show();
                Assert.NotNull(System.Windows.Automation.AutomationProperties.GetAutomationId(incomingChat));
                Assert.Empty(Descendants(incomingChat).OfType<CheckBox>());
                var durationNotice=Descendants(incomingChat).OfType<TextBlock>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="SessionDurationNotice");
                Assert.Contains("giới hạn",durationNotice.Text);
                // Binding fixture only: no approval command, capture or input.
                var supportSetter=typeof(MainViewModel).GetProperty(nameof(MainViewModel.IncomingRenewableAvailable))!.GetSetMethod(true)!;
                supportSetter.Invoke(model,[true]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.DataBind);
                Assert.Contains("đến khi ngắt",durationNotice.Text);
                supportSetter.Invoke(model,[false]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.DataBind);
                Assert.Contains("giới hạn",durationNotice.Text);
                Assert.DoesNotContain(Descendants(incomingChat).OfType<Button>(),b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ApproveViewOnly");
                Assert.Contains("nhắn tin",Descendants(incomingChat).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ApproveControl").Content.ToString());
                incomingChat.CloseFromEngine(); // No approval action is invoked.
                using(var reservation=new HostControlReservation()){
                    var participant=new HostParticipant(1,Dispatcher.CurrentDispatcher,reservation,()=>new(),0,"unused");
                    var additionalRequest=new IncomingWindow(participant);additionalRequest.Show();
                    Assert.Same(participant,additionalRequest.DataContext);Assert.True(additionalRequest.Topmost);
                    Assert.False(participant.IsActive);Assert.False(participant.Approve.CanExecute(null));
                    additionalRequest.CloseFromEngine();participant.DisposeAsync().AsTask().GetAwaiter().GetResult();
                } // No listener, approval command, capture or input.
                // Approval is removed by product decision: a password-authenticated
                // request never surfaces a consent window, even on additional hosts.
                var shell=new MainWindow(Path.Combine(Path.GetTempPath(),"unused-host-pool-dialog-fixture"));
                var shellModel=(MainViewModel)shell.DataContext;
                var dockField=typeof(MainWindow).GetField("sharing",BindingFlags.Instance|BindingFlags.NonPublic)!;
                Assert.Null(dockField.GetValue(shell));
                var outgoing=new RemoteSession("12345678","Fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
                shellModel.Sessions.Add(outgoing);
                // Replay viewer notifications only. No worker or real Host is started.
                var outgoingEngine=new NativeEngine();
                typeof(RemoteSession).GetField("engine",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(outgoing,outgoingEngine);
                var notifyViewer=typeof(RemoteSession).GetMethod("OnEngineEvent",BindingFlags.Instance|BindingFlags.NonPublic)!;
                void ViewerState(string state)=>notifyViewer.Invoke(outgoing,[outgoingEngine,JsonSerializer.SerializeToElement(new{type="state",state})]);
                Assert.Null(dockField.GetValue(shell));
                ViewerState("AwaitingApproval");
                Assert.Null(dockField.GetValue(shell));
                ViewerState("Negotiating");
                var transientDock=Assert.IsType<SharingWindow>(dockField.GetValue(shell));
                Assert.True(transientDock.IsVisible);
                ViewerState("Suspended");
                Assert.Same(transientDock,dockField.GetValue(shell));
                shellModel.Sessions.Remove(outgoing);
                outgoing.CloseAsync().GetAwaiter().GetResult();
                Assert.False(transientDock.IsVisible);
                Assert.Null(dockField.GetValue(shell));
                using(var reservation=new HostControlReservation()){
                    var participant=new HostParticipant(1,Dispatcher.CurrentDispatcher,reservation,()=>new(),0,"unused");
                    var fakeEngine=new NativeEngine();
                    typeof(HostParticipant).GetField("engine",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(participant,fakeEngine);
                    var observe=typeof(HostParticipant).GetMethod("Observe",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    shellModel.HostParticipants.Add(participant);
                    observe.Invoke(participant,[fakeEngine,JsonSerializer.SerializeToElement(new{type="approval-request",sessionId=new string('A',32),viewerId="11111111",renewableAvailable=true})]);
                    var decision=(Task)typeof(HostParticipant).GetField("passwordDecision",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(participant)!;
                    decision.GetAwaiter().GetResult(); // Offline fixture: decision send fails closed.
                    Assert.True(participant.IncomingRenewableAvailable);
                    Assert.DoesNotContain(application.Windows.OfType<IncomingWindow>(),w=>ReferenceEquals(w.DataContext,participant));
                    shellModel.HostParticipants.Remove(participant);
                    participant.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                shellModel.DisposeAsync().AsTask().GetAwaiter().GetResult();
                typeof(MainWindow).GetField("allowClose",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(shell,true);shell.Close();
                var chatWindow=new ChatWindow(model.Chat);chatWindow.Show();
                Assert.False(model.Chat.Ready);Assert.False(model.Chat.Send.CanExecute(null));
                model.Chat.SetReady(true);model.Chat.Add(false,"Xin chào từ fixture giao diện");
                Assert.Single(model.Chat.Messages);chatWindow.Close();model.Chat.SetReady(false);
                Assert.Empty(model.Chat.Messages);
                ChatUiIntegration.Run(); // Real chat controls -> native ICE/DTLS/SCTP -> peer window.
                ChatUiIntegration.Run(docked:true);
                ChatPresentationChecks.Run();
                CompactChatUiChecks.Run();
                CompactChatUiChecks.GroupFilesLeaveRoomForConversation();
                FloatingDesktopChecks.Run(sourceRoot.FullName);
                RecentPartnersChecks.Run(sourceRoot.FullName);
                PasswordAccessOwnerChecks.Run();
                ViewerTabMouseChecks.Run();
                ViewerChromeToolbarChecks.Run(sourceRoot.FullName);
                TiledViewerChecks.Run(sourceRoot.FullName);
                ManualWindowChecks.Run();
                // Theme selection stays in Settings and changes only UI resources.
                var originalTheme=App.IsLight;
                var settings=new SettingsWindow(model);settings.Show();
                void SettingsShot(string name){
                    settings.UpdateLayout();
                    var content=(FrameworkElement)settings.Content;
                    var bmp=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);
                    bmp.Render(content);
                    var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var output=File.Create(Path.Combine(sourceRoot.FullName,"build","settings-"+name+".png"));enc.Save(output);
                }
                Assert.Equal(12,model.MaxRemoteSessions);
                Assert.Null(settings.FindName("RemoteSessionLimit"));
                Assert.DoesNotContain(Buttons(settings),b=>Equals(b.Content,"Cho phép truy cập bằng mật khẩu"));
                ((Button)settings.FindName("ThemeDarkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.False(App.IsLight);
                ((Button)settings.FindName("ThemeLightButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.True(App.IsLight);
                SettingsShot("light");
                settings.ServerTab.IsChecked=true;SettingsShot("server");
                settings.HistoryTab.IsChecked=true;SettingsShot("history");
                settings.AuthorsTab.IsChecked=true;SettingsShot("authors");
                var details=Assert.Single(Descendants(settings).OfType<TextBlock>(),
                    item=>System.Windows.Automation.AutomationProperties.GetAutomationId(item)=="SettingsVersionDetails");
                Assert.True(details.IsVisible);
                Assert.Equal("Tác giả",settings.AuthorsTab.Content);
                Assert.True(settings.AuthorsIcon.IsVisible && settings.AuthorsIcon.Source?.Width>0);
                Assert.False(settings.ThemeLightButton.IsVisible);
                settings.GeneralTab.IsChecked=true;
                settings.ThemeDarkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));SettingsShot("dark");
                Assert.False(details.IsVisible);
                Assert.Equal(status,model.Status);settings.Close();App.Theme(originalTheme,persist:false);
                // Construct the real shell without showing it: Loaded enrollment
                // must never run in this fixture.
                var main=new MainWindow(Path.Combine(Path.GetTempPath(),"unused-shell-fixture"));
                static IEnumerable<Button> Buttons(DependencyObject root){foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()){if(child is Button b)yield return b;foreach(var nested in Buttons(child))yield return nested;}}
                Assert.DoesNotContain(Buttons(main),b=>Equals(b.Content,"Sáng / Tối"));
                Assert.Equal("Kết nối an tâm, làm việc liền mạch",main.HostHeading.Text);
                // The disconnected shell has not run Loaded. Identify the gear by
                // its command binding, which exists before the binding resolves.
                var settingsButton=Assert.Single(Buttons(main),b=>
                    System.Windows.Data.BindingOperations.GetBinding(b,Button.CommandProperty)?.Path.Path==nameof(MainViewModel.Settings));
                Assert.All(UiLanguage.Rows,row=>{
                    Assert.Equal(6,row.Length);
                    Assert.All(row,label=>Assert.False(string.IsNullOrWhiteSpace(label)));
                });
                foreach(bool light in new[]{true,false}){
                    App.Theme(light,persist:false);
                    var menu=main.CreateLanguageMenu();
                    menu.PlacementTarget=null;
                    menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Absolute;
                    menu.IsOpen=true;
                    try{
                        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                        menu.UpdateLayout();
                        Assert.Equal(6,menu.Items.Count);
                        Assert.Single(menu.Items.Cast<MenuItem>(),i=>i.IsChecked);
                        foreach(MenuItem item in menu.Items){
                            var flag=Assert.IsType<Image>(item.Icon);
                            Assert.Equal(30,flag.ActualWidth,1);
                            Assert.Equal(20,flag.ActualHeight,1);
                        }
                        var image=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),96,96,PixelFormats.Pbgra32);
                        image.Render(menu);
                        var encoder=new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image));
                        using var output=File.Create(Path.Combine(sourceRoot.FullName,"build",light?"flags-light.png":"flags-dark.png"));
                        encoder.Save(output);
                    }finally{menu.IsOpen=false;App.Theme(originalTheme,persist:false);}
                }
                var testOwner=new Window{Width=390,Height=200,ShowInTaskbar=false};
                testOwner.Show();
                foreach(bool accept in new[]{false,true}){
                    var prompt=new UpdatePrompt(testOwner,157);
                    prompt.ContentRendered+=(_,_)=>{
                        var button=accept?prompt.Install:prompt.Later;
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if(!accept && prompt.IsVisible)prompt.Close();
                    };
                    Assert.Equal(accept,prompt.ShowDialog()==true);
                }
                testOwner.Close();
                // Materialize ScrollViewer presenters before changing the application language.
                ((FrameworkElement)main.Content).Measure(new Size(main.Width-16,double.PositiveInfinity));
                var languageRoot=Directory.CreateTempSubdirectory();
                try{
                    for(int i=5;i>=0;i--){
                        main.SelectLanguage(i,languageRoot.FullName);
                        CheckLoginText(main,sourceRoot.FullName,i);
                        if(i!=0){
                            Assert.NotEqual("Đã kết thúc",UiLanguage.Text("Đã kết thúc"));
                            Assert.NotEqual("Đang hiển thị màn hình — có thể điều khiển",UiLanguage.Text("Đang hiển thị màn hình — có thể điều khiển"));
                            var stats=UiLanguage.TranslateVideoStats("H.264 1920×1080 · luồng giải mã · RTT chẩn đoán 60.7 ms");
                            Assert.DoesNotContain("luồng",stats);
                            Assert.DoesNotContain("chẩn đoán",stats);
                            Assert.Contains("60.7 ms",stats);
                        }
                        var header=(FrameworkElement)main.LanguageButton.Parent;
                        header.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        main.HostHeading.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        Assert.True(header.DesiredSize.Width+main.HostHeading.DesiredSize.Width<main.Width-28);
                        Assert.Equal(UiLanguage.Rows[172][i],main.LanguageButton.ToolTip);
                        Assert.Equal(i,UiLanguage.ReadIndex(languageRoot.FullName));
                        Assert.Equal(UiLanguage.Rows[1][i],main.HostHeading.Text);
                        Assert.Equal(UiLanguage.Rows[0][i],settingsButton.ToolTip);
                        Assert.Equal(UiLanguage.Rows[0][i],System.Windows.Automation.AutomationProperties.GetName(settingsButton));
                    }
                    File.WriteAllText(Path.Combine(languageRoot.FullName,"language.txt"),"unknown");
                    Assert.Equal(0,UiLanguage.ReadIndex(languageRoot.FullName));
                }finally{languageRoot.Delete(true);}
                Assert.Null(main.FindName("UpdateButton"));
                Assert.Equal(Visibility.Collapsed,main.RestartNotice.Visibility);
                Assert.Equal("Cài đặt",settingsButton.ToolTip);
                Assert.DoesNotContain(Buttons(main),b=>Equals(b.Content,"Lưu báo cáo lỗi"));
                bool mainClosed=false;main.Closed+=(_,_)=>mainClosed=true;main.Close();Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Assert.True(mainClosed);
                window=new SharingWindow(model);window.Show();
                Assert.False(window.ShowInTaskbar);Assert.Equal(ResizeMode.NoResize,window.ResizeMode);
                Assert.False(window.IsExpanded);Assert.True(window.Topmost);
                window.ExpandChat();Assert.True(window.IsExpanded);
                Assert.Equal("\uE921",((Button)window.FindName("PanelToggle")).Content);
                Assert.False(model.Chat.Ready);Assert.False(model.Chat.Send.CanExecute(null));
                // Exercise the production Chat binding, not an overridden test context.
                var editor=Descendants(window).OfType<TextBox>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ChatDraft");
                model.Chat.SetPermission(true);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Assert.False(editor.IsEnabled);
                model.Chat.SetReady(true);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Assert.True(editor.IsEnabled);
                model.Chat.SetReady(false);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Assert.False(editor.IsEnabled);
                var previewRoot=new DirectoryInfo(AppContext.BaseDirectory);while(previewRoot is not null&&!File.Exists(Path.Combine(previewRoot.FullName,"AGENTS.md")))previewRoot=previewRoot.Parent;
                Assert.NotNull(previewRoot);var previews=Path.Combine(previewRoot!.FullName,"artifacts","desktop","session-dock-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(previews);
                void Capture(string name){Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);window.UpdateLayout();var image=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);image.Render(window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(Path.Combine(previews,name+".png"));png.Save(file);}
                // Collapse animates content opacity for 140 ms; wait for it to settle
                // before asserting on visibility or capturing the preview.
                void Settle(){var until=DateTime.UtcNow.AddMilliseconds(350);while(DateTime.UtcNow<until){Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Thread.Sleep(10);}}
                var screenshotTheme=App.IsLight;App.Theme(true,persist:false);Capture("expanded-chat-locked");
                // Pinned by default. A passive collapse must not hide it, but minus still works.
                window.CollapsePanel();Assert.True(window.IsExpanded);
                window.PanelToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Settle();
                Assert.False(window.IsExpanded);Capture("compact");App.Theme(screenshotTheme,persist:false);
                File.WriteAllText(Path.Combine(previewRoot.FullName,".tools","session-dock-preview-root.txt"),previews);
                window.Close();Settle();Assert.True(window.IsVisible);
                window.ExpandChat();((Button)window.FindName("PanelToggle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Settle();
                Assert.False(window.IsExpanded);Assert.True(window.IsVisible);
                window.ExpandChat();((Button)window.FindName("CloseDockButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Settle();
                Assert.False(window.IsExpanded);Assert.Equal(WindowState.Normal,window.WindowState);Assert.False(window.IsVisible);Assert.True(window.Topmost);
                Assert.Equal("\uE710",((Button)window.FindName("PanelToggle")).Content);Assert.True(window.Width<=210);
                Assert.DoesNotContain(Descendants(window).OfType<Button>(), b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="StopSharing");
                Assert.Equal(status,model.Status); // Old X handler called DisconnectAsync here.
                var tray=(System.Windows.Forms.NotifyIcon)typeof(SharingWindow).GetField("trayIcon",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
                Assert.True(tray.Visible);
                typeof(System.Windows.Forms.NotifyIcon).GetMethod("OnMouseClick",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(tray,[new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left,1,0,0,0)]);
                Settle();Assert.True(window.IsVisible);Assert.True(window.IsExpanded);Assert.False(tray.Visible);
                window.WindowState=WindowState.Normal;
                Assert.True(window.Topmost);Assert.Equal(status,model.Status);
                bool closed=false;window.Closed+=(_,_)=>closed=true;
                window.CloseFromEngine();Assert.True(closed);
                // Repeated viewer lifecycles must not retain subscribers on the
                // long-lived model. Real windows/native child HWNDs, no engine/input.
                var subscribers=typeof(Observable).GetField("PropertyChanged",BindingFlags.NonPublic|BindingFlags.Instance)!;
                int Count()=>((Delegate?)subscribers.GetValue(model))?.GetInvocationList().Length??0;
                int baseline=Count();
                int ChatCount()=>((Delegate?)subscribers.GetValue(model.Chat))?.GetInvocationList().Length??0;
                int chatBaseline=ChatCount();
                for(int i=0;i<12;i++) {
                    var viewer=new ViewerWindow(model);viewer.Show();
                    if(i==0){
                        viewer.WindowStartupLocation=WindowStartupLocation.Manual;viewer.Left=20;viewer.Top=20;viewer.Width=640;viewer.Height=440;
                        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                        var screenDock=Application.Current.Windows.OfType<SharingWindow>().Single();
                        var origin=screenDock.PointToScreen(new Point(0,0));
                        Assert.Null(screenDock.Owner);
                        // ShowInTaskbar=false may use WPF's own hidden helper;
                        // it must never be owned by the remote video window.
                        Assert.NotEqual(new System.Windows.Interop.WindowInteropHelper(viewer).Handle,new System.Windows.Interop.WindowInteropHelper(screenDock).Owner);
                        viewer.Left=150;viewer.Top=100;viewer.Width=700;viewer.Height=480;
                        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                        Assert.Equal(origin,screenDock.PointToScreen(new Point(0,0)));
                        viewer.Hide();Assert.True(screenDock.IsVisible);Assert.Equal(origin,screenDock.PointToScreen(new Point(0,0)));viewer.Show();
                        var compactButton=(Button)screenDock.FindName("CompactToggle");
                        Assert.Equal(compactButton.IsMouseOver || compactButton.IsKeyboardFocused ? 72d : 32d,screenDock.Width);
                        Assert.Equal(42d,screenDock.Height);
                        Assert.False(Buttons(screenDock).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="CloseChat").IsVisible);
                        Assert.DoesNotContain(Buttons(viewer),b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="MinimizeViewer");
                        var minimize=(Button)viewer.FindName("CaptionMinimize");
                        minimize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Assert.Equal(WindowState.Minimized,viewer.WindowState);
                        var dock=Application.Current.Windows.OfType<SharingWindow>().Single();Assert.True(dock.IsVisible);Assert.False(dock.IsExpanded);
                        viewer.OpenSessionPanel();Assert.True(dock.IsExpanded);Assert.Equal(WindowState.Minimized,viewer.WindowState);
                        // Return-to-video and F1 collapse checks run with pinning off.
                        dock.PinButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Buttons(dock).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="OpenSession").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(WindowState.Normal,viewer.WindowState);
                        // F1 toggles the compact panel locally and is never forwarded.
                        var source=PresentationSource.FromVisual(viewer);Assert.NotNull(source);
                        void F1(bool down)=>viewer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source!,0,Key.F1){RoutedEvent=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent});
                        Assert.False(dock.IsExpanded);
                        F1(true);Assert.True(dock.IsExpanded);F1(false);
                        F1(true);Assert.False(dock.IsExpanded);F1(false);
                        var full=Buttons(viewer).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ToggleFullscreen");
                        full.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.True(viewer.Topmost);Assert.Equal(ResizeMode.NoResize,viewer.ResizeMode);
                        Assert.Equal(SystemParameters.PrimaryScreenHeight,viewer.ActualHeight,1);
                        minimize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));viewer.RestoreFromDock();Assert.True(viewer.Topmost);Assert.Equal(WindowStyle.None,viewer.WindowStyle);
                        full.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(WindowStyle.None,viewer.WindowStyle);Assert.Equal(WindowState.Normal,viewer.WindowState);
                    }
                    viewer.CloseFromEngine();
                    Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                    Assert.True(Count()<=baseline,$"Viewer cycle {i+1} retained model subscribers: baseline {baseline}, current {Count()}");
                    Assert.True(ChatCount()<=chatBaseline,"Dock retained chat subscriptions after viewer close");
                    Assert.Empty(Application.Current.Windows.OfType<SharingWindow>());
                }
                // Real child HWND lifecycle only: no engine, consent or input.
                var firstTab=new RemoteSession(new string('B',24),"first fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
                var secondTab=new RemoteSession(new string('C',24),"second fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
                model.Sessions.Add(firstTab);model.SelectedSession=firstTab;
                var multiViewer=new ViewerWindow(model);multiViewer.Show();
                var firstSurface=multiViewer.AddSessionAsync(firstTab);Settle();
                Assert.True(firstSurface.IsCompletedSuccessfully);Assert.NotEqual(nint.Zero,firstSurface.Result);
                multiViewer.WindowState=WindowState.Minimized;
                model.Sessions.Add(secondTab);model.SelectedSession=secondTab;
                multiViewer.RestoreFromDock();
                var secondSurface=multiViewer.AddSessionAsync(secondTab);Settle();
                Assert.True(secondSurface.IsCompletedSuccessfully);Assert.NotEqual(nint.Zero,secondSurface.Result);
                Assert.NotEqual(firstSurface.Result,secondSurface.Result);
                Assert.Same(firstSurface,multiViewer.AddSessionAsync(firstTab));
                model.SelectedSession=firstTab;Settle();model.SelectedSession=secondTab;Settle();
                Assert.Same(secondSurface,multiViewer.AddSessionAsync(secondTab));
                multiViewer.RemoveSession(secondTab);model.Sessions.Remove(secondTab);model.SelectedSession=firstTab;Settle();
                Assert.Same(firstSurface,multiViewer.AddSessionAsync(firstTab));
                multiViewer.RemoveSession(firstTab);model.Sessions.Clear();model.SelectedSession=null;multiViewer.CloseFromEngine();Settle();
                firstTab.CloseAsync().GetAwaiter().GetResult();secondTab.CloseAsync().GetAwaiter().GetResult();
                var probe=new NativeEngine();var engineField=typeof(RemoteSession).GetField("engine",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var eventHandler=typeof(RemoteSession).GetMethod("OnEngineEvent",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var remote=new RemoteSession(new string('A',24),"Fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
                engineField.SetValue(remote,probe);
                try {
                    eventHandler.Invoke(remote,[probe,JsonSerializer.SerializeToElement(new{type="permission",permission="view-only",chatAllowed=true,inputEpoch=1})]);
                    Assert.False(remote.Chat.Ready);Assert.Contains("Đang mở",remote.Chat.Status);
                    eventHandler.Invoke(remote,[probe,JsonSerializer.SerializeToElement(new{type="chat-state",ready=true,chatEpoch=1})]);Assert.True(remote.Chat.Ready);
                    Assert.False(model.Chat.Ready);
                    void State(string state)=>eventHandler.Invoke(remote,[probe,JsonSerializer.SerializeToElement(new{type="state",state})]);
                    State("AwaitingApproval");Assert.Contains("chấp thuận",remote.Status);
                    eventHandler.Invoke(remote,[probe,JsonSerializer.SerializeToElement(new{type="failure",code="tls-pin"})]);
                    Assert.Equal(ConnectionFailure.Message("tls-pin"),remote.Status);
                    State("Negotiating");
                    eventHandler.Invoke(remote,[probe,JsonSerializer.SerializeToElement(new{type="connection",relay=true})]);
                    Assert.Contains("TURN",remote.ConnectionPath);
                    State("Suspended");Assert.DoesNotContain("TURN",remote.ConnectionPath);State("Backoff");State("AwaitingApproval");
                    Assert.Contains("khôi phục",remote.Status);Assert.DoesNotContain("chấp thuận",remote.Status);
                }finally{engineField.SetValue(remote,null);remote.CloseAsync().GetAwaiter().GetResult();probe.DisposeAsync().GetAwaiter().GetResult();}
                MultiSessionChecks.Run(model);
                var enrollmentField=typeof(MainViewModel).GetField("enrollment",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var passwordField=typeof(MainViewModel).GetField("password",BindingFlags.NonPublic|BindingFlags.Instance)!;
                enrollmentField.SetValue(model,new Enrollment(new string('A',24),"1234",DateTimeOffset.UtcNow.AddSeconds(89),DateTimeOffset.UtcNow.AddSeconds(90),"host","host-token","viewer","viewer-token","12345678",true));
                passwordField.SetValue(model,"1234");
                Assert.Empty(model.PasswordExpiryText);
                Assert.Equal("1234",model.PasswordDisplay);
                passwordField.SetValue(model,"");enrollmentField.SetValue(model,null);
                // A pre-engine enrollment failure must be exportable too.
                var failureRoot=Path.Combine(Path.GetTempPath(),"ThreeTViewStartup-"+Guid.NewGuid().ToString("N"));
                var failureModel=new MainViewModel(failureRoot,Dispatcher.CurrentDispatcher);
                try {
                    typeof(MainViewModel).GetField("store",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(failureModel,new LocalStore(failureRoot));
                    typeof(MainViewModel).GetMethod("Failed",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(failureModel,[new HttpRequestException(HttpRequestError.NameResolutionError,"SECRET")]);
                    ((Task)typeof(MainViewModel).GetField("connectionDiagnosticWrite",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(failureModel)!).GetAwaiter().GetResult();
                    Assert.Contains("connection-dns",failureModel.Status);Assert.DoesNotContain("SECRET",failureModel.Status);
                    var destination=Path.Combine(failureRoot,"support.zip");SupportReport.Save(failureRoot,destination);
                    using var zip=ZipFile.OpenRead(destination);using var reader=new StreamReader(zip.GetEntry("session-1.jsonl")!.Open());
                    var text=reader.ReadToEnd();Assert.Contains("connection-dns",text);Assert.DoesNotContain("SECRET",text);
                }finally{
                    failureModel.DisposeAsync().GetAwaiter().GetResult();
                    var resolved=Path.GetFullPath(failureRoot);if(!resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Fixture cleanup scope rejected");
                    Directory.Delete(resolved,true);
                }
            }catch(Exception error){failure=error;}
            finally {
                window?.CloseFromEngine();
                model?.DisposeAsync().GetAwaiter().GetResult();
                application?.Shutdown();
            }
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)),"Sharing/chat UI fixture did not complete");
        if(failure is not null)ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root){foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()){yield return child;foreach(var nested in Descendants(child))yield return nested;}}
}
