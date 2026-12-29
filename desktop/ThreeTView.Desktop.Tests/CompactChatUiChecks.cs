using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Actual WPF rendering/controls with synthetic content; no capture, enrollment,
// Host approval or OS input injection. Scale renders are not physical DPI tests.
internal static class CompactChatUiChecks {
    public static void Run(){
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,"AGENTS.md")))root=root.Parent;Assert.NotNull(root);
        var output=Path.Combine(root!.FullName,"artifacts","desktop","compact-chat-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(output);
        using var workspace=new ChatWorkspaceViewModel();var a=new ChatViewModel(_=>Task.CompletedTask);var b=new ChatViewModel(_=>Task.CompletedTask);a.SetReady(true);b.SetReady(true);
        a.Files=new(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);a.Files.SetReady(true);
        var stopped=0;var stoppedB=0;workspace.Upsert("a","Máy A · dữ liệu thử UI",a,new ActionCommand(()=>++stopped));workspace.Upsert("b","Máy B · dữ liệu thử UI",b,new ActionCommand(()=>{++stopped;++stoppedB;}));
        var anchor=new Window{Width=820,Height=620,Left=40,Top=40,Content=new Border{Background=Brushes.SlateGray,Child=new TextBlock{Text="Vùng video giả lập kiểm tra bố cục · KHÔNG phải desktop từ xa",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(20)}}};
        // Keep the synthetic transcript open while Windows may move focus during
        // DPI renders. The explicit collapse button below must work even pinned.
        new ThreeTView.Desktop.Services.DockPreferences{Pinned=true}.Save(output);
        Assert.True(ThreeTView.Desktop.Services.DockPreferences.Load(output).Pinned);
        var dock=new SharingWindow(null,anchor,workspace:workspace,preferencesRoot:output);var oldTheme=App.IsLight;
        try{
            anchor.Show();dock.Show();Pump();var bounds=new Rect(anchor.Left,anchor.Top,anchor.ActualWidth,anchor.ActualHeight);dock.ExpandChat();Pump();
            Assert.InRange(dock.ActualWidth,289,291);Assert.InRange(dock.ActualHeight,335,400);
            var panel=Find<ChatWorkspacePanel>(dock);var recipients=Find<ListBox>(panel,item=>AutomationProperties.GetAutomationId(item)=="ChatRecipients");
            Assert.Same(a,workspace.SelectedChat);a.Add(false,"Xin chào! Bạn kiểm tra giúp tài liệu nhé.");a.Add(true,"Mình đang kiểm tra, cảm ơn bạn.",21);a.Delivered(21);
            foreach(var light in new[]{true,false}){App.Theme(light,persist:false);Pump();Capture(dock,Path.Combine(output,$"transcript-{(light?"light":"dark")}.png"),1);}
            a.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId="ui-example",name="Huong-dan.pdf",size=1048576,direction="out"}));
            a.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-complete",transferId="ui-example",direction="out",size=1048576,verified=true}));Pump();
            foreach(var light in new[]{true,false}){
                App.Theme(light,persist:false);Pump();
                foreach(var scale in new[]{1.0,1.25,1.5,2.0}){
                    Capture(dock,Path.Combine(output,$"chat-{(light?"light":"dark")}-{scale*100:0}.png"),scale);
                }
            }
            ClickRecipient(recipients,workspace.Recipients.Single(item=>Equals(item.Key,"b")));Pump();Assert.Same(b,workspace.SelectedChat);Assert.Empty(b.History);
            Assert.DoesNotContain(workspace.Recipients,item=>item.IsAll);
            Assert.DoesNotContain(recipients.Items.OfType<ChatRecipient>(),item=>item.IsAll);
            Assert.True(Find<ChatPanel>(panel).IsVisible);
            workspace.Select("a");Pump();
            Find<Button>(dock,item=>AutomationProperties.GetAutomationId(item)=="ToggleSessionPanel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Assert.False(dock.IsExpanded);Assert.True(dock.IsVisible);Assert.Equal(0,stopped);
            a.Add(false,"Tin mới lúc thu gọn");Assert.True(workspace.BadgeCount>0);dock.ExpandChat();Pump();
            Assert.Equal(bounds,new Rect(anchor.Left,anchor.Top,anchor.ActualWidth,anchor.ActualHeight));Assert.Equal(0,stopped);
            workspace.Select("a");Assert.Equal(0,stopped);
            var rowB=(ListBoxItem)recipients.ItemContainerGenerator.ContainerFromItem(workspace.Recipients.Single(item=>Equals(item.Key,"b")));
            var stopB=Find<Button>(rowB,item=>AutomationProperties.GetAutomationId(item)=="DisconnectChatRecipient");
            var cross=Find<System.Windows.Shapes.Path>(stopB);
            var center=cross.TranslatePoint(new Point(cross.ActualWidth/2,cross.ActualHeight/2),stopB);
            Assert.InRange(Math.Abs(center.X-stopB.ActualWidth/2),0,0.75);
            Assert.InRange(Math.Abs(center.Y-stopB.ActualHeight/2),0,0.75);
            Assert.True(dock.UseLayoutRounding && dock.SnapsToDevicePixels);
            Assert.Equal(TextFormattingMode.Display,TextOptions.GetTextFormattingMode(dock));
            stopB.Command.Execute(null);Assert.Equal(1,stoppedB);Assert.Equal(1,stopped);Assert.Same(a,workspace.SelectedChat);
            a.SetPeerComputerName("DESKTOP-A");Pump();Assert.Contains("DESKTOP-A",workspace.Recipients.Single(item=>Equals(item.Key,"a")).Name);

            File.WriteAllText(Path.Combine(output,"README.txt"),"Actual production WPF rendering with SYNTHETIC fixture text/file completion. No real desktop/network/file acceptance. 100/125/150/200% bitmap renders; physical per-monitor DPI remains UNVERIFIED. Anchor bounds unchanged on expand/collapse/close-chat.");
            File.WriteAllText(Path.Combine(root.FullName,".tools","compact-chat-preview-root.txt"),output);
        }finally{dock.CloseFromEngine();anchor.Close();App.Theme(oldTheme,persist:false);Pump();}
    }
    internal static void GroupFilesLeaveRoomForConversation(){
        using var workspace=new ChatWorkspaceViewModel();
        var stopped=new List<string>();
        foreach(var name in new[]{"A","B"}){
            var chat=new ChatViewModel(_=>Task.CompletedTask){SendRoomCopy=(_,_,_)=>Task.CompletedTask};
            chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
            chat.Files=new(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
            chat.Files.SetReady(true);
            workspace.Upsert(name,name,chat,new ActionCommand(()=>stopped.Add(name)),incoming:true);
            for(int i=0;i<8;i++)chat.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId=$"file-{i}",name=$"report-{i}.pdf",size=20,direction="in",inGroup=true}));
        }
        workspace.Selected=workspace.All;
        var panel=new ChatWorkspacePanel{DataContext=workspace};
        var window=new Window{Width=290,Height=340,Content=panel};
        try{
            window.Show();Pump();
            var list=Find<ListBox>(panel,item=>AutomationProperties.GetAutomationId(item)=="ChatRecipients");
            var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(workspace.All);
            var ticker=Find<GroupNameTicker>(row);
            var emptySize=new Size(ticker.ActualWidth,row.ActualHeight);
            workspace.All.SetGroupUnread(10);Pump();
            Assert.Equal(emptySize,new Size(ticker.ActualWidth,row.ActualHeight));
            workspace.All.SetGroupUnread(0);Pump();
            Assert.Equal(emptySize,new Size(ticker.ActualWidth,row.ActualHeight));
            var history=Find<ListBox>(panel,x=>x.Name=="BroadcastHistory");
            var composer=Find<TextBox>(panel,x=>x.Name=="BroadcastEditor");
            foreach(var message in new[]{new BroadcastMessage("👍"),new BroadcastMessage("👍","B")}){
                workspace.RoomConversation.Add(message);
                history.ScrollIntoView(message);Pump();
                var item=(ListBoxItem)history.ItemContainerGenerator.ContainerFromItem(message);
                var sender=Find<TextBlock>(item,x=>x.Name=="SenderLabel");
                Assert.Equal(!message.Local,sender.IsVisible);
                Assert.Equal(message.Local?"":"B",sender.Text);
                var like=Find<System.Windows.Shapes.Path>(item,x=>x.Name=="Like");
                Assert.True(like.IsVisible);
                Assert.IsType<RadialGradientBrush>(like.Fill);
                workspace.RoomConversation.Remove(message);Pump();
            }
            history.ScrollIntoView(history.Items[0]);Pump();
            Assert.Equal(2,history.Items.OfType<GroupFileMessage>().Count());
            Assert.True(history.IsVisible && composer.IsVisible);
            var fileRow=Find<TransferBubble>(history);
            Assert.Equal(42d,fileRow.ActualHeight);
            var receive=Find<Button>(fileRow,b=>AutomationProperties.GetAutomationId(b)=="AcceptTransfer");
            var decline=Find<Button>(fileRow,b=>AutomationProperties.GetAutomationId(b)=="RejectTransfer");
            Assert.True(receive.IsVisible && decline.IsVisible);
            Assert.Equal(26d,receive.ActualHeight);
            Assert.Equal(receive.ActualHeight,decline.ActualHeight);
            Assert.Equal(decline.ActualWidth,decline.ActualHeight);
            Capture(window,Path.Combine(Path.GetTempPath(),"3tviewer-transfer-111.png"),1);
            foreach(var member in workspace.Members)
                foreach(var card in member.Chat.Files!.Transfers)
                    member.Chat.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-complete",transferId=card.Id,direction="in"}));
            Pump();
            Assert.All(workspace.Members,member=>Assert.False(member.Chat.Files!.GroupFilesActive));

            Assert.True(history.IsVisible);
            Assert.True(composer.IsVisible);
            var members=(ContentControl)panel.FindName("MemberCard");
            var lower=(Button)panel.FindName("MemberButton");
            foreach(var anchor in new[]{lower}){
                Assert.True(anchor.IsVisible);
                var point=anchor.TranslatePoint(new Point(anchor.ActualWidth/2,anchor.ActualHeight/2),panel);
                var hit=Assert.IsAssignableFrom<DependencyObject>(panel.InputHitTest(point));
                Assert.True(hit==anchor || anchor.IsAncestorOf(hit));
                anchor.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=UIElement.MouseEnterEvent});Pump();
                Assert.True(members.IsVisible);
                Assert.Same(window,Window.GetWindow(members));
                Assert.Equal(3,Find<ItemsControl>(members).Items.Count);
                anchor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Assert.True(members.IsVisible);
                anchor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Assert.False(members.IsVisible);
                Assert.Empty(stopped);
            }
            lower.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Capture(window,Path.Combine(Path.GetTempPath(),"3tviewer-members-115.png"),1);
            var disconnect=Find<Button>(members,b=>b.IsVisible && AutomationProperties.GetName(b).EndsWith(" A",StringComparison.Ordinal));
            disconnect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Assert.Equal(new[]{"A"},stopped);
            var personal=new ChatViewModel(_=>Task.CompletedTask);
            personal.SetReady(true);
            workspace.Upsert("C","C",personal,incoming:false);
            workspace.Selected=workspace.All;Pump();
            Rect Bounds(FrameworkElement element)=>new(element.TranslatePoint(new Point(),panel),element.RenderSize);
            var historyBounds=Bounds(history);
            var editorBounds=Bounds(composer);
            for(int i=0;i<2;i++){
                workspace.Select("C");Pump();
                Assert.True(lower.IsVisible);
                Assert.Equal(historyBounds,Bounds(Find<ListBox>(panel,x=>x.Name=="Lines")));
                Assert.Equal(editorBounds,Bounds(Find<TextBox>(panel,x=>x.Name=="DraftEditor")));
                workspace.Selected=workspace.All;Pump();
                Assert.True(lower.IsVisible);
                Assert.Equal(historyBounds,Bounds(history));
                Assert.Equal(editorBounds,Bounds(composer));
            }
        }finally{window.Close();}
    }
    private static void ClickRecipient(ListBox list,object value){
        list.UpdateLayout();var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(value);Assert.True(row.Focusable);
        row.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonDownEvent});
        Assert.Same(value,list.SelectedItem);
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.SystemIdle);
    private static void Capture(Window window,string path,double scale){var image=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth*scale),(int)Math.Ceiling(window.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);image.Render(window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(path);png.Save(file);}
    private static T Find<T>(DependencyObject root,Func<T,bool>? test=null) where T:DependencyObject {
        if(root is T item&&(test is null||test(item)))return item;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);++i){try{return Find<T>(VisualTreeHelper.GetChild(root,i),test);}catch(InvalidOperationException){}}
        throw new InvalidOperationException("Fixture element not found: "+typeof(T).Name);
    }
}