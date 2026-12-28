using System.IO;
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
// UI fixture only: no enrollment, actual Host approval, capture or SendInput.
internal static class ChatPresentationChecks {
    public static void Run(){
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,"AGENTS.md")))root=root.Parent;
        Assert.NotNull(root);var previews=Path.Combine(root!.FullName,"artifacts","desktop","chat-bubbles-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(previews);
        RunOne(false,previews);RunOne(true,previews);
        File.WriteAllText(Path.Combine(root.FullName,".tools","chat-bubbles-preview-root.txt"),previews);
    }
    private static void RunOne(bool docked,string previews){
        MainViewModel? shell=docked?new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-bubble-fixture"),Dispatcher.CurrentDispatcher):null;
        var model=shell?.Chat??new ChatViewModel(_=>Task.CompletedTask);model.SetReady(true);
        Window window=docked?new SharingWindow(shell!):new ChatWindow(model);
        ChatViewModel? replacement=null;var oldTheme=App.IsLight;
        try{
            window.Show();if(window is SharingWindow dock)dock.ExpandChat();Pump();
            var panel=Find<ChatPanel>(window);var lines=Find<ListBox>(panel);var scroll=Find<ScrollViewer>(lines);
            model.Add(false,"Xin chào, bạn thấy màn hình chưa?");model.Add(true,"Có rồi, mình đang xem nhé 👍");Pump();
            var incoming=Bubble(lines,0);var outgoing=Bubble(lines,1);
            // Two-sided conversation: peer bubbles hug the left, our own hug the
            // right, and the tint differs so the side reads at a glance.
            Assert.Equal(HorizontalAlignment.Left,incoming.HorizontalAlignment);Assert.Equal(HorizontalAlignment.Right,outgoing.HorizontalAlignment);
            Assert.Equal("Đối tác: Xin chào, bạn thấy màn hình chưa?",AutomationProperties.GetName((ListBoxItem)lines.ItemContainerGenerator.ContainerFromIndex(0)));
            Assert.Equal("Bạn: Có rồi, mình đang xem nhé 👍",AutomationProperties.GetName((ListBoxItem)lines.ItemContainerGenerator.ContainerFromIndex(1)));
            foreach(bool light in new[]{true,false}){
                App.Theme(light,persist:false);Pump();
                Assert.NotEqual(((SolidColorBrush)incoming.Background).Color,((SolidColorBrush)outgoing.Background).Color);
                Capture(window,Path.Combine(previews,$"{(docked?"dock":"window")}-{(light?"light":"dark")}.png"));
            }
            Assert.True(Find<SelectableMessage>(outgoing,t=>t.Name=="Body").IsVisible);
            Assert.False(Find<System.Windows.Shapes.Path>(outgoing,p=>p.Name=="Like").IsVisible);
            model.SetReady(false);model.SetReady(true);
            model.Add(false,"👍");model.Add(true,"👍");Pump();
            foreach(var index in new[]{0,1}){
                var bubble=Bubble(lines,index);
                var like=Find<System.Windows.Shapes.Path>(bubble,p=>p.Name=="Like");
                Assert.True(like.IsVisible);
                Assert.Equal(25d,like.ActualWidth);
                Assert.False(Find<SelectableMessage>(bubble,t=>t.Name=="Body").IsVisible);
            }
            foreach(bool light in new[]{true,false}){
                App.Theme(light,persist:false);Pump();
                Capture(window,Path.Combine(previews,$"like-{(docked?"dock":"window")}-{(light?"light":"dark")}.png"));
            }
            model.SetReady(false);model.SetReady(true);
            for(int i=0;i<60;++i)model.Add(true,$"Tin gửi {i}: "+new string('x',180));
            Pump();Bottom(scroll);
            for(int i=0;i<60;++i)model.Add(true,"Nội dung lặp lại");Pump();Bottom(scroll);
            model.Add(true,string.Join('\n',Enumerable.Repeat("Dòng dài kiểm tra xuống dòng",40))+"\nDÒNG CUỐI CÙNG");Pump();Bottom(scroll);
            var last=(ListBoxItem)lines.ItemContainerGenerator.ContainerFromIndex(lines.Items.Count-1);
            Assert.NotNull(last);Assert.True(last.ActualHeight>scroll.ViewportHeight);
            Assert.InRange(last.TranslatePoint(new Point(0,last.ActualHeight),scroll).Y,0.1,scroll.ActualHeight+3);
            void BrowseOld(){lines.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=UIElement.PreviewMouseWheelEvent});scroll.ScrollToHome();Pump();Assert.True(scroll.VerticalOffset<scroll.ScrollableHeight/2);}
            BrowseOld();double before=scroll.VerticalOffset;
            model.Add(false,"Tin mới khi đang đọc tin cũ");Pump();Assert.InRange(Math.Abs(scroll.VerticalOffset-before),0,2);
            var latest=Find<Button>(panel,b=>AutomationProperties.GetAutomationId(b)=="ChatLatest");Assert.Equal(Visibility.Visible,latest.Visibility);
            latest.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Bottom(scroll);Assert.Equal(Visibility.Collapsed,latest.Visibility);
            model.Add(false,"Tin nhận tự cuộn khi đang ở cuối");Pump();Bottom(scroll);
            Bubble(lines,lines.Items.Count-1).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent});
            model.Add(false,"Nhấp bong bóng không được tắt tự cuộn");Pump();Bottom(scroll);
            lines.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=UIElement.PreviewMouseWheelEvent});
            model.Add(false,"Cuộn xuống khi ở cuối vẫn theo tin mới");Pump();Bottom(scroll);
            BrowseOld();model.Add(true,"Tin mình gửi luôn hiện ở cuối");Pump();Bottom(scroll);
            if(window is SharingWindow compact)compact.CollapsePanel();else window.Hide();
            model.Add(false,"Tin đến khi khung đang thu gọn");Pump();
            if(window is SharingWindow expanded)expanded.ExpandChat();else window.Show();Pump();Bottom(scroll);
            for(int i=0;i<220;++i)model.Add(i%2==0,$"Kiểm tra giới hạn {i}");Pump();Assert.Equal(200,model.Messages.Count);Bottom(scroll);
            model.Add(true,"Callback cũ phải bị hủy khi hết phiên");model.SetReady(false);model.SetReady(true);model.Add(false,"Phiên mới");Pump();Assert.Single(lines.Items);Bottom(scroll);
            // Rebinding must detach collection/property callbacks and invalidate
            // queued scroll operations from the previous model.
            model.Add(true,"Đang chờ layout cũ");replacement=new ChatViewModel(_=>Task.CompletedTask);replacement.SetReady(true);panel.DataContext=replacement;
            replacement.Add(false,"Mô hình mới");model.Add(true,"Không được hiện lại");Pump();
            Assert.Single(lines.Items);Assert.Equal("Mô hình mới",((ChatLine)lines.Items[0]).Text);
        }finally{
            if(window is SharingWindow dock)dock.CloseFromEngine();else window.Close();
            model.SetReady(false);replacement?.SetReady(false);shell?.DisposeAsync().GetAwaiter().GetResult();App.Theme(oldTheme,persist:false);Pump();
        }
    }
    private static Border Bubble(ListBox lines,int index){var item=(ListBoxItem)lines.ItemContainerGenerator.ContainerFromIndex(index);Assert.NotNull(item);return Find<Border>(item,b=>AutomationProperties.GetAutomationId(b)=="ChatBubble");}
    private static void Bottom(ScrollViewer scroll){Assert.True(scroll.ScrollableHeight-scroll.VerticalOffset<=2,$"Scroll offset={scroll.VerticalOffset}, end={scroll.ScrollableHeight}");}
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.SystemIdle);
    private static void Capture(Window window,string path){window.UpdateLayout();var image=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);image.Render(window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(path);png.Save(file);}
    private static T Find<T>(DependencyObject root,Func<T,bool>? predicate=null) where T:DependencyObject{
        if(root is T match&&(predicate is null||predicate(match)))return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);++i){try{return Find(VisualTreeHelper.GetChild(root,i),predicate);}catch(KeyNotFoundException){}}
        throw new KeyNotFoundException(typeof(T).Name);
    }
}
