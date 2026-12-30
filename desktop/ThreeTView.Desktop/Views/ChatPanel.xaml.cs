using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
public sealed class SenderBrush:System.Windows.Data.IMultiValueConverter {
    // Use the same hue in two tones for incoming/outgoing bubbles and theme changes.
    static SolidColorBrush[] Make(params string[] colors)=>colors.Select(hex=>{
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();return brush;
    }).ToArray();
    static readonly SolidColorBrush[] dark=Make("#00487F","#61278D","#006047","#A1234A","#855000","#2842A0","#8D3512");
    static readonly SolidColorBrush[] light=Make("#C8F6FF","#F0DDFF","#B9FFE0","#FFDDE9","#FFF0A8","#DAE5FF","#FFDEC3");
    public object Convert(object[] values,Type targetType,object parameter,System.Globalization.CultureInfo culture){
        var c=values[1] is SolidColorBrush brush?brush.Color:Colors.White;
        int index=values[0] is int n && n>=0 && n<SenderPalette.Count?n:0;
        return (c.R*299+c.G*587+c.B*114<145000?light:dark)[index];
    }
    public object[] ConvertBack(object value,Type[] targets,object parameter,System.Globalization.CultureInfo culture)=>throw new NotSupportedException();
}
public partial class ChatPanel:UserControl {
    private System.Windows.Controls.Primitives.Popup? reactionPicker;
    private void ReactionHover(object sender,MouseEventArgs e)=>ShowReactions(sender);
    private void ReactionClick(object sender,RoutedEventArgs e){
        e.Handled=true;
        ShowReactions(sender);
    }
    private static ListBoxItem? FindMessageRow(DependencyObject child){
        for(DependencyObject? node=child;node!=null;node=VisualTreeHelper.GetParent(node))
            if(node is ListBoxItem row)return row;
        return null;
    }
    private void ShowReactions(object sender){
        if(sender is not Button button||button.DataContext is not ChatLine line||!line.CanReact)return;
        if(reactionPicker?.PlacementTarget==button)return;
        if(reactionPicker!=null)reactionPicker.IsOpen=false;
        var strip=new StackPanel{Orientation=Orientation.Horizontal};
        var popup=new System.Windows.Controls.Primitives.Popup{
            PlacementTarget=button,Placement=PlacementMode.Custom,
            CustomPopupPlacementCallback=(size,target,_)=>{
                // Popup and chat can use different scales. Anchor to the nearest emoji centre.
                var dpi=VisualTreeHelper.GetDpi(button);
                double inset=25.5*dpi.DpiScaleX; // shadow margin + padding + half a choice
                double x=target.Width/2-(line.IsLocal?size.Width-inset:inset);
                double trim=5*dpi.DpiScaleY;
                return new[]{
                    new CustomPopupPlacement(new Point(x,trim-size.Height),PopupPrimaryAxis.Horizontal),
                    new CustomPopupPlacement(new Point(x,target.Height-trim),PopupPrimaryAxis.Horizontal)
                };
            },
            AllowsTransparency=true,StaysOpen=true,PopupAnimation=System.Windows.Controls.Primitives.PopupAnimation.None,
            Child=new Border{Background=new SolidColorBrush(Color.FromArgb(235,255,255,255)),BorderThickness=default,
                CornerRadius=new CornerRadius(19),Padding=new Thickness(4),Margin=new Thickness(6),
                Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.SteelBlue,BlurRadius=9,ShadowDepth=2,Opacity=.2},Child=strip}
        };
        for(int i=0;i<ChatLine.Emojis.Length;i++){
            int n=i+1;
            var icon=new ReactionFace{Kind=n,Width=19,Height=19};
            var b=new Button{Content=icon,FontFamily=new FontFamily("Segoe UI Emoji"),FontSize=18,
                Template=(ControlTemplate)FindResource("ReactionChoice"),Margin=default,Padding=default,Width=31,Height=30,Cursor=Cursors.Hand,FocusVisualStyle=null,
                ToolTip=line.MyReaction==n?"Gỡ cảm xúc":ChatLine.Emojis[i],BorderThickness=default,
                Foreground=Brushes.SteelBlue,Background=line.MyReaction==n?Brushes.AliceBlue:Brushes.Transparent};
            b.MouseEnter+=(_,_)=>icon.Width=icon.Height=22;b.MouseLeave+=(_,_)=>icon.Width=icon.Height=19;
            b.Click+=async (_,_)=>{
                popup.IsOpen=false;
                if(line.SendReaction==null||!button.IsVisible||button.DataContext!=line)return;
                try{await line.SendReaction(line.MyReaction==n?0:n);}
                catch(OperationCanceledException){}
                catch(IOException ex){ViewerDialog.Show(ex.Message);}
            };
            strip.Children.Add(b);
        }
        RoutedEventHandler close=(_,_)=>popup.IsOpen=false;
        reactionPicker=popup;
        // Keep the entire row above adjacent bubbles while the pointer is in the popup.
        var row=FindMessageRow(button);
        if(row!=null)Panel.SetZIndex(row,3);
        bool trigger=button.Name=="PickReaction";
        if(trigger)button.Visibility=Visibility.Visible;
        // A transparent Popup has a separate HWND. WPF can report both surfaces
        // as not hovered while the pointer crosses the shadow or a scaled edge.
        var dismiss=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(65)};
        long lastInside=Environment.TickCount64;
        bool Near(FrameworkElement element,Point screen){
            if(!element.IsVisible||PresentationSource.FromVisual(element)==null)return false;
            var area=new Rect(element.RenderSize);
            area.Inflate(5,7);
            return area.Contains(element.PointFromScreen(screen));
        }
        dismiss.Tick+=(_,_)=>{
            if(!popup.IsOpen||!button.IsVisible){dismiss.Stop();popup.IsOpen=false;return;}
            var cursor=System.Windows.Forms.Cursor.Position;
            var point=new Point(cursor.X,cursor.Y);
            if(Near(button,point)||Near(strip,point))lastInside=Environment.TickCount64;
            else if(Environment.TickCount64-lastInside>=350)popup.IsOpen=false;
        };
        popup.Opened+=(_,_)=>{lastInside=Environment.TickCount64;dismiss.Start();};
        DependencyPropertyChangedEventHandler recycled=(_,_)=>popup.IsOpen=false;
        button.DataContextChanged+=recycled;


        button.Unloaded+=close;
        popup.Closed+=(_,_)=>{
            dismiss.Stop();
            button.Unloaded-=close;
            button.DataContextChanged-=recycled;

            if(row!=null)row.ClearValue(Panel.ZIndexProperty);
            if(trigger)button.ClearValue(VisibilityProperty);
            if(reactionPicker==popup)reactionPicker=null;
        };
        var surface=popup.Child;
        surface.RenderTransformOrigin=new Point(line.IsLocal ? .87 : .13,1);
        var scale=new ScaleTransform(1,1);
        surface.RenderTransform=scale;
        popup.Opened+=(_,_)=>{
            var expand=new System.Windows.Media.Animation.DoubleAnimation(.84,1,TimeSpan.FromMilliseconds(155)){
                EasingFunction=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut}};
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,expand);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,expand);
            surface.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(115)));
        };
        popup.IsOpen=true;
    }
    private ChatViewModel? subscribed;
    private FileTransferViewModel? files;
    private ScrollViewer? scroll;
    private DispatcherOperation? pending;
    internal bool Archive {get;set;}
    private bool followTail=true,scrollScheduled;
    private int generation;
    private Window? panelWindow;
    public ChatPanel(){InitializeComponent();Loaded+=(_,_)=>Subscribe();Unloaded+=(_,_)=>Unsubscribe();DataContextChanged+=(_,_)=>{if(IsLoaded)Subscribe();};IsVisibleChanged+=(_,_)=>{if(IsVisible){followTail=true;RequestScroll();}UpdateActivelyViewed();MarkViewed();};}
    private void Subscribe(){
        Unsubscribe();subscribed=DataContext as ChatViewModel;followTail=true;
        if(subscribed is not null){subscribed.PropertyChanged+=ChatChanged;subscribed.History.CollectionChanged+=MessagesChanged;}
        BindWindow();
        HookFiles(subscribed?.Files);
        Lines.ApplyTemplate();scroll=FindScroll(Lines);if(scroll is not null)scroll.ScrollChanged+=Scrolled;
        RequestScroll();UpdateActivelyViewed();MarkViewed();
    }
    private void BindWindow(){
        if(panelWindow is not null){panelWindow.Activated-=WindowActivityChanged;panelWindow.Deactivated-=WindowActivityChanged;}
        panelWindow=Window.GetWindow(this);
        if(panelWindow is not null){panelWindow.Activated+=WindowActivityChanged;panelWindow.Deactivated+=WindowActivityChanged;}
    }
    private void WindowActivityChanged(object? sender,EventArgs e)=>UpdateActivelyViewed();
    // Tells the chat model whether this conversation is on screen right now, so an
    // arrival only rings when the user is looking elsewhere.
    private void UpdateActivelyViewed(){
        if(subscribed is null)return;
        subscribed.ActivelyViewed=IsVisible&&followTail&&panelWindow?.IsActive==true;
    }
    private void HookFiles(FileTransferViewModel? value){
        if(files is not null){files.AcceptRequested-=AcceptRequested;files.OpenFolderRequested-=ShowFileInFolder;}
        files=value;
        if(files is not null){files.AcceptRequested+=AcceptRequested;files.OpenFolderRequested+=ShowFileInFolder;}
    }
    private void CancelScroll(){++generation;pending?.Abort();pending=null;scrollScheduled=false;}
    private void Unsubscribe(){CancelScroll();if(subscribed is not null){subscribed.ActivelyViewed=false;subscribed.PropertyChanged-=ChatChanged;subscribed.History.CollectionChanged-=MessagesChanged;}subscribed=null;if(panelWindow is not null){panelWindow.Activated-=WindowActivityChanged;panelWindow.Deactivated-=WindowActivityChanged;panelWindow=null;}HookFiles(null);if(scroll is not null)scroll.ScrollChanged-=Scrolled;scroll=null;}
    internal static ScrollViewer? FindScroll(DependencyObject root){if(root is ScrollViewer viewer)return viewer;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);++i){var found=FindScroll(VisualTreeHelper.GetChild(root,i));if(found is not null)return found;}return null;}
#if SUPPORT_SDK
    internal bool ShowingLatest=>IsVisible && IsLoaded && ActualHeight>0 && followTail && AtBottom &&
        !scrollScheduled && panelWindow is {IsActive:true,WindowState:not WindowState.Minimized};
#endif
    private bool AtBottom=>scroll is null||scroll.ScrollableHeight-scroll.VerticalOffset<=2;
    private static bool InScrollBar(DependencyObject? source){while(source is not null){if(source is System.Windows.Controls.Primitives.ScrollBar)return true;source=source is Visual?VisualTreeHelper.GetParent(source):LogicalTreeHelper.GetParent(source);}return false;}
    private void ChatChanged(object? sender,PropertyChangedEventArgs e){
        if(e.PropertyName==nameof(ChatViewModel.UnreadCount)){MarkViewed();UpdateHint();}
        if(e.PropertyName==nameof(ChatViewModel.Files))HookFiles(subscribed?.Files);
    }
    private void MessagesChanged(object? sender,NotifyCollectionChangedEventArgs e){
        if(e.Action==NotifyCollectionChangedAction.Reset){CancelScroll();followTail=true;UpdateHint();return;}
        if(e.NewItems?.OfType<ChatLine>().Any(line=>line.IsLocal)==true)followTail=true;
        RequestScroll();UpdateHint();
    }
    private void RequestScroll(){
        if(Archive||!IsVisible||subscribed is null||!followTail||scrollScheduled||InScrollBar(Mouse.Captured as DependencyObject))return;
        scrollScheduled=true;int stamp=generation;
        pending=Dispatcher.BeginInvoke(new Action(()=>{
            if(stamp!=generation)return;
            if(!IsVisible||!followTail||subscribed is null){scrollScheduled=false;pending=null;return;}
            if(Lines.Items.Count>0)Lines.ScrollIntoView(Lines.Items[Lines.Items.Count-1]);
            Lines.UpdateLayout();scroll?.ScrollToEnd();
            // Wrapping and virtualized container realization may change extent
            // after ScrollIntoView. Finish after that layout, at the true end.
            pending=Dispatcher.BeginInvoke(new Action(()=>{
                if(stamp!=generation)return;
                if(IsVisible&&followTail&&subscribed is not null){if(Lines.Items.Count>0)Lines.ScrollIntoView(Lines.Items[Lines.Items.Count-1]);Lines.UpdateLayout();scroll?.ScrollToEnd();}
                pending=null;scrollScheduled=false;MarkViewed();UpdateHint();
            }),DispatcherPriority.ContextIdle);
        }),DispatcherPriority.Loaded);
    }
    private void Scrolled(object sender,ScrollChangedEventArgs e){
        if(!scrollScheduled&&e.ExtentHeightChange==0&&e.ViewportHeightChange==0)followTail=AtBottom;
        if(followTail&&!AtBottom&&(e.ExtentHeightChange!=0||e.ViewportHeightChange!=0))RequestScroll();
        UpdateActivelyViewed();if(AtBottom&&followTail)MarkViewed();UpdateHint();
    }
    private void ReadingHistory(object sender,InputEventArgs e){
        if(e is MouseButtonEventArgs){if(!InScrollBar(e.OriginalSource as DependencyObject))return;CancelScroll();followTail=AtBottom;}
        else if(e is MouseWheelEventArgs wheel){if(AtBottom&&wheel.Delta<0)return;if((scroll?.ScrollableHeight??0)<=2)return;CancelScroll();followTail=false;}
        UpdateActivelyViewed();UpdateHint();
    }
    private void JumpToLatest(object sender,RoutedEventArgs e){followTail=true;RequestScroll();UpdateHint();}
    private void UpdateHint(){LatestButton.Visibility=!Archive&&!followTail&&subscribed?.History.Count>0?Visibility.Visible:Visibility.Collapsed;LatestButton.Content=subscribed?.UnreadCount>0?"↓ Tin mới":"↓ Cuối cuộc trò chuyện";}
    public void MarkViewed(){UpdateActivelyViewed();if(followTail&&IsVisible&&panelWindow?.IsActive==true&&subscribed is {UnreadCount:>0})subscribed.MarkViewed();}
    public void FocusDraft(){if(IsVisible&&DraftEditor.IsEnabled)DraftEditor.Focus();}
    private void DraftFilePaste(object sender,KeyEventArgs e){
        if(DirectFiles.Paste(e) is {} paths){
            if(files is {CanSend:true} recipient)OfferAll(recipient,recipient.Generation,paths);
            else ViewerDialog.Show("Kênh truyền tệp chưa sẵn sàng.","3TViewer");
        }
    }
    private void DraftKeyDown(object sender,KeyEventArgs e){
        if(e.Key==Key.Enter&&DataContext is ChatViewModel model){if(model.Send.CanExecute(null))model.Send.Execute(null);e.Handled=true;}}
    // Files are chosen locally on the sender; the receiver always picks its own
    // destination directory, so no sender path is ever trusted or reused.
    private bool CurrentTransfer(FileTransferViewModel recipient,long stamp)=>ReferenceEquals(files,recipient) && recipient.Ready && recipient.Generation==stamp;
    private void AttachClick(object sender,RoutedEventArgs e){
        var recipient=files;
        if(recipient?.CanSend!=true){recipient?.Note("Kênh truyền tệp chưa sẵn sàng.");return;}
        var stamp=recipient.Generation;
        var dialog=new Microsoft.Win32.OpenFileDialog{Title=UiLanguage.Text("Chọn một hoặc nhiều tệp để gửi"),CheckFileExists=true,Multiselect=true,Filter="Tệp an toàn để gửi (*.*)|*.*"};
        if(dialog.ShowDialog(Window.GetWindow(this))==true)OfferAll(recipient,stamp,dialog.FileNames);
    }
    private void OnFileDragOver(object sender,DragEventArgs e){
        e.Effects=files?.CanSend==true && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    private void OnFileDrop(object sender,DragEventArgs e){
        var recipient=files;
        if(recipient?.CanSend!=true||e.Data.GetData(DataFormats.FileDrop) is not string[] paths||paths.Length==0)return;
        e.Handled=true;
        OfferAll(recipient,recipient.Generation,paths);
    }
    private void OfferAll(FileTransferViewModel recipient,long stamp,IReadOnlyList<string> paths){
        if(!CurrentTransfer(recipient,stamp))return;
        var selected=paths.Where(File.Exists).ToList();
        if(selected.Count==0){recipient.Note("Không có tệp hợp lệ trong lựa chọn.");return;}
        var confirmed=ConfirmFiles(Window.GetWindow(this),selected,[subscribed?.ConversationTitle??"Đối tác"]);
        if(!CurrentTransfer(recipient,stamp) || confirmed.Indices.Length!=1)return;
        foreach(var path in confirmed.Paths)_=recipient.OfferAsync(path);
    }
    internal static (string[] Paths,int[] Indices) ConfirmFiles(Window owner,IReadOnlyList<string> selected,IReadOnlyList<string> recipients){
        try{
            var preview=new FileOfferPreviewWindow(selected,recipients){
                Owner=owner,Left=owner.Left,Top=owner.Top,Width=owner.ActualWidth,Height=owner.ActualHeight
            };
            if(owner is ViewerWindow){
                preview.Width=320;preview.Height=420;
                preview.WindowStartupLocation=WindowStartupLocation.CenterOwner;
            }
            if(preview.ShowDialog()!=true || preview.SelectedIndices.Length==0)return ([],[]);
            var confirmed=preview.SelectedPaths;
            var executables=confirmed.Count(path=>FileTransferViewModel.IsExecutable(Path.GetFileName(path)));
            if(executables>0 && ViewerDialog.Show(owner,$"{executables} tệp thực thi trong lựa chọn. Máy nhận sẽ thấy cảnh báo và phải tự đồng ý từng tệp. Bạn có chắc muốn gửi?","3TViewer — Cảnh báo tệp thực thi",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return ([],[]);
            return (confirmed,preview.SelectedIndices);
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException){ViewerDialog.Show(owner,"Không đọc được tệp đã chọn.");return ([],[]);}
    }
    private void AcceptRequested(TransferCard card){
        var recipient=files;
        if(recipient!=null)ConfirmReceipt(Window.GetWindow(this),recipient,card,()=>ReferenceEquals(files,recipient));
    }
    private sealed class FolderOwner(Window window):System.Windows.Forms.IWin32Window {
        public IntPtr Handle=>new System.Windows.Interop.WindowInteropHelper(window).Handle;
    }
    internal static void ConfirmReceipt(Window owner,FileTransferViewModel recipient,TransferCard card,Func<bool> current){
        if(!recipient.Ready||!card.AwaitingAccept||!recipient.Transfers.Contains(card))return;
        var stamp=recipient.Generation;
        if(FileTransferViewModel.IsExecutable(card.Name) &&
           ViewerDialog.Show(owner,$"\"{card.Name}\" là tệp thực thi và có thể chạy mã trên máy này. Chỉ nhận nếu bạn tin cậy nguồn gửi. Tiếp tục chọn thư mục lưu?","3TViewer — Cảnh báo tệp thực thi",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(!(current() && recipient.Ready && recipient.Generation==stamp && recipient.Transfers.Contains(card) && card.AwaitingAccept))return;
        using var dialog=new System.Windows.Forms.FolderBrowserDialog{Description=UiLanguage.Text("Chọn thư mục lưu tệp")};
#if NETCOREAPP3_1
        dialog.UseDescriptionForTitle=true;
#endif
        if(dialog.ShowDialog(new FolderOwner(owner))!=System.Windows.Forms.DialogResult.OK || !(current() && recipient.Ready && recipient.Generation==stamp && recipient.Transfers.Contains(card) && card.AwaitingAccept))return;
        var directory=dialog.SelectedPath;
        var overwrite=false;
        try{
            var target=Path.Combine(directory,card.Name);
            if(File.Exists(target)){
                if(ViewerDialog.Show(owner,$"Tệp \"{card.Name}\" đã có trong thư mục này. Ghi đè?","3TViewer — Tệp đã tồn tại",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                overwrite=true;
            }
        }catch(Exception error) when(error is ArgumentException or NotSupportedException or PathTooLongException){recipient.Note("Thư mục đã chọn không hợp lệ.");return;}
        if((current() && recipient.Ready && recipient.Generation==stamp && recipient.Transfers.Contains(card) && card.AwaitingAccept))_=recipient.AcceptAsync(card,directory,overwrite);
    }
    internal static void ShowFileInFolder(string path){
        try{
            if(!Path.IsPathFullyQualified(path)||!File.Exists(path))return;
            Process.Start(new ProcessStartInfo("explorer.exe",$"/select,\"{path}\""){UseShellExecute=true});
        }catch(Exception error) when(error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){}
    }
}
