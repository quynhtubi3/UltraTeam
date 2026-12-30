#if SUPPORT_SDK
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThreeTView.Support;

namespace ThreeTView.Desktop;

internal sealed partial class ChatHub : Window
{
    internal const double LargeChatScale=1.25, LargeComposerHeight=40;
    readonly bool staff;
    readonly Button? newRequest;
    readonly Func<DeskCommand,Task<DeskView>> fetch;
    readonly Action<Agent?> create;
    readonly Action<Agent> review;
    readonly Action queue;
    readonly StackPanel history=new(), people=new(), head=new(), toolbar=new();
    readonly StackPanel pinned=new(), tools=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly ContentControl center=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    readonly TextBox search=new(){Background=Brushes.Transparent,BorderThickness=new Thickness(0),Height=34,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(8,0,8,0),Margin=new Thickness(0)};
    readonly ComboBox filter=new(){Height=32,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,8)};
    readonly List<ThreadSummary> rows=[];
    readonly Stack<(int Id,string Name)> path=new();
    Dictionary<Guid,string> labels=[];
    SupportCategory[] categories=[];
    bool catalogAvailable;
    readonly HashSet<Guid> savingCategories=[];
    int version,teamVersion,selection;
    Guid selected;
    SupportConversation? live;
    Job? current;
    Agent[] online=[];
    bool shutdown,more;
    internal Action? CancelPending,Exit;
    internal bool Mini {get;private set;}
    static Brush Color(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    static TextBlock Text(string value,double size=13,string color="#233B52",bool bold=false)=>new(){
        Text=value,FontSize=size,Foreground=Color(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        Margin=new Thickness(2,3,2,3),TextWrapping=TextWrapping.Wrap};
    static TextBlock RequestTitle(string subject,bool compact=false){
        var label=Text(System.Text.RegularExpressions.Regex.Replace(subject,@"\s+"," ").Trim(),
            compact?12:14,compact?"#526F88":"#233B52",!compact);
        label.TextTrimming=TextTrimming.CharacterEllipsis;
        label.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
        label.LineHeight=compact?17:19;
        label.MaxHeight=compact?17:38;
        if(compact){
            label.Margin=new Thickness(2,0,2,0);
            label.TextWrapping=TextWrapping.NoWrap;
            label.ToolTip=RequestTip(subject);
        }
        ToolTipService.SetShowDuration(label,60000);
        return label;
    }
    static TextBlock RequestTip(string subject)=>new(){
        Text=subject,MaxWidth=Math.Min(subject.Length>600?640:420,SystemParameters.WorkArea.Width*.85),TextWrapping=TextWrapping.Wrap
    };
    static Button Btn(object caption,Action action,bool primary=false){
        var b=new Button{Content=caption,Padding=new Thickness(10,7,10,7),Margin=new Thickness(2,2,2,2),
            Background=Color(primary?"#0879BF":"#EFF6FC"),Foreground=primary?Brushes.White:Color("#1269A1")};
        b.Click+=(_,_)=>action();return b;
    }
    // Same gold fill and rounded outline as Kit.Star in the review dialog.
    static readonly Geometry StarShape=Geometry.Parse("M8 0.7 L10.3 5 L15.5 6 L11.8 9.6 L12.6 14.8 L8 12.35 L3.4 14.8 L4.2 9.6 L0.5 6 L5.7 5 Z");
    static FrameworkElement Stars(int rating,int count=5){
        var strip=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(1,1,2,1)};
        System.Windows.Automation.AutomationProperties.SetName(strip,$"{rating} trên {count} sao");
        for(int i=0;i<count;i++){
            var on=i<rating;
            strip.Children.Add(new System.Windows.Shapes.Path{
                Data=StarShape,Width=15,Height=15,Stretch=Stretch.Uniform,Margin=new Thickness(1,0,1,0),
                Fill=Color(on?"#FFBE17":"#EDF2F7"),Stroke=Color(on?"#FFAE0C":"#CFDBE7"),
                StrokeThickness=.9,StrokeLineJoin=PenLineJoin.Round});
        }
        return strip;
    }
    void SelectCard(Button button,bool selectedCard){
        button.Template=(ControlTemplate)FindResource("HubQuietButton");
        bool activeCard=pinned.Children.Contains(button);
        bool waitingCard=activeCard&&current?.Started==null;
        button.Background=Color(waitingCard?"#FFF6D7":activeCard?"#E3F8EE":selectedCard?"#EAF6FF":"#FFFFFF");
        button.BorderBrush=Color(waitingCard?"#F2D98E":activeCard?"#A6E0C4":selectedCard?"#BCDFF8":"#DEE8F1");
        button.BorderThickness=new Thickness(1);
        button.Tag=selectedCard?"ActiveThread":null;
        button.Margin=new Thickness(1,3,1,3);
    }
    FrameworkElement RatingLine(ThreadSummary row){
        var line=new DockPanel{Margin=new Thickness(0,4,0,0)};
        var tag=labels.GetValueOrDefault(row.Id);
        FrameworkElement rating;
        if(!staff&&row.Stars is >=1 and <=5)rating=Stars(row.Stars.Value);
        else if(!staff&&row.Started==null)rating=new Border();
        else {
            bool pending=!staff||string.IsNullOrWhiteSpace(tag);
            var score=Btn(staff?tag??"Phân loại":"Đánh giá",()=>Read(row,FinishMode.Modal),pending);
            if(pending){score.BorderBrush=score.Background;score.FontWeight=FontWeights.SemiBold;}
            if(staff&&!pending)score.Content=new TextBlock{Text=tag,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=88,VerticalAlignment=VerticalAlignment.Center};
            score.MaxWidth=110;score.Padding=new Thickness(9,3,9,3);score.FontSize=12;score.Margin=default;
            score.ToolTip=staff?tag??"Phân loại":"Đánh giá";
            score.Click+=(_,e)=>e.Handled=true;
            rating=score;
        }
        DockPanel.SetDock(rating,Dock.Right);line.Children.Add(rating);
        var stamp=Text(row.Ended.LocalDateTime.ToString("dd/MM/yyyy  HH:mm"),11.5,"#60768D");
        stamp.TextWrapping=TextWrapping.NoWrap;stamp.TextTrimming=TextTrimming.CharacterEllipsis;
        stamp.ToolTip=stamp.Text;line.Children.Add(stamp);
        return line;
    }
    static ScrollViewer Scroll(UIElement content)=>new(){Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    static Button IconButton(string geometry,string tip,Action action){
        var glyph=new System.Windows.Shapes.Path{Data=Geometry.Parse(geometry),Stroke=Color("#0879BF"),
            StrokeThickness=1.7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,Width=17,Height=17,Stretch=Stretch.Uniform};
        var button=Btn(glyph,action);
        button.Width=button.Height=34;button.Padding=default;button.ToolTip=tip;
        System.Windows.Automation.AutomationProperties.SetName(button,tip);
        return button;
    }
    static void DockTop(DockPanel host,UIElement el){DockPanel.SetDock(el,Dock.Top);host.Children.Add(el);}
    public ChatHub(bool staff,Func<DeskCommand,Task<DeskView>> fetch,Action<Agent?> create,Action<Agent> review,Action queue)
    {
        PreviewGotKeyboardFocus+=(_,args)=>{
            if(args.NewFocus is System.Windows.Controls.Primitives.ButtonBase button)button.FocusVisualStyle=null;
        };
        Activated+=(_,_)=>{if(!Mini&&selected==Guid.Empty)live?.Calls.SelectAudio(true);};
        this.staff=staff;this.fetch=fetch;this.create=create;this.review=review;this.queue=queue;
        if(!App.Current.Resources.Contains("UiTranslator"))
            UiLanguage.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "3TCloud","SupportSdk",staff?"staff":"customer"));
        App.Theme(true,false);
        Title="3TViewer";FontFamily=new FontFamily("Segoe UI");
        Width=Math.Min(1240,SystemParameters.WorkArea.Width);Height=Math.Min(794,SystemParameters.WorkArea.Height);
        MinWidth=Math.Min(920,Width);MinHeight=Math.Min(540,Height);WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var grid=new Grid{Background=Color("#E0E9F2")};Content=grid;grid.Resources.MergedDictionaries.Add(portraits);
        DockPanel Column(int i,double weight,double maxWidth=double.PositiveInfinity){
            grid.ColumnDefinitions.Add(new(){Width=new GridLength(weight,GridUnitType.Star),MaxWidth=maxWidth});
            var p=new DockPanel{Margin=new Thickness(12,14,12,12)};
            var border=new Border{Background=Color(i==1?"#F4F7FB":"#FFFFFF"),Child=p,Margin=new Thickness(i==0?0:1,0,0,0)};
            Grid.SetColumn(border,i);grid.Children.Add(border);return p;
        }
        var left=Column(0,28,340);var middle=Column(1,46);var right=Column(2,26,300);
        // WPF measures the available client width in DIPs, including after a DPI change.
        grid.SizeChanged+=(_,e)=>{
            if(!e.WidthChanged)return;
            double w=e.NewSize.Width;
            double inset=Math.Clamp((w-920)/40+6,6,12);
            left.Margin=right.Margin=new Thickness(inset,14,inset,12);
            middle.Margin=new Thickness(inset,14,inset,12);
            double reserve=Math.Clamp((1180-w)*.16,0,38);
            grid.ColumnDefinitions[0].MaxWidth=Math.Clamp(w*.28-reserve*.55,226,340);
            grid.ColumnDefinitions[2].MaxWidth=Math.Clamp(w*.26-reserve*.45,218,300);
        };
        var title=new DockPanel();
        title.Children.Add(Text(staff?"Yêu cầu đã tiếp nhận":"Danh sách yêu cầu",18,bold:true));DockTop(left,title);
        var searchLine=new DockPanel();
        searchLine.Children.Add(new TextBlock{Text="\uE721",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,VerticalAlignment=VerticalAlignment.Center,Foreground=Color("#6686A2"),Margin=new Thickness(10,0,2,0)});
        searchLine.Children.Add(search);
        var searchBox=new Grid();
        var hint=Text("Tìm theo tên hoặc yêu cầu",13,"#728AA2");
        hint.Margin=new Thickness(39,0,2,0);hint.VerticalAlignment=VerticalAlignment.Center;hint.IsHitTestVisible=false;
        searchBox.Children.Add(searchLine);searchBox.Children.Add(hint);
        search.TextChanged+=(_,_)=>hint.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        DockTop(left,new Border{Background=Brushes.White,BorderBrush=Color("#CEDFEB"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Margin=new Thickness(1,14,1,8),Child=searchBox});
        filter.Style=(Style)FindResource("HubPicker");DockTop(left,filter);var openList=Scroll(pinned);openList.MaxHeight=300;DockTop(left,openList);
        search.TextChanged+=(_,_)=>Render();filter.SelectionChanged+=(_,_)=>Render();
        left.Children.Add(Scroll(history));
        DockTop(middle,head);
        DockPanel.SetDock(toolbar,Dock.Bottom);
        toolbar.HorizontalAlignment=HorizontalAlignment.Stretch;
        middle.Children.Add(toolbar);middle.Children.Add(center);
        
        if(staff){
            var heading=new DockPanel{Margin=new Thickness(0,0,0,7)};
            var all=Btn("Xem tất cả",queue);all.Padding=new Thickness(8,4,8,4);all.FontSize=12;
            DockPanel.SetDock(all,Dock.Right);heading.Children.Add(all);heading.Children.Add(queueTitle);
            DockTop(right,heading);
            var wait=Scroll(waiting);
            void Fit()=>wait.MaxHeight=Math.Max(130,right.ActualHeight*.43);
            right.SizeChanged+=(_,_)=>Fit();Fit();
            DockTop(right,wait);
            DockTop(right,new Border{Height=1,Background=Color("#D9E6F2"),Margin=new Thickness(0,10,0,10)});
            var teamHeader=new DockPanel{Height=34};
            teamBack=SupportAction("Quay lại","M9,4 L3,10 L9,16 M3,10 H17",()=>{
                if(path.Count==0)return;
                path.Pop();Team();
            },stroke:2.1);
            teamBack.IsEnabled=false;
            DockPanel.SetDock(teamBack,Dock.Right);teamHeader.Children.Add(teamBack);
            teamName.VerticalAlignment=VerticalAlignment.Center;
            teamName.TextWrapping=TextWrapping.NoWrap;teamName.TextTrimming=TextTrimming.CharacterEllipsis;
            teamHeader.Children.Add(teamName);DockTop(right,teamHeader);
        }
        else {
            newRequest=Btn("Tạo yêu cầu hỗ trợ",()=>{if(current==null)create(null);},true);
            newRequest.Visibility=Visibility.Collapsed;
            newRequest.Margin=new Thickness(1,10,1,0);
            newRequest.HorizontalAlignment=HorizontalAlignment.Stretch;
            DockPanel.SetDock(newRequest,Dock.Bottom);
            right.Children.Add(newRequest);
        }
        right.Children.Add(Scroll(people));
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
        Closing+=(_,e)=>{if(shutdown)return;e.Cancel=true;Dispatcher.BeginInvoke(new Action(()=>{
            if(shutdown)return;
            if(live!=null)Shrink();else if(staff)Hide();else Exit?.Invoke();
        }));};
        Empty();Load();
    }
    internal void Stop(){shutdown=true;CloseMiniReview();version++;teamVersion++;selection++;Detach();Close();}
    internal void SessionEnded(bool notify){
        if(shutdown)return;
        if(notify)ViewerDialog.Show(IsVisible && WindowState!=WindowState.Minimized?this:null,"Phiên hỗ trợ đã kết thúc.");
        if(shutdown)return;
        selected=Guid.Empty;
        selection++;
        Mini=false;
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();
    }
    internal void KeepTranscript(){
        if(selected!=Guid.Empty || live==null || center.Content is not Views.ChatWorkspacePanel panel)return;
        // Keep the last messages visible while the workspace releases its selection.
        panel.PrivateChat.DataContext=live.Chat;
        panel.IsEnabled=false;
        tools.IsEnabled=false;
        pinned.IsEnabled=false;
    }
    void ClearPinned(){
        tools.Children.Clear();pinned.Children.Clear();pinned.Margin=default;
        tools.IsEnabled=pinned.IsEnabled=true;
    }
    void Detach(){
        center.Content=null;
        ClearPinned();
        live?.RestorePanel();
    }
    internal void LeaveMini(){Mini=false;Show();Activate();}
    void Shrink(){live?.Calls.SelectAudio(true);Mini=true;Detach();Hide();live?.Show();}
    internal void Open(){
        CloseMiniReview();Mini=false;Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();
        if(current!=null)Active();
        if(staff)Team();
    }
    internal void Sync(Job? job,SupportConversation? session,Agent[] agents,bool refresh){
        if(job!=null)CloseMiniReview();
        Photos(agents);
        if(staff){
            presence.Clear();
            foreach(var agent in agents)presence[agent.Id]=agent.Started.HasValue;
            foreach(var id in indicators.Keys)UpdatePresence(id);
            SortReports();
        }
        var changed=current?.Id!=job?.Id || live!=session;
        if(!changed && current!=null && job!=null && (current.StaffId!=job.StaffId || current.StaffName!=job.StaffName)){
            current=job;
            pinned.Children.Clear();tools.Children.Clear();
            if(!Mini&&selected==Guid.Empty)Active();else BuildPinned(ActivePeer());
        }
        if(changed){
            bool preserve=job==null && selected!=Guid.Empty;
            pendingFinish=refresh && !preserve && job==null && current?.Started!=null?current.Id:Guid.Empty;
            if(preserve)ClearPinned();
            else if(pendingFinish==Guid.Empty)Detach();
            current=job;live=session;
            if(live!=null)live.Enlarge=Open;
            if(job==null){
                Mini=false;if(!preserve&&pendingFinish==Guid.Empty)Empty();
                if(!IsVisible)Show();
                if(pendingFinish!=Guid.Empty&&WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
            }
            else if(!Mini)Active();
            Render();
        }
        if(refresh){Load();if(staff)Team();}
        if(!staff && (changed||!online.SequenceEqual(agents)||people.Children.Count==0)){
            online=agents;Roster(agents);
        }
    }
    static System.Windows.Media.Effects.DropShadowEffect WaitingShadow()=>new(){
        BlurRadius=18,ShadowDepth=3,Opacity=0.12,Color=System.Windows.Media.Color.FromRgb(29,82,130)
    };
    FrameworkElement WaitingCard(DateTimeOffset requested)
    {
        var body=new StackPanel();
        var clock=Text("",30,"#0879BF",true);
        clock.FontFamily=new FontFamily("Consolas");
        clock.HorizontalAlignment=HorizontalAlignment.Center;
        body.Children.Add(clock);
        var caption=Text("Đang chờ hỗ trợ viên tiếp nhận",15,"#284760",true);
        caption.TextAlignment=TextAlignment.Center;
        var dots=new System.Windows.Documents.Run("..."){Foreground=Color("#0879BF")};
        caption.Inlines.Add(dots);
        body.Children.Add(caption);
        var card=new Border{
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            CornerRadius=new CornerRadius(16),Padding=new Thickness(28,16,28,19),
            Background=Brushes.White,BorderBrush=Color("#D5E6F6"),BorderThickness=new Thickness(1),
            Effect=WaitingShadow(),Child=body
        };
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        void Tick()
        {
            var elapsed=DateTimeOffset.UtcNow-requested;
            if(elapsed<TimeSpan.Zero)elapsed=TimeSpan.Zero;
            var time=$"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
            if(clock.Text!=time)clock.Text=time;
            int count=(int)(elapsed.TotalMilliseconds/350%4);
            var phase=new string('.',count)+new string(' ',3-count);
            if(dots.Text!=phase)dots.Text=phase;
        }
        Tick();
        timer.Tick+=(_,_)=>Tick();
        card.IsVisibleChanged+=(_,_)=>{
            if(card.IsVisible){Tick();timer.Start();}
            else timer.Stop();
        };
        card.Unloaded+=(_,_)=>timer.Stop();
        if(pickupNotice.Parent is Panel previous)previous.Children.Remove(pickupNotice);
        // The list spans the entire waiting area behind the clock. Its contents never
        // participate in centering or scaling the clock.
        var layout=new Grid{Width=PickupWidth+24,HorizontalAlignment=HorizontalAlignment.Center};
        var spacer=new RowDefinition{Height=new GridLength(0)};
        layout.RowDefinitions.Add(spacer);
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition());
        card.Width=PickupWidth;
        Grid.SetRow(card,1);Grid.SetRowSpan(pickupNotice,3);
        card.IsHitTestVisible=false;
        layout.Children.Add(pickupNotice);layout.Children.Add(card);
        void CenterClock(){
            if(Content is not FrameworkElement root || !root.IsAncestorOf(layout))return;
            var top=layout.TranslatePoint(new Point(),root).Y;
            spacer.Height=new GridLength(Math.Max(0,Math.Round((root.ActualHeight-card.ActualHeight)/2-top)));
        }
        layout.Loaded+=(_,_)=>CenterClock();
        layout.SizeChanged+=(_,_)=>CenterClock();
        card.SizeChanged+=(_,_)=>CenterClock();
        return layout;
    }
    void Empty(){
        selected=default;selection++;if(tools.Parent is Panel owner)owner.Children.Remove(tools);
        head.Children.Clear();toolbar.Children.Clear();
        var p=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        p.Children.Add(Text("3TViewer",26,"#0879BF",true));
        var hint=Text(staff?"Chọn một yêu cầu để xem lại":"Chọn hoặc tạo mới yêu cầu hỗ trợ để bắt đầu",14,"#60768D");
        hint.TextAlignment=TextAlignment.Center;
        hint.TextWrapping=TextWrapping.Wrap;
        p.Children.Add(hint);
        p.Children.Add(Btn(staff?"Mở hàng chờ":"Tạo yêu cầu hỗ trợ",()=>{if(staff)queue();else create(null);},true));
        foreach(var item in p.Children.OfType<FrameworkElement>())item.HorizontalAlignment=HorizontalAlignment.Center;
        center.Content=p;
    }
    void HeaderTools(SupportConversation? session,StackPanel tools){
        Button Add(string geometry,string hint,Action action){
            var button=IconButton(geometry,hint,action);
            button.Width=button.Height=36;
            button.Margin=new Thickness(1,0,1,0);
            button.Template=(ControlTemplate)FindResource("ChatHeaderTool");
            button.DataContext=session?.Recipient;
            var icon=(System.Windows.Shapes.Path)button.Content;
            icon.Width=icon.Height=15;
            icon.StrokeThickness=1.35;
            icon.Stroke=Color("#285273");
            tools.Children.Add(button);
            return button;
        }
        Button MediaTool(string template,string hint,Action action){
            var button=Btn("",action);
            button.Width=button.Height=36;button.Padding=default;button.Margin=new Thickness(1,0,1,0);
            button.Template=(ControlTemplate)FindResource("ChatHeaderTool");
            button.DataContext=session?.Recipient;
            button.ContentTemplate=(DataTemplate)FindResource(template);
            System.Windows.Automation.AutomationProperties.SetName(button,hint);
            tools.Children.Add(button);
            return button;
        }
        void Screen(){
            if(session==null)return;
            if(session.ScreenState.IsEnabled)session.ToggleScreen();
            else ViewerDialog.Show(this,"Đang chờ phản hồi hoặc kết nối màn hình.","3TViewer");
        }
        var screen=MediaTool("ChatScreenGlyph","Chia sẻ màn hình",Screen);
        if(session!=null){
            screen.SetBinding(ContentControl.ContentProperty,new System.Windows.Data.Binding("Content"){Source=session.ScreenState});
            screen.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("ToolTip"){Source=session.ScreenState});
        }else screen.Content=false;
        var camera=MediaTool("ChatCameraGlyph","Camera hai chiều",()=>{});
        if(session!=null){
            camera.DataContext=session.Calls;
            camera.SetBinding(ContentControl.ContentProperty,".");
            camera.SetBinding(Button.CommandProperty,"Camera");
            camera.SetBinding(ToolTipProperty,"CameraHint");
            ToolTipService.SetInitialShowDelay(camera,200);
        }else camera.Content=new {CameraPending=false,CameraLive=false};
        var audio=MediaTool("ChatAudioGlyph","Mic hai chiều",()=>{});
        if(session!=null){
            audio.DataContext=session.Calls;
            audio.SetBinding(Button.CommandProperty,"Audio");
            audio.SetBinding(ContentControl.ContentProperty,".");
            audio.SetBinding(ToolTipProperty,"Hint");
        }else audio.Content=new {Live=false,Meter=new ViewModels.VoiceMeter()};
        ToolTipService.SetInitialShowDelay(screen,200);
        ToolTipService.SetInitialShowDelay(audio,200);
        if(staff)Add("M2 6 H18 M13 1 L18 6 L13 11 M18 14 H2 M7 9 L2 14 L7 19","Chuyển người hỗ trợ",()=>session?.Transfer?.Invoke());
        Add("M2 8 V2 H18 V18 H12 M2 12 H8 V18 H2 Z M9 10 L14 5","Thu nhỏ",Shrink);
        var members=Add("M6.5,10 A3.5,3.5 0 1 0 6.5,3 A3.5,3.5 0 1 0 6.5,10 M1,18 C1,10 12,10 12,18 M13,3 A3.5,3.5 0 0 1 13,10 M14,12 Q19,12 19,18","Thành viên",()=>{});
        members.Width=members.Height=32;
        if(session?.Group==true)session.AttachMemberButton(members);
        else members.Visibility=Visibility.Collapsed;
        bool closed=session==null;
        var shackle=closed?"M6 9 V6 A4 4 0 0 1 14 6 V9":"M6 9 L5.05 7.22 A4.2 4.2 0 0 1 12.47 3.28 L13.18 4.61";
        var end=Add(shackle+" M5.5 9 H14.5 Q17 9 17 11.5 V16 Q17 18.5 14.5 18.5 H5.5 Q3 18.5 3 16 V11.5 Q3 9 5.5 9 Z M10 12.8 V14.8",
            closed?"Đã kết thúc":"Kết thúc hỗ trợ",()=>{if(!closed)CancelPending?.Invoke();});
        var symbol=(System.Windows.Shapes.Path)end.Content;
        symbol.Width=symbol.Height=18;symbol.StrokeThickness=1.6;symbol.StrokeStartLineCap=symbol.StrokeEndLineCap=PenLineCap.Round;
        symbol.Stroke=Color(closed?"#D32D41":"#078355");
        if(!closed)end.Template=(ControlTemplate)FindResource("ChatEndSupport");
        end.Width=end.Height=32;end.Margin=new Thickness(4,0,0,0);
        ToolTipService.SetShowOnDisabled(end,true);
    }
    void Active(){
        if(current==null)return;
        selected=default;selection++;if(tools.Parent is Panel owner)owner.Children.Remove(tools);
        head.Children.Clear();toolbar.Children.Clear();
        var peer=ActivePeer();
        BuildPinned(peer);
        RefreshActiveBadge();SelectCard((Button)pinned.Children[0],true);
        ShowHeader(peer,current.Content,current.StaffId,live,tools);
        live?.Calls.SelectAudio(true);
        center.Content=live==null?WaitingCard(current.Requested):live.TakePanel();
        Render();
    }
    string ActivePeer()=>current!.Members is {Length:>1} team?"Nhóm hỗ trợ · "+(team.Length+1):staff?current.Requester:current.Automatic&&current.Started==null?"Tất cả":current.StaffName.Length>0?current.StaffName:"Hỗ trợ trực tuyến";
    internal Action<Guid>? SwitchRoom;
    Job[] openJobs=[];
    string openSignature="";
    static string BadgeText(int unread)=>unread>9?"9+":unread.ToString();
    static Border UnreadBadge(int unread){
        var count=Text(BadgeText(unread),11,"#FFFFFF",true);
        count.Margin=default;count.TextWrapping=TextWrapping.NoWrap;
        count.TextAlignment=TextAlignment.Center;
        count.VerticalAlignment=VerticalAlignment.Center;
        return new Border{Width=20,Height=20,CornerRadius=new CornerRadius(10),
            Background=Color("#DE344B"),Child=count,Visibility=unread>0?Visibility.Visible:Visibility.Collapsed};
    }
    readonly Border activeUnread=UnreadBadge(0);
    void RefreshActiveBadge(){
        var unread=openJobs.FirstOrDefault(j=>j.Id==current?.Id)?.Unread??0;
        activeUnread.Visibility=selected!=Guid.Empty&&unread>0?Visibility.Visible:Visibility.Collapsed;
        ((TextBlock)activeUnread.Child).Text=BadgeText(unread);
    }
    void OtherRooms(){
        if(!staff||current==null||pinned.Children.Count==0)return;
        RefreshActiveBadge();
        var others=openJobs.Where(j=>j.Id!=current.Id).ToArray();
        var signature=string.Join("|",others.Select(j=>$"{j.Id}/{j.Unread}/{j.Members?.Length}"));
        if(signature==openSignature&&pinned.Children.Count==others.Length+1)return;
        openSignature=signature;
        while(pinned.Children.Count>1)pinned.Children.RemoveAt(1);
        foreach(var job in others){
            var card=new StackPanel();
            var top=new DockPanel();
            if(job.Unread>0){
                var badge=UnreadBadge(job.Unread);
                DockPanel.SetDock(badge,Dock.Right);top.Children.Add(badge);
            }
            top.Children.Add(Text("●  Đang hỗ trợ",12,"#13795B",true));
            card.Children.Add(top);card.Children.Add(RequestTitle(job.Content));
            card.Children.Add(WithPortrait(job.Requester,0,30,Text(job.Requester,13,"#526F88")));
            var button=Btn(card,()=>SwitchRoom?.Invoke(job.Id));
            button.ToolTip=RequestTip(job.Content);
            card.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=button,Converter=new CardWidth()});
            pinned.Children.Add(button);SelectCard(button,false);
        }
    }
    void BuildPinned(string peer){
        if(current!=null&&pinned.Children.Count==0){
            var card=new StackPanel();
            var top=new DockPanel();
            if(activeUnread.Parent is Panel old)old.Children.Remove(activeUnread);
            DockPanel.SetDock(activeUnread,Dock.Right);top.Children.Add(activeUnread);
            top.Children.Add(Text(live==null?"●  Chờ tiếp nhận":"●  Đang hỗ trợ",12,"#13795B",true));
            card.Children.Add(top);
            card.Children.Add(RequestTitle(current.Content));
            card.Children.Add(WithPortrait(peer,staff||live?.Group==true?0:current.StaffId,30,Text(peer,13,"#526F88")));
            var back=Btn(card,Active);
            back.ToolTip=RequestTip(current.Content);ToolTipService.SetShowDuration(back,60000);
            card.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=back,Converter=new CardWidth()});
            pinned.Children.Add(back);OtherRooms();pinned.Margin=new Thickness(0,0,0,5);
            if(live==null)tools.Children.Add(Btn("Hủy yêu cầu",()=>CancelPending?.Invoke()));
            else{
                HeaderTools(live,tools);
            }
        }
    }
    void ShowHeader(string peer,string subject,int staffId,SupportConversation? session,StackPanel tools){
        var title=new DockPanel{MinHeight=39};
        DockPanel.SetDock(tools,Dock.Right);title.Children.Add(tools);
        if(session!=null){
            var clock=new Views.ChatClock(vertical:true){DataContext=session.Recipient,VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(2,0,9,0)};
            DockPanel.SetDock(clock,Dock.Left);title.Children.Add(clock);
        }
        title.Children.Add(Portrait(peer,staff||session?.Group==true?0:staffId,36));
        var name=Text(peer,16,bold:true);name.VerticalAlignment=VerticalAlignment.Center;
        name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;name.ToolTip=session?.Group==true?session.Recipient.MemberNames:peer;
        if(staff||session==null||session.Group){
            var identity=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            name.Margin=new Thickness(2,0,2,0);
            identity.Children.Add(name);
            identity.Children.Add(RequestTitle(subject,true));
            title.Children.Add(identity);
        }else title.Children.Add(name);
        head.Children.Add(new Border{
            Background=Brushes.White,BorderBrush=Color("#DCE8F3"),BorderThickness=new Thickness(0,0,0,1),
            Margin=new Thickness(-12,-14,-12,5),Padding=new Thickness(14,12,12,12),Child=title
        });
    }
    Guid pendingFinish;
    internal Action<Guid>? Accept;
    internal Action<Job>? Decline;
    internal void RefreshHistory(){Load();if(staff)Team();}
    async void Load(){
        var rev=++version;
        var incoming=new List<ThreadSummary>();
        if(rows.Count==0 && pendingFinish==Guid.Empty){
            history.Children.Clear();history.Children.Add(Text("Đang tải lịch sử…"));
        }
        do{
            int offset=incoming.Count;
            var result=await fetch(new("history",Skip:offset));
            if(rev!=version||shutdown)return;
            if(result.History==null||result.Scope==null||result.Scope.Length!=64||!result.Scope.All(Uri.IsHexDigit)){
                FinishFallback();Render();history.Children.Add(Text(result.Error??"Cần cập nhật máy chủ.",13,"#BB3943"));return;
            }
            if(offset==0){
                catalogAvailable=result.Categories!=null;
                categories=result.Categories??[];
                var file=legacyLabelFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"3TCloud","SupportSdk","labels",result.Scope+".json");
                try{labels=File.Exists(file)?JsonSerializer.Deserialize<Dictionary<Guid,string>>(File.ReadAllText(file))??[]:[];}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){labels=[];}
            }
            if(!staff)Photos(result.Agents.Where(a=>!online.Any(o=>o.Id==a.Id)));
            if(staff)foreach(var item in result.History)
                if(item.Category is {} saved)labels[item.Id]=saved;
            incoming.AddRange(result.History);
            rows.Clear();rows.AddRange(incoming);
            more=result.History.Length==50;
            Filters();Render();
            if(pendingFinish!=Guid.Empty && rows.FirstOrDefault(x=>x.Id==pendingFinish) is {} ended){
                pendingFinish=Guid.Empty;
                if(selected==Guid.Empty&&current==null)Read(ended,FinishMode.End);
            }
        }while(more);
        FinishFallback();
    }
    void FinishFallback(){
        if(pendingFinish==Guid.Empty)return;
        pendingFinish=Guid.Empty;
        ClearPinned();
        if(current==null&&selected==Guid.Empty)Empty();
    }
    void Filters(){
        var prev=filter.SelectedItem as string;
        var options=staff?new[]{"Tất cả yêu cầu","Chưa phân loại"}.Concat(categories.Select(c=>c.Name).Concat(labels.Values).Distinct()).ToArray()
            :new[]{"Tất cả yêu cầu","Chưa đánh giá","5 sao","4 sao","3 sao","2 sao","1 sao"};
        filter.ItemsSource=options;filter.SelectedItem=options.Contains(prev)?prev:options[0];
    }
    void Render(){
        if(newRequest!=null){
            newRequest.Visibility=current!=null||selected!=Guid.Empty?Visibility.Visible:Visibility.Collapsed;
            newRequest.IsEnabled=current==null && pendingFinish==Guid.Empty;
        }
        history.Children.Clear();

        string q=search.Text.Trim();
        foreach(var row in rows.DistinctBy(x=>x.Id)){
            var tag=staff?labels.GetValueOrDefault(row.Id):null;
            if(staff){
                if(filter.SelectedIndex==1&&tag!=null||filter.SelectedIndex>1&&tag!=filter.SelectedItem as string)continue;
            }else if(filter.SelectedIndex==1&&(row.Stars!=null||row.Started==null)||filter.SelectedIndex>1&&row.Stars!=7-filter.SelectedIndex)continue;
            if(!(row.Subject+" "+row.Requester+" "+row.Team+" "+tag).Contains(q,StringComparison.CurrentCultureIgnoreCase))continue;
            var card=new StackPanel();
            card.Children.Add(RequestTitle(row.Subject));
            string peer=staff?row.Requester:row.Team.Split(" → ")[^1];
            card.Children.Add(WithPortrait(peer,staff?0:row.FinalStaffId,30,
                Text(staff?row.Requester:row.Team,13,"#526F88")));
            card.Children.Add(RatingLine(row));

            var button=Btn(card,()=>Read(row,FinishMode.Top));button.ToolTip=RequestTip(row.Subject);ToolTipService.SetShowDuration(button,60000);
            SelectCard(button,selected==row.Id);
            card.SetBinding(FrameworkElement.WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=button,Converter=new CardWidth()});
            history.Children.Add(button);
        }
        if(history.Children.Count==0&&current==null)history.Children.Add(Text("Chưa có yêu cầu phù hợp.",13,"#60768D"));
        if(more)history.Children.Add(Text("Đang tải thêm…"));
    }
    sealed class CardWidth:System.Windows.Data.IValueConverter{
        public object Convert(object value,Type t,object parameter,System.Globalization.CultureInfo c)=>Math.Max(0,(double)value-26);
        public object ConvertBack(object value,Type t,object parameter,System.Globalization.CultureInfo c)=>throw new NotSupportedException();
    }
    async void Read(ThreadSummary row,FinishMode mode){
        pendingFinish=Guid.Empty;
        live?.Calls.SelectAudio(false);
        var rev=++selection;selected=row.Id;RefreshActiveBadge();Render();
        if(pinned.Children.Count>0)SelectCard((Button)pinned.Children[0],false);
        void ArchiveHeader(){
            if(current==null)ClearPinned();
            if(tools.Parent is Panel owner)owner.Children.Remove(tools);
            head.Children.Clear();toolbar.Children.Clear();
            var disabled=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,IsEnabled=false};
            HeaderTools(null,disabled);
            foreach(UIElement item in disabled.Children.Cast<UIElement>().SkipLast(1))item.Opacity=.43;
            ShowHeader(staff?row.Requester:row.Team,row.Subject,row.FinalStaffId,null,disabled);
            toolbar.Children.Add(Timing(row));
        }
        if(mode!=FinishMode.End){
            ArchiveHeader();
            center.Content=Text("Đang tải tin nhắn…");
        }
        var result=await fetch(new("transcript",row.Id));
        if(shutdown||rev!=selection)return;
        if(mode==FinishMode.End)ArchiveHeader();
        if(result.Error!=null){center.Content=Text(result.Error.Replace("hội thoại","yêu cầu").Replace("đoạn chat","yêu cầu"));return;}
        var archive=new ViewModels.ChatViewModel(_=>Task.CompletedTask);
        // Stored transcripts can exceed the live channel's rolling 200-message buffer.
        var messages=new Dictionary<long,ViewModels.ChatLine>();
        var palette=row.Team.Contains(" → ")?new ViewModels.SenderPalette():null;
        archive.History.Add(messages[1]=new ViewModels.ChatLine(row.Requester,row.Subject,!staff,at:result.Requested??row.Started??row.Ended){AlwaysTime=true,
            ArchiveSender=palette==null?"":row.Requester,SenderColor=palette?.ForSupport(false,0,row.Requester)??0});
        foreach(var decision in result.Decisions??[])
            _=new Views.ChatInvitation(archive,decision.Name.Split(" · ")[0]+" muốn được tiếp nhận yêu cầu của bạn?",
                decision.At,_=>{},resolved:decision.Accepted?"Đã chấp nhận":"Đã từ chối");
        int sequence=1;
        foreach(var line in result.Lines){
            sequence++;
            if(ReactionLog.Apply(line,messages,staff,result.Self))continue;
            var mine=staff?line.Staff&&line.SenderId==result.Self:!line.Staff;
            var item=new ViewModels.ChatLine(line.Sender,line.Text,mine,at:line.At){
                ArchiveSender=palette==null?"":line.Sender,SenderColor=palette?.ForSupport(line.Staff,line.SenderId,line.Sender)??0};
            archive.History.Add(messages[sequence]=item);
        }
        var panel=new Views.ChatPanel{DataContext=archive,Padding=new Thickness(6,0,6,4),
            LayoutTransform=new ScaleTransform(LargeChatScale,LargeChatScale)};
        panel.ComposerBox.Visibility=Visibility.Collapsed;
        panel.Archive=true;
        center.Content=FinishedPanel(row,panel,mode,result.RatingComment);
    }
    static readonly Lazy<BitmapSource> cloudLogo=new(()=>Logo("SupportCloud.png"));
    static readonly Lazy<BitmapSource> softLogo=new(()=>Logo("SupportSoft.ico"));
    static BitmapSource Logo(string name){
        using var stream=typeof(ChatHub).Assembly.GetManifestResourceStream(name)!;
        var frames=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames;
        var image=frames.OrderByDescending(x=>x.PixelWidth).First();
        image.Freeze();
        return image;
    }
    static Button SupportAction(string label,string path,Action click,bool negative=false,double stroke=1.8){
        var glyph=new System.Windows.Shapes.Path{
            Data=Geometry.Parse(path),Stroke=Color(negative?"#CE3746":"#0879BF"),
            StrokeThickness=stroke,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round
        };
        var square=new Canvas{Width=20,Height=20};
        var bounds=glyph.Data.Bounds;
        Canvas.SetLeft(glyph,10-bounds.Left-bounds.Width/2);
        Canvas.SetTop(glyph,10-bounds.Top-bounds.Height/2);
        square.Children.Add(glyph);
        var button=Btn(square,click,true);
        button.Width=button.Height=32;button.Padding=default;button.BorderBrush=Brushes.Transparent;
        button.ToolTip=label;button.FocusVisualStyle=null;button.VerticalAlignment=VerticalAlignment.Center;
        ToolTipService.SetShowOnDisabled(button,true);
        System.Windows.Automation.AutomationProperties.SetName(button,label);
        button.Background=Color(negative?"#FFE6E9":"#DFEFFF");
        button.BorderThickness=default;
        button.Template=(ControlTemplate)Application.Current.FindResource("SupportActionIcon");
        return button;
    }
    const double PickupWidth=350;
    readonly ContentControl pickupNotice=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    internal Func<DeskCommand,Task>? PickupCommand;
    Guid pickupJob;
    PickupOffer? displayedOffer;
    PickupDecision[] pickupDecisions=[];
    Agent? displayedAgent;
    int pickupIndex;
    HashSet<Guid> awaiting=[];
    bool pickupSupported;
    async void SendPickup(DeskCommand cmd,UIElement control){
        if(PickupCommand==null||!control.IsEnabled)return;
        control.IsEnabled=false;
        try{await PickupCommand(cmd);}
        finally{control.IsEnabled=true;}
    }
    void ShowPickup(DeskView data){
        var job=data.Jobs.FirstOrDefault(j=>j.Started==null && j.Ended==null && !j.Cancelled);
        var offer=data.Pickups?.FirstOrDefault(o=>o.RequestId==job?.Id);
        var agent=offer==null?null:data.Agents.FirstOrDefault(a=>a.Id==offer.StaffId);
        var decisions=job?.PickupHistory??[];
        var id=job?.Id??Guid.Empty;
        if(pickupJob==id && displayedOffer==offer && displayedAgent==agent && pickupDecisions.SequenceEqual(decisions))return;
        var latest=pickupJob!=id || displayedOffer?.Token!=offer?.Token || decisions.Length!=pickupDecisions.Length;
        pickupJob=id;displayedOffer=offer;displayedAgent=agent;pickupDecisions=decisions.ToArray();
        var pending=offer!=null && agent!=null?PickupPrompt(offer,agent):null;
        var count=decisions.Length+(pending==null?0:1);
        if(count==0){pickupNotice.Content=null;pickupIndex=0;return;}
        var previous=pickupIndex;
        pickupIndex=latest?count-1:Math.Clamp(pickupIndex,0,count-1);
        var deck=new Grid{ClipToBounds=true,Background=Brushes.Transparent};
        var strip=new Canvas{Width=PickupWidth+24};
        deck.Children.Add(strip);
        double top=0,bottom=0;
        const double pitch=80;
        foreach(var decision in decisions){
            var name=decision.Name.Split(" · ")[0];
            var details=new StackPanel();
            var prompt=PickupText(name,decision.Accepted?"#185F49":"#81313A");
            details.Children.Add(prompt);
            var status=Text(decision.Accepted?"Đã chấp nhận":"Đã từ chối",12,decision.Accepted?"#087655":"#BB2436",true);
            status.HorizontalAlignment=HorizontalAlignment.Right;status.Margin=default;
            var footer=new Grid{Margin=new Thickness(0,2,0,0)};
            footer.Children.Add(Views.ChatInvitation.Timestamp(decision.At));
            footer.Children.Add(status);details.Children.Add(footer);
            var item=new Border{
                Width=PickupWidth,Height=pitch-10,Margin=new Thickness(0,5,0,5),
                Child=WithPortrait(name,decision.StaffId,32,details),CornerRadius=new CornerRadius(16),
                Padding=new Thickness(16,5,16,5),BorderThickness=new Thickness(1),
                Background=Color(decision.Accepted?"#E1F9ED":"#FFEBED"),BorderBrush=Color(decision.Accepted?"#ADE8D1":"#FAC4CA")
            };
            int index=strip.Children.Count;
            item.PreviewMouseLeftButtonDown+=(_,e)=>{e.Handled=true;FocusCard(index,true);};
            Canvas.SetLeft(item,12);item.RenderTransform=new TranslateTransform();
            strip.Children.Add(item);
        }
        if(pending!=null){
            pending.Width=PickupWidth;
            Panel.SetZIndex(pending,1);
            Canvas.SetLeft(pending,12);
            pending.RenderTransform=new TranslateTransform();
            // Keep the action under the pointer through mouse-up, even off focus.
            strip.Children.Add(pending);
        }
        void FocusCard(int index,bool animate){
            pickupIndex=index;
            for(int i=0;i<strip.Children.Count;i++){
                var item=(Border)strip.Children[i];
                bool bright=i==index || item==pending;
                item.Opacity=bright?1:0.43;
                item.Effect=bright?WaitingShadow():null;
                int slot=i-index;
                var offset=(TranslateTransform)item.RenderTransform;
                var start=offset.Y;
                offset.BeginAnimation(TranslateTransform.YProperty,null);
                double naturalY=(slot<0?top:bottom)+slot*pitch;
                // Keep one live offer with its original handlers as history scrolls behind it.
                offset.Y=item==pending
                    ? Math.Min(naturalY,Math.Max(0,deck.ActualHeight-item.DesiredSize.Height))
                    : naturalY;
                if(animate && Math.Abs(offset.Y-start)>0.1)
                    offset.BeginAnimation(TranslateTransform.YProperty,new System.Windows.Media.Animation.DoubleAnimation(
                        start,offset.Y,TimeSpan.FromMilliseconds(200)){
                        EasingFunction=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut},
                        FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
            }
        }
        // The selected card starts immediately below the clock. Earlier
        // decisions sit above it, later ones follow in chronological order.
        void ArrangeCards(bool animate){
            if(pickupNotice.Parent is not Grid layout || layout.Children[1] is not Border clock)return;
            top=layout.RowDefinitions[0].ActualHeight;
            bottom=top+clock.ActualHeight;
            int target=pickupIndex;
            if(animate)FocusCard(Math.Clamp(previous,0,count-1),false);
            FocusCard(target,animate);
        }
        bool firstLayout=true;
        double lastTop=-1;
        deck.LayoutUpdated+=Reflow;
        void Reflow(object? sender,EventArgs e){
            if(!deck.IsLoaded || pickupNotice.Content!=deck || pickupNotice.Parent is not Grid layout)return;
            var y=layout.RowDefinitions[0].ActualHeight;
            if(lastTop==y)return;
            lastTop=y;
            ArrangeCards(false);
        }
        deck.SizeChanged+=(_,_)=>{
            ArrangeCards(firstLayout && latest && pickupJob==id);
            firstLayout=false;
        };
        deck.PreviewMouseWheel+=(_,e)=>{
            e.Handled=true;
            FocusCard(Math.Clamp(pickupIndex-Math.Sign(e.Delta),0,count-1),true);
        };
        pickupNotice.Content=deck;
    }
    static TextBlock PickupText(string name,string color){
        var label=Text(name+" muốn được tiếp nhận yêu cầu của bạn?",13,color,true);
        label.Margin=default;label.LineHeight=17;label.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
        label.MaxHeight=35;
        label.TextTrimming=TextTrimming.CharacterEllipsis;label.ToolTip=label.Text;
        return label;
    }
    Border PickupPrompt(PickupOffer offer,Agent agent){
        Photos([agent]);
        var body=new StackPanel();
        var display=agent.Name.Split(" · ")[0];
        body.Children.Add(WithPortrait(display,agent.Id,32,PickupText(display,"#203E5E")));
        var row=new DockPanel{Margin=new Thickness(0,6,0,0)};
        var actions=new StackPanel{Orientation=Orientation.Horizontal};
        void Reply(bool yes)=>SendPickup(new(yes?"approvePickup":"rejectPickup",offer.RequestId,OfferId:offer.Token),actions);
        actions.Children.Add(SupportAction("Chấp nhận","M3.5,10 L8,14.5 L16.5,5.5",()=>Reply(true)));
        actions.Children.Add(SupportAction("Từ chối","M5,5 L15,15 M15,5 L5,15",()=>Reply(false),true));
        DockPanel.SetDock(actions,Dock.Right);row.Children.Add(actions);
        var ratings=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        if(offer.At is {} at){
            var time=Views.ChatInvitation.Timestamp(at);
            time.Margin=new Thickness(0,0,10,0);
            ratings.Children.Add(time);
        }
        ratings.Children.Add(Stars(1,1));
        var average=Text(agent.Votes>0?$"{agent.Average:0.0}":"—",13,"#25435D",true);
        average.VerticalAlignment=VerticalAlignment.Center;
        ratings.Children.Add(average);
        var count=Text($"·  {agent.Votes} đánh giá",12,"#526F88");
        var reviews=Btn(count,()=>review(agent));
        reviews.Margin=default;reviews.Padding=default;reviews.Background=Brushes.Transparent;
        reviews.BorderThickness=default;reviews.FocusVisualStyle=null;reviews.ToolTip="Xem đánh giá";
        reviews.Template=(ControlTemplate)FindResource("HubQuietButton");
        ratings.Children.Add(reviews);
        row.Children.Add(ratings);body.Children.Add(row);
        return new Border{Child=body,CornerRadius=new CornerRadius(16),Padding=new Thickness(16,7,16,7),
            Margin=new Thickness(0,5,0,5),Background=Color("#FFF6D9"),BorderBrush=Color("#F7DB89"),BorderThickness=new Thickness(1)};
    }
    readonly StackPanel waiting=new();
    readonly TextBlock queueTitle=Text("Chờ tiếp nhận",15,bold:true);
    (Guid Id,int Invite,long Minute,int Owner,string Name,bool Other)[]? queueKeys;
    Job[] otherWaiting=[];
    int selfId;
    internal void UpdateWaiting(DeskView data,bool busy){
        if(!staff){ShowPickup(data);return;}
        var next=data.Pickups?.Select(x=>x.RequestId).ToHashSet()??[];
        if(!awaiting.SetEquals(next)||pickupSupported!=(data.Pickups!=null))queueKeys=null;
        awaiting=next;pickupSupported=data.Pickups!=null;
        otherWaiting=data.OtherWaiting??[];
        selfId=data.Self;
        openJobs=data.Jobs.Where(j=>j.Started!=null&&j.Ended==null).ToArray();
        OtherRooms();
        UpdateQueue(data.Jobs,busy&&data.FocusJob==null);
    }
    bool queueBusy;
    internal void UpdateQueue(Job[] jobs,bool busy){
        if(!staff)return;
        var pending=jobs.Concat(otherWaiting).Where(j=>j.Started==null&&j.Ended==null&&!j.Cancelled)
            .OrderBy(j=>j.Invite==0&&j.Automatic).ThenBy(j=>j.Requested).ToArray();
        long Minutes(Job j)=>Math.Max(0,(long)(DateTimeOffset.UtcNow-j.Requested).TotalMinutes);
        var readOnly=otherWaiting.Select(j=>j.Id).ToHashSet();
        var keys=pending.Select(j=>(j.Id,j.Invite,Minutes(j),j.StaffId,j.StaffName,readOnly.Contains(j.Id))).ToArray();
        if(queueBusy==busy&&queueKeys!=null&&queueKeys.SequenceEqual(keys))return;
        queueKeys=keys;queueBusy=busy;
        queueTitle.Text="Chờ tiếp nhận";
        queueTitle.VerticalAlignment=VerticalAlignment.Center;
        waiting.Children.Clear();
        if(pending.Length==0)waiting.Children.Add(Text("Không có yêu cầu đang chờ.",13,"#60768D"));
        foreach(var j in pending){
            var kind=j.Invite!=0?"Chuyển hỗ trợ":j.Automatic?"Chung":"Cá nhân";
            var who=j.Invite!=0?j.Members?.FirstOrDefault(m=>m.Id==j.Inviter)?.Name??j.StaffName:"";
            var elapsed=Minutes(j)+" phút";
            var ownerId=j.Invite!=0?selfId:j.Automatic?0:j.StaffId;
            var ownerName=j.Invite!=0?"Bạn":j.Automatic?"Tất cả":j.StaffName;
            var info=new DockPanel();
            var footer=new DockPanel();
            DockPanel.SetDock(footer,Dock.Bottom);
            info.Children.Add(footer);
            if(!readOnly.Contains(j.Id)){
                var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                var accept=SupportAction("Chấp nhận","M3.5,10 L8,14.5 L16.5,5.5",()=>Accept?.Invoke(j.Id));
                accept.IsEnabled=!busy;
                actions.Children.Add(accept);
                actions.Children.Add(SupportAction("Từ chối","M5,5 L15,15 M15,5 L5,15",()=>Decline?.Invoke(j),true));
                DockPanel.SetDock(actions,Dock.Right);info.Children.Add(actions);
            }
            else if(pickupSupported){
                bool locked=awaiting.Contains(j.Id);
                var ask=SupportAction(locked?"Đang đợi tiếp nhận từ nhân viên khác":"Yêu cầu tiếp nhận",
                    "M6,11.5 V5 A1.35,1.35 0 0 1 8.7,5 V9 M8.7,5 V2.7 A1.35,1.35 0 0 1 11.4,2.7 V9 M11.4,4 A1.35,1.35 0 0 1 14.1,4 V9.5 M14.1,6 A1.35,1.35 0 0 1 16.8,6 V12.5 C16.8,20 8.7,20.8 5.6,15.9 L2,10.6 C1,9 2.7,7.8 4,9.2 L6,11.5",()=>SendPickup(new("pickup",j.Id),info),stroke:1.35);
                ask.IsEnabled=!locked&&!busy;
                DockPanel.SetDock(ask,Dock.Right);info.Children.Add(ask);
            }
            var fields=new StackPanel();
            info.Children.Add(fields);
            var owner=Text(ownerName,13,"#14689D",true);
            owner.TextWrapping=TextWrapping.NoWrap;owner.TextTrimming=TextTrimming.CharacterEllipsis;
            owner.VerticalAlignment=VerticalAlignment.Center;
            fields.Children.Add(WithPortrait(ownerName,ownerId,26,owner));
            var top=new DockPanel{Margin=new Thickness(0,4,0,0)};
            var logo=new Image{Source=string.Equals(j.Source,"3TSoft",StringComparison.OrdinalIgnoreCase)?softLogo.Value:cloudLogo.Value,
                Width=16,Height=16,ToolTip=j.Source,Margin=new Thickness(2,0,4,0)};
            RenderOptions.SetBitmapScalingMode(logo,BitmapScalingMode.HighQuality);
            top.Children.Add(logo);
            var duration=Text(elapsed,11,"#627B93");DockPanel.SetDock(duration,Dock.Right);
            duration.VerticalAlignment=VerticalAlignment.Center;
            duration.Margin=new Thickness(8,0,2,0);
            duration.TextWrapping=TextWrapping.NoWrap;
            footer.Children.Add(duration);
            var name=Text(j.Requester,13,bold:true);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
            top.Children.Add(name);fields.Children.Add(top);
            var body=RequestTitle(j.Content,true);body.ToolTip=null;body.Margin=new Thickness(2,2,2,3);body.FontWeight=FontWeights.Normal;body.FontSize=13;
            footer.Children.Add(body);
            var details=new StackPanel{MaxWidth=520,Margin=new Thickness(6)};
            details.Children.Add(Text("Thông tin yêu cầu",15,bold:true));
            void Field(string label,string value){
                var row=new DockPanel();
                var key=Text(label,12,"#647A90");key.Width=102;row.Children.Add(key);
                row.Children.Add(Text(value,13));details.Children.Add(row);
            }
            Field("Hỗ trợ viên",ownerName);Field("Người yêu cầu",j.Requester);if(j.Account.Length>0)Field("Tài khoản",j.Account);
            Field("Nguồn",j.Source+" · "+kind);
            if(who.Length>0)Field("Chuyển từ",who);
            Field("Thời điểm",j.Requested.LocalDateTime.ToString("dd/MM/yyyy HH:mm")+" · "+elapsed);
            if(!string.IsNullOrWhiteSpace(j.Machine))Field("Tên máy",j.Machine);
            if(!string.IsNullOrWhiteSpace(j.Address))Field("IP",j.Address);
            Field("Nội dung",j.Content);
            if(busy&&!readOnly.Contains(j.Id))details.Children.Add(Text("Kết thúc phiên hiện tại để nhận yêu cầu khác.",12,"#A55705"));
            var card=new Border{Child=info,Padding=new Thickness(9,5,9,6),Margin=new Thickness(1,1,2,6),
                BorderThickness=new Thickness(1),BorderBrush=Color("#D5E5F4"),Background=Color("#F5FAFF"),
                CornerRadius=new CornerRadius(9),ToolTip=details};
            ToolTipService.SetInitialShowDelay(card,250);ToolTipService.SetShowDuration(card,60000);
            waiting.Children.Add(card);
        }
    }
    readonly TextBlock teamName=Text("Nhân viên trực thuộc",16,bold:true);
    readonly Button? teamBack;
    readonly Dictionary<int,(DateTimeOffset At,Agent[] List)> reportsCache=[];
    readonly System.Threading.SemaphoreSlim reportsSlots=new(3);
    async Task<DeskView?> Reports(int id,int rev){
        await reportsSlots.WaitAsync();
        try{
            if(shutdown||rev!=teamVersion)return null;
            if(reportsCache.TryGetValue(id,out var cached)&&DateTimeOffset.UtcNow-cached.At<TimeSpan.FromSeconds(30))
                return new(DateTimeOffset.UtcNow,cached.List,[],[]);
            var result=await fetch(new("reports",StaffId:id));
            if(shutdown||rev!=teamVersion)return null;
            if(result.Error==null)reportsCache[id]=(DateTimeOffset.UtcNow,result.Agents);
            return result;
        }finally{reportsSlots.Release();}
    }
    async void Team(){
        var rev=++teamVersion;
        if(teamBack==null)return;
        teamBack.IsEnabled=path.Count>0;
        teamName.Text=path.Count==0?"Nhân viên trực thuộc":path.Peek().Name;
        teamName.ToolTip=teamName.Text;
        reportCards.Clear();indicators.Clear();people.Children.Clear();
        var result=await Reports(path.Count==0?0:path.Peek().Id,rev);
        if(result==null)return;
        Roster(result.Agents,result.Error);
    }
    async void EnableManager(Agent a,Button button,TextBlock name,int rev){
        var result=await Reports(a.Id,rev);
        if(result?.Agents.Length>0 && result.Error==null && rev==teamVersion){
            name.Text=a.Name+"   ›";
            button.ToolTip="Xem nhân viên trực thuộc";
            button.IsEnabled=true;
            button.Cursor=System.Windows.Input.Cursors.Hand;
        }
    }
    readonly Dictionary<int,string?> photoData=[];
    readonly ResourceDictionary portraits=new();
    void Photos(IEnumerable<Agent> agents){
        foreach(var agent in agents){
            if(agent.Id<=0 || (photoData.TryGetValue(agent.Id,out var old)&&old==agent.Avatar))continue;
            photoData[agent.Id]=agent.Avatar;
            var key="StaffPhoto."+agent.Id;
            portraits.Remove(key);
            if(string.IsNullOrWhiteSpace(agent.Avatar))continue;
            try{
                using var bytes=new MemoryStream(Convert.FromBase64String(agent.Avatar));
                var image=new BitmapImage();
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=88;
                image.StreamSource=bytes;image.EndInit();image.Freeze();
                var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill};
                brush.Freeze();portraits[key]=brush;
            }catch(Exception e) when(e is not OutOfMemoryException){}
        }
    }
    static Grid Portrait(string name,int staffId,int size){
        var portrait=new Grid{VerticalAlignment=VerticalAlignment.Center};
        var circle=new Grid{Width=size,Height=size,Margin=new Thickness(0,0,8,0)};
        var clean=name.Trim();
        var initial=clean.Length==0?"?":System.Globalization.StringInfo.GetNextTextElement(clean).ToUpperInvariant();
        var ink=Color("#0879BF");
        var text=new FormattedText(initial,System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,
            FontWeights.SemiBold,FontStretches.Normal),size*.42,ink,1);
        var shape=text.BuildGeometry(new Point());
        var bounds=shape.Bounds;
        circle.Children.Add(new System.Windows.Shapes.Ellipse{Fill=Color("#DCEEFF")});
        if(clean=="Tất cả" && staffId==0||clean.StartsWith("Nhóm hỗ trợ · ",StringComparison.Ordinal)){
            circle.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M6 9 A3 3 0 1 0 6 3 A3 3 0 1 0 6 9 M1 17 C1 9 11 9 11 17 M13 4 A3 3 0 0 1 13 10 M14 12 Q19 12 19 17"),
                Stretch=Stretch.Uniform,Width=size*.58,Height=size*.58,Stroke=ink,StrokeThickness=size*.048,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center});
        }else if(!bounds.IsEmpty){
            var letter=new System.Windows.Shapes.Path{Data=shape,Fill=ink,Stretch=Stretch.None,
                Width=size,Height=size,IsHitTestVisible=false,RenderTransform=new TranslateTransform(
                    (size-bounds.Width)/2-bounds.Left,(size-bounds.Height)/2-bounds.Top)};
            System.Windows.Automation.AutomationProperties.SetName(letter,initial);
            circle.Children.Add(letter);
        }
        if(staffId>0){
            var photo=new Border{CornerRadius=new CornerRadius(size/2d)};
            photo.SetResourceReference(BackgroundProperty,"StaffPhoto."+staffId);
            circle.Children.Add(photo);
        }
        portrait.Children.Add(circle);
        return portrait;
    }
    static DockPanel WithPortrait(string name,int staffId,int size,FrameworkElement content){
        var line=new DockPanel();
        line.Children.Add(Portrait(name,staffId,size));
        content.VerticalAlignment=VerticalAlignment.Center;
        line.Children.Add(content);
        return line;
    }
    readonly Dictionary<int,bool> presence=[];
    readonly Dictionary<int,(System.Windows.Shapes.Ellipse Dot,TextBlock Label)> indicators=[];
    void UpdatePresence(int id){
        var (dot,label)=indicators[id];
        bool connected=presence.TryGetValue(id,out bool busy);
        string status=!connected?"Ngoại tuyến":busy?"Đang hỗ trợ":"Trực tuyến";
        if(label.Text==status)return;
        label.Text=status;
        label.Foreground=Color(!connected?"#64748B":busy?"#A55705":"#087958");
        dot.Fill=Color(!connected?"#9DADBD":busy?"#F59E0B":"#18B981");
        dot.ToolTip=status;
    }
    readonly List<(int Id,Border Card)> reportCards=[];
    void SortReports(){
        int Rank(int id)=>presence.TryGetValue(id,out var busy)?(busy?1:0):2;
        int at=0;
        foreach(var entry in reportCards.OrderBy(x=>Rank(x.Id))){
            if(people.Children[at]!=entry.Card){
                people.Children.Remove(entry.Card);
                people.Children.Insert(at,entry.Card);
            }
            at++;
        }
    }
    void Roster(Agent[] list,string? error=null){
        reportCards.Clear();
        indicators.Clear();
        Photos(list);
        people.Children.Clear();
        if(!staff)people.Children.Add(Text("Trực tuyến  ·  "+list.Length,16,bold:true));
        if(error!=null){people.Children.Add(Text(error));return;}
        if(list.Length==0)people.Children.Add(Text(staff?"Không có nhân viên trực thuộc.":"Chưa có hỗ trợ viên trực tuyến."));
        foreach(var a in list){
            var p=new StackPanel();
            var line=new DockPanel();
            var portrait=Portrait(a.Name,a.Id,38);
            var dot=new System.Windows.Shapes.Ellipse{Width=12,Height=12,Fill=Color("#18B981"),
                Stroke=Brushes.White,StrokeThickness=2,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,8,0)};
            portrait.Children.Add(dot);
            line.Children.Add(portrait);
            var name=Text(a.Name,14,bold:true);
            var identity=new StackPanel();
            Button Link(FrameworkElement label,Action action,string? tip){
                var b=new Button{Template=(ControlTemplate)FindResource("HubQuietButton"),Background=Brushes.Transparent,BorderThickness=new Thickness(0),Content=label,Padding=new Thickness(0),ToolTip=tip,HorizontalContentAlignment=HorizontalAlignment.Left,Cursor=System.Windows.Input.Cursors.Hand};
                b.Click+=(_,_)=>action();identity.Children.Add(b);return b;
            }
            var nameButton=Link(name,()=>{if(staff){path.Push((a.Id,a.Name));Team();}else review(a);},staff?null:"Xem đánh giá");
            if(staff){
                nameButton.IsEnabled=false;nameButton.Cursor=System.Windows.Input.Cursors.Arrow;
                EnableManager(a,nameButton,name,teamVersion);
            }
            if(staff){
                var status=Text("",11.5,bold:true);
                status.Margin=new Thickness(2,0,2,0);
                identity.Children.Add(status);
                indicators[a.Id]=(dot,status);
                UpdatePresence(a.Id);
            }
            if(!staff){
                var request=SupportAction("Yêu cầu hỗ trợ","M3,11 V9 A7,7 0 0 1 17,9 V12 M3,9 H6 V14 H4 Q3,14 3,13 Z M17,9 H14 V14 H16 Q17,14 17,13 Z M16,14 Q16,17 12,17 H10",()=>create(a));
                request.IsEnabled=current==null;
                DockPanel.SetDock(request,Dock.Right);line.Children.Add(request);
            }
            line.Children.Add(identity);p.Children.Add(line);
            var score=new DockPanel();
            if(a.Votes>0){
                score.Children.Add(Stars(1,1));
                score.Children.Add(Text($"{a.Average:0.0}",12.5,"#233B52",true));
                score.Children.Add(Text($"·  {a.Votes} đánh giá",12,"#526F88"));
            }else score.Children.Add(Text("Xem đánh giá",12,"#0879BF"));
            Link(score,()=>review(a),"Xem đánh giá");
            var card=new Border{Child=p,Padding=new Thickness(1,10,1,10),BorderBrush=Color("#E3EBF2"),BorderThickness=new Thickness(0,0,0,1)};
            people.Children.Add(card);
            if(staff)reportCards.Add((a.Id,card));
        }
        if(staff)SortReports();
    }
}
#endif