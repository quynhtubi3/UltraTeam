#if SUPPORT_SDK
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThreeTView.Support;

namespace ThreeTView.Desktop;

internal sealed class ChatHub : Window
{
    readonly bool staff;
    readonly Func<DeskCommand,Task<DeskView>> fetch;
    readonly Action<Agent?> create;
    readonly Action<Agent> review;
    readonly Action queue;
    readonly StackPanel history=new(), people=new(), head=new(), toolbar=new(){Orientation=Orientation.Horizontal};
    readonly StackPanel pinned=new(), tools=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly ContentControl center=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    readonly TextBox search=new(){Background=Brushes.Transparent,BorderThickness=new Thickness(0),Height=34,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(8,0,8,0),Margin=new Thickness(0)};
    readonly ComboBox filter=new(){Height=32,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,8)};
    readonly List<ThreadSummary> rows=[];
    readonly Stack<(int Id,string Name)> path=new();
    Dictionary<Guid,string> labels=[];
    string? file;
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
        button.Background=Color(selectedCard?"#EAF6FF":"#FFFFFF");
        button.BorderBrush=Color(selectedCard?"#BCDFF8":"#DEE8F1");
        button.BorderThickness=new Thickness(1);
        button.Tag=selectedCard?"ActiveThread":null;
        button.Margin=new Thickness(1,3,1,3);
    }
    FrameworkElement RatingLine(ThreadSummary row){
        var line=new DockPanel{Margin=new Thickness(0,4,0,0)};
        FrameworkElement rating=row.Stars is >=1 and <=5 ? Stars(row.Stars.Value):Text("Chưa đánh giá",11,"#647A90");
        if(!staff && row.Stars is null){
            var score=Btn("★  Đánh giá",()=>RateRequest?.Invoke(row.Id,row.Team.Split(" → ")[^1]));
            score.Padding=new Thickness(8,3,8,3);score.FontSize=12;score.Margin=default;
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
        this.staff=staff;this.fetch=fetch;this.create=create;this.review=review;this.queue=queue;
        if(!App.Current.Resources.Contains("UiTranslator"))
            UiLanguage.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "3TCloud","SupportSdk",staff?"staff":"customer"));
        App.Theme(true,false);
        Title="3TViewer  •  Trò chuyện hỗ trợ";FontFamily=new FontFamily("Segoe UI");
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
        var title=new DockPanel();var reload=IconButton("M16 8 A7 7 0 1 0 16 13 M16 3 V8 H11","Tải lại lịch sử",()=>Load());reload.ToolTip="Tải lại lịch sử";DockPanel.SetDock(reload,Dock.Right);
        title.Children.Add(reload);title.Children.Add(Text("Trò chuyện",20,bold:true));DockTop(left,title);
        var searchLine=new DockPanel();
        searchLine.Children.Add(new TextBlock{Text="\uE721",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,VerticalAlignment=VerticalAlignment.Center,Foreground=Color("#6686A2"),Margin=new Thickness(10,0,2,0)});
        searchLine.Children.Add(search);
        var searchBox=new Grid();
        var hint=Text("Tìm theo tên hoặc yêu cầu",13,"#728AA2");
        hint.Margin=new Thickness(39,0,2,0);hint.VerticalAlignment=VerticalAlignment.Center;hint.IsHitTestVisible=false;
        searchBox.Children.Add(searchLine);searchBox.Children.Add(hint);
        search.TextChanged+=(_,_)=>hint.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        DockTop(left,new Border{Background=Brushes.White,BorderBrush=Color("#CEDFEB"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Margin=new Thickness(1,14,1,8),Child=searchBox});
        filter.Style=(Style)FindResource("HubPicker");DockTop(left,filter);DockTop(left,pinned);
        search.TextChanged+=(_,_)=>Render();filter.SelectionChanged+=(_,_)=>Render();
        left.Children.Add(Scroll(history));
        DockTop(middle,head);
        DockPanel.SetDock(toolbar,Dock.Bottom);
        toolbar.HorizontalAlignment=HorizontalAlignment.Right;
        middle.Children.Add(toolbar);middle.Children.Add(center);
        
        if(!staff)DockTop(right,Btn("＋   Tạo yêu cầu hỗ trợ",()=>create(null),true));
        else{
            var heading=new DockPanel{Margin=new Thickness(0,0,0,7)};
            var all=Btn("Xem tất cả",queue);all.Padding=new Thickness(8,4,8,4);all.FontSize=12;
            DockPanel.SetDock(all,Dock.Right);heading.Children.Add(all);heading.Children.Add(queueTitle);
            DockTop(right,heading);
            var wait=Scroll(waiting);
            void Fit()=>wait.MaxHeight=Math.Max(130,right.ActualHeight*.43);
            right.SizeChanged+=(_,_)=>Fit();Fit();
            DockTop(right,wait);
            DockTop(right,new Border{Height=1,Background=Color("#D9E6F2"),Margin=new Thickness(0,10,0,10)});
        }
        right.Children.Add(Scroll(people));
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
        Closing+=(_,e)=>{if(shutdown)return;e.Cancel=true;Dispatcher.BeginInvoke(new Action(()=>{
            if(shutdown)return;
            if(live!=null)Shrink();else if(staff)Hide();else Exit?.Invoke();
        }));};
        Empty();Load();
    }
    internal void Stop(){shutdown=true;version++;teamVersion++;selection++;Detach();Close();}
    void Detach(){
        center.Content=null;
        tools.Children.Clear();pinned.Children.Clear();pinned.Margin=default;
        live?.RestorePanel();
    }
    void Shrink(){Mini=true;Detach();Hide();live?.Show();}
    internal void Open(){
        Mini=false;Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();
        if(current!=null)Active();
        if(staff)Team();
    }
    internal void Sync(Job? job,SupportConversation? session,Agent[] agents,bool refresh){
        if(!staff)Photos(agents);
        else{
            presence.Clear();
            foreach(var agent in agents)presence[agent.Id]=agent.Started.HasValue;
            foreach(var id in indicators.Keys)UpdatePresence(id);
        }
        var changed=current?.Id!=job?.Id || live!=session;
        if(!changed && current!=null && job!=null && (current.StaffId!=job.StaffId || current.StaffName!=job.StaffName)){
            current=job;
            if(!staff&&!Mini){
                pinned.Children.Clear();tools.Children.Clear();
                Active();
            }
        }
        if(changed){
            Detach();current=job;live=session;
            if(live!=null)live.Enlarge=Open;
            if(job==null){Mini=false;Empty();if(!IsVisible)Show();}
            else if(!Mini)Active();
            Render();
        }
        if(refresh){Load();if(staff)Team();}
        if(!staff && (!online.SequenceEqual(agents)||people.Children.Count==0)){
            online=agents;Roster(agents);
        }
    }
    void Empty(){
        selected=default;selection++;if(tools.Parent is Panel owner)owner.Children.Remove(tools);
        head.Children.Clear();toolbar.Children.Clear();
        var p=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        p.Children.Add(Text("3TViewer",26,"#0879BF",true));
        p.Children.Add(Text("Chọn một yêu cầu để xem lại.",14,"#60768D"));
        p.Children.Add(Btn(staff?"Mở hàng chờ":"Tạo yêu cầu hỗ trợ",()=>{if(staff)queue();else create(null);},true));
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
            else MessageBox.Show(this,"Đang chờ phản hồi hoặc kết nối màn hình.","3TViewer");
        }
        void Audio(){
            if(session==null)return;
            var media=session.Chat.Tools;
            if(!staff || media.Available){session.ToggleAudio();return;}
            if(session.ScreenState.IsEnabled && session.ScreenState.Content is false){
                var menu=new ContextMenu();
                var item=new MenuItem{Header="Yêu cầu chia sẻ màn hình để kết nối âm thanh"};
                item.Click+=(_,_)=>{if(live==session && session.ScreenState.Content is false)session.ToggleScreen();};
                menu.Items.Add(item);menu.IsOpen=true;
            }else MessageBox.Show(this,"Kênh âm thanh chưa sẵn sàng. Vui lòng đợi kết nối màn hình.","3TViewer");
        }
        var screen=MediaTool("ChatScreenGlyph","Chia sẻ màn hình",Screen);
        if(session!=null){
            screen.SetBinding(ContentControl.ContentProperty,new System.Windows.Data.Binding("Content"){Source=session.ScreenState});
            screen.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("ToolTip"){Source=session.ScreenState});
        }else screen.Content=false;
        var camera=MediaTool("ChatCameraGlyph","Camera hai chiều",()=>{});
        if(session!=null){
            camera.SetBinding(ContentControl.ContentProperty,"Chat.Tools");
            camera.SetBinding(Button.CommandProperty,"Chat.Tools.Camera");
            camera.SetBinding(IsEnabledProperty,"Chat.Tools.Available");
            camera.SetBinding(ToolTipProperty,"Chat.Tools.CameraHint");
            ToolTipService.SetShowOnDisabled(camera,true);
            ToolTipService.SetInitialShowDelay(camera,200);
        }else camera.Content=new {CameraPending=false,CameraLive=false};
        var audio=MediaTool("ChatAudioGlyph","Âm thanh",Audio);
        audio.SetBinding(ContentControl.ContentProperty,"Chat.Tools.Live");
        audio.SetBinding(ToolTipProperty,"Chat.Tools.Hint");
        ToolTipService.SetInitialShowDelay(screen,200);
        ToolTipService.SetInitialShowDelay(audio,200);
        if(staff)Add("M2 6 H18 M13 1 L18 6 L13 11 M18 14 H2 M7 9 L2 14 L7 19","Chuyển người hỗ trợ",()=>session?.Transfer?.Invoke());
        Add("M2 8 V2 H18 V18 H12 M2 12 H8 V18 H2 Z M9 10 L14 5","Thu nhỏ",Shrink);
        bool closed=session==null;
        var shackle=closed?"M6 9 V6 A4 4 0 0 1 14 6 V9":"M6 9 V6 A4 4 0 0 1 14 6";
        var end=Add(shackle+" M4 9 H16 Q17 9 17 10 V17 Q17 18 16 18 H4 Q3 18 3 17 V10 Q3 9 4 9 Z M10 13 V15",
            closed?"Đã kết thúc":"Kết thúc hỗ trợ",()=>{if(!closed)CancelPending?.Invoke();});
        var symbol=(System.Windows.Shapes.Path)end.Content;
        symbol.Width=symbol.Height=18;symbol.StrokeThickness=1.65;
        if(!closed){symbol.Stroke=Color("#BF3242");end.Template=(ControlTemplate)FindResource("ChatEndSupport");}
        end.Width=end.Height=32;end.Margin=new Thickness(4,0,0,0);
        ToolTipService.SetShowOnDisabled(end,true);
    }
    void Active(){
        if(current==null)return;
        selected=default;selection++;if(tools.Parent is Panel owner)owner.Children.Remove(tools);
        head.Children.Clear();toolbar.Children.Clear();
        string peer=staff?current.Requester:current.StaffName.Length>0?current.StaffName:"Hỗ trợ trực tuyến";
        if(pinned.Children.Count==0){
            var card=new StackPanel();
            card.Children.Add(Text(live==null?"●  Chờ tiếp nhận":"●  Đang hỗ trợ",12,"#13795B",true));
            card.Children.Add(RequestTitle(current.Content));
            card.Children.Add(WithPortrait(peer,staff?0:current.StaffId,30,Text(peer,13,"#526F88")));
            var back=Btn(card,Active);
            back.ToolTip=RequestTip(current.Content);ToolTipService.SetShowDuration(back,60000);
            card.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=back,Converter=new CardWidth()});
            pinned.Children.Add(back);pinned.Margin=new Thickness(0,0,0,5);
            if(live==null)tools.Children.Add(Btn("Hủy yêu cầu",()=>CancelPending?.Invoke()));
            else{
                HeaderTools(live,tools);
            }
        }
        SelectCard((Button)pinned.Children[0],true);
        ShowHeader(peer,current.Content,current.StaffId,live,tools);
        center.Content=live==null?Text("Đang chờ hỗ trợ viên tiếp nhận…",15,"#0879BF"):live.TakePanel();
        Render();
    }
    void ShowHeader(string peer,string subject,int staffId,SupportConversation? session,StackPanel tools){
        var title=new DockPanel{Margin=new Thickness(0,0,0,7)};
        DockPanel.SetDock(tools,Dock.Right);title.Children.Add(tools);
        if(session!=null){
            var clock=new Views.ChatClock(vertical:true){DataContext=session.Recipient,VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(2,0,9,0)};
            DockPanel.SetDock(clock,Dock.Left);title.Children.Add(clock);
        }
        title.Children.Add(Portrait(peer,staff?0:staffId,36));
        var name=Text(peer,16,bold:true);name.VerticalAlignment=VerticalAlignment.Center;
        name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;name.ToolTip=peer;
        if(staff||session==null){
            var identity=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            name.Margin=new Thickness(2,0,2,0);
            identity.Children.Add(name);
            identity.Children.Add(RequestTitle(subject,true));
            title.Children.Add(identity);
        }else title.Children.Add(name);
        head.Children.Add(title);
    }
    internal Action<Guid,string>? RateRequest;
    internal Action<Guid>? Accept;
    internal Action<Job>? Decline;
    internal void RefreshHistory(){Load();if(staff)Team();}
    async void Load(){
        var rev=++version;
        rows.Clear();more=false;history.Children.Clear();history.Children.Add(Text("Đang tải lịch sử…"));
        do{
            int offset=rows.Count;
            var result=await fetch(new("history",Skip:offset));
            if(rev!=version||shutdown)return;
            if(result.History==null||result.Scope==null||result.Scope.Length!=64||!result.Scope.All(Uri.IsHexDigit)){
                Render();history.Children.Add(Text(result.Error??"Cần cập nhật máy chủ.",13,"#BB3943"));return;
            }
            if(offset==0){
                file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"3TCloud","SupportSdk","labels",result.Scope+".json");
                try{labels=File.Exists(file)?JsonSerializer.Deserialize<Dictionary<Guid,string>>(File.ReadAllText(file))??[]:[];}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){labels=[];file=null;}
            }
            if(!staff)Photos(result.Agents.Where(a=>!online.Any(o=>o.Id==a.Id)));
            rows.AddRange(result.History);
            more=result.History.Length==50;
            Filters();Render();
        }while(more);
    }
    void Filters(){
        var prev=filter.SelectedItem as string;
        var options=new[]{"Tất cả yêu cầu","Chưa phân loại"}.Concat(labels.Values.Distinct().Order()).ToArray();
        filter.ItemsSource=options;filter.SelectedItem=options.Contains(prev)?prev:options[0];
    }
    void Render(){
        history.Children.Clear();

        string q=search.Text.Trim();
        foreach(var row in rows.DistinctBy(x=>x.Id)){
            var tag=labels.GetValueOrDefault(row.Id);
            if(filter.SelectedIndex==1&&tag!=null||filter.SelectedIndex>1&&tag!=filter.SelectedItem as string)continue;
            if(!(row.Subject+" "+row.Requester+" "+row.Team+" "+tag).Contains(q,StringComparison.CurrentCultureIgnoreCase))continue;
            var card=new StackPanel();
            card.Children.Add(RequestTitle(row.Subject));
            string peer=staff?row.Requester:row.Team.Split(" → ")[^1];
            card.Children.Add(WithPortrait(peer,staff?0:row.FinalStaffId,30,
                Text(staff?row.Requester:row.Team,13,"#526F88")));
            card.Children.Add(RatingLine(row));
            if(tag!=null)card.Children.Add(Text("●  "+tag,12,"#0879BF"));
            var button=Btn(card,()=>Read(row));button.ToolTip=RequestTip(row.Subject);ToolTipService.SetShowDuration(button,60000);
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
    async void Read(ThreadSummary row){
        var rev=++selection;selected=row.Id;Render();
        if(pinned.Children.Count>0)SelectCard((Button)pinned.Children[0],false);
        center.Content=Text("Đang tải tin nhắn…");if(tools.Parent is Panel owner)owner.Children.Remove(tools);
        head.Children.Clear();toolbar.Children.Clear();
        var disabled=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,IsEnabled=false,Opacity=.43};
        HeaderTools(null,disabled);
        ShowHeader(staff?row.Requester:row.Team,row.Subject,row.FinalStaffId,null,disabled);
        var endTime=row.Ended.LocalDateTime;
        string timing="Đã kết thúc  ·  "+endTime.ToString("dd/MM/yyyy HH:mm:ss");
        if(row.Started is {} start && start<=row.Ended){
            var span=row.Ended-start;
            var until=endTime.ToString(start.LocalDateTime.Date==endTime.Date?"HH:mm:ss":"dd/MM/yyyy HH:mm:ss");
            timing=$"Bắt đầu {start.LocalDateTime:dd/MM/yyyy HH:mm:ss}  ·  Kết thúc {until}  ·  Hỗ trợ {(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
        }
        var ended=Text(timing,12,"#526F88");
        ended.ToolTip=row.Team;ended.Margin=new Thickness(2,0,2,8);
        head.Children.Add(ended);
        var tag=new ComboBox{Style=(Style)FindResource("HubPicker"),IsEditable=true,Width=155,MaxDropDownHeight=180,VerticalContentAlignment=VerticalAlignment.Center,
            ItemsSource=labels.Values.Distinct().Order().ToArray(),Text=labels.GetValueOrDefault(row.Id)??"",ToolTip="Nhập nhãn mới hoặc để trống để bỏ phân loại"};
        tag.Width=205;tag.Margin=new Thickness(0,2,6,2);
        System.Windows.Automation.AutomationProperties.SetName(tag,"Phân loại yêu cầu");
        toolbar.Children.Add(tag);
        toolbar.Children.Add(Btn("Lưu phân loại",()=>{
            var value=tag.Text.Trim();
            if(file==null||value.Length>40||value is "Tất cả yêu cầu" or "Chưa phân loại"){MessageBox.Show(this,"Không thể lưu nhãn. Chọn tên khác, tối đa 40 ký tự.");return;}
            var copy=new Dictionary<Guid,string>(labels);
            if(value=="")copy.Remove(row.Id);else copy[row.Id]=value;
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file+".tmp",JsonSerializer.Serialize(copy));File.Move(file+".tmp",file,true);
                labels=copy;Filters();filter.SelectedIndex=0;Render();
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){MessageBox.Show(this,"Không thể ghi phân loại trên máy.");}
        }));
        var result=await fetch(new("transcript",row.Id));
        if(shutdown||rev!=selection)return;
        if(result.Error!=null){center.Content=Text(result.Error.Replace("hội thoại","yêu cầu").Replace("đoạn chat","yêu cầu"));return;}
        var archive=new ViewModels.ChatViewModel(_=>Task.CompletedTask);
        // Stored transcripts can exceed the live channel's rolling 200-message buffer.
        archive.History.Add(new ViewModels.ChatLine(row.Requester,row.Subject,!staff,time:""));
        foreach(var line in result.Lines){
            var mine=staff?line.Staff&&line.SenderId==result.Self:!line.Staff;
            var item=new ViewModels.ChatLine(line.Sender,line.Text,mine,time:line.At.LocalDateTime.ToString("HH:mm")){ArchiveSender=row.Team.Contains(" → ")?line.Sender:""};
            archive.History.Add(item);
        }
        var panel=new Views.ChatPanel{DataContext=archive,Padding=new Thickness(6,0,6,4),
            LayoutTransform=new ScaleTransform(1.25,1.25)};
        panel.ComposerBox.MinHeight=40;panel.ComposerBox.IsEnabled=false;panel.ComposerBox.Opacity=.55;
        panel.StatusBar.Visibility=Visibility.Collapsed;
        panel.Archive=true;
        center.Content=panel;
    }
    readonly StackPanel waiting=new();
    readonly TextBlock queueTitle=Text("Yêu cầu hỗ trợ",15,bold:true);
    (Guid Id,int Invite,long Minute)[]? queueKeys;
    bool queueBusy;
    internal void UpdateQueue(Job[] jobs,bool busy){
        if(!staff)return;
        var pending=jobs.Where(j=>j.Started==null&&j.Ended==null&&!j.Cancelled)
            .OrderBy(j=>j.Invite==0&&j.Automatic).ThenBy(j=>j.Requested).ToArray();
        long Minutes(Job j)=>Math.Max(0,(long)(DateTimeOffset.UtcNow-j.Requested).TotalMinutes);
        var keys=pending.Select(j=>(j.Id,j.Invite,Minutes(j))).ToArray();
        if(queueBusy==busy&&queueKeys!=null&&queueKeys.SequenceEqual(keys))return;
        queueKeys=keys;queueBusy=busy;
        queueTitle.Text="Yêu cầu hỗ trợ · "+pending.Length;
        queueTitle.VerticalAlignment=VerticalAlignment.Center;
        waiting.Children.Clear();
        if(pending.Length==0)waiting.Children.Add(Text("Không có yêu cầu đang chờ.",13,"#60768D"));
        foreach(var j in pending){
            var kind=j.Invite!=0?"Chuyển hỗ trợ":j.Automatic?"Chung":"Cá nhân";
            var who=j.Invite!=0?j.Members?.FirstOrDefault(m=>m.Id==j.Inviter)?.Name??j.StaffName:"";
            var elapsed=Minutes(j)+" phút";
            var info=new StackPanel();
            var top=new DockPanel();
            var duration=Text(elapsed,11,"#627B93");DockPanel.SetDock(duration,Dock.Right);
            top.Children.Add(duration);
            var name=Text(j.Requester,14,bold:true);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
            top.Children.Add(name);info.Children.Add(top);
            var body=RequestTitle(j.Content,true);body.ToolTip=null;body.Margin=new Thickness(2,2,2,4);body.FontWeight=FontWeights.Normal;body.FontSize=13;
            info.Children.Add(body);
            info.Children.Add(Text(j.Source+" · "+kind,11.5,"#24618E",true));
            var foot=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=2,Margin=new Thickness(0,3,0,0)};
            var decline=Btn("Từ chối",()=>Decline?.Invoke(j));
            decline.Foreground=Color("#B42B3A");decline.Background=Color("#FFEEF0");
            decline.Template=(ControlTemplate)FindResource("ChatEndSupport");
            var accept=Btn("Chấp nhận",()=>Accept?.Invoke(j.Id),true);
            accept.IsEnabled=!busy;
            foreach(var action in new[]{decline,accept}){
                action.Height=29;action.Padding=new Thickness(2,3,2,3);action.FontSize=12;foot.Children.Add(action);
            }
            info.Children.Add(foot);
            var details=new StackPanel{MaxWidth=520,Margin=new Thickness(6)};
            details.Children.Add(Text("Thông tin yêu cầu",15,bold:true));
            void Field(string label,string value){
                var row=new DockPanel();
                var key=Text(label,12,"#647A90");key.Width=102;row.Children.Add(key);
                row.Children.Add(Text(value,13));details.Children.Add(row);
            }
            Field("Người yêu cầu",j.Requester);Field("Tài khoản",j.Account);
            Field("Nguồn",j.Source+" · "+kind);
            if(who.Length>0)Field("Chuyển từ",who);
            Field("Thời điểm",j.Requested.LocalDateTime.ToString("dd/MM/yyyy HH:mm")+" · "+elapsed);
            if(!string.IsNullOrWhiteSpace(j.Machine))Field("Tên máy",j.Machine);
            if(!string.IsNullOrWhiteSpace(j.Address))Field("IP",j.Address);
            Field("Nội dung",j.Content);
            if(busy)details.Children.Add(Text("Kết thúc phiên hiện tại để nhận yêu cầu khác.",12,"#A55705"));
            var card=new Border{Child=info,Padding=new Thickness(9,5,9,6),Margin=new Thickness(1,1,2,6),
                BorderThickness=new Thickness(1),BorderBrush=Color("#D5E5F4"),Background=Color("#F5FAFF"),
                CornerRadius=new CornerRadius(9),ToolTip=details};
            ToolTipService.SetInitialShowDelay(card,250);ToolTipService.SetShowDuration(card,60000);
            waiting.Children.Add(card);
        }
    }
    async void Team(){
        var rev=++teamVersion;
        people.Children.Clear();people.Children.Add(Text("Đang tải nhân viên…"));
        var result=await fetch(new("reports",StaffId:path.Count==0?0:path.Peek().Id));
        if(shutdown||rev!=teamVersion)return;
        Roster(result.Agents,result.Error);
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
        var letter=Text(initial,size*.42,"#0879BF",true);
        letter.Margin=default;letter.HorizontalAlignment=HorizontalAlignment.Center;letter.VerticalAlignment=VerticalAlignment.Center;
        circle.Children.Add(new Border{CornerRadius=new CornerRadius(size/2d),Background=Color("#DCEEFF"),Child=letter});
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
    void Roster(Agent[] list,string? error=null){
        indicators.Clear();
        Photos(list);
        people.Children.Clear();
        if(staff&&path.Count>0){
            var back=IconButton("M10 2 L2 10 L10 18 M2 10 H20","Quay lại",()=>{path.Pop();Team();});
            var icon=(System.Windows.Shapes.Path)back.Content;icon.StrokeThickness=2.4;
            var caption=new StackPanel{Orientation=Orientation.Horizontal};
            back.Content=null;caption.Children.Add(icon);caption.Children.Add(Text("  Quay lại",13,"#0879BF",true));
            back.Content=caption;back.Width=104;back.HorizontalAlignment=HorizontalAlignment.Left;
            people.Children.Add(back);
        }
        people.Children.Add(Text(staff?path.Count==0?"Nhân viên trực thuộc":path.Peek().Name:"Trực tuyến  ·  "+list.Length,16,bold:true));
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
            var name=Text(a.Name+(staff?"   ›":""),14,bold:true);
            var identity=new StackPanel();
            void Link(FrameworkElement label,Action action,string tip){
                var b=new Button{Template=(ControlTemplate)FindResource("HubQuietButton"),Background=Brushes.Transparent,BorderThickness=new Thickness(0),Content=label,Padding=new Thickness(0),ToolTip=tip,HorizontalContentAlignment=HorizontalAlignment.Left,Cursor=System.Windows.Input.Cursors.Hand};
                b.Click+=(_,_)=>action();identity.Children.Add(b);
            }
            Link(name,()=>{if(staff){path.Push((a.Id,a.Name));Team();}else review(a);},staff?"Xem nhân viên trực thuộc":"Xem đánh giá");
            if(staff){
                var status=Text("",11.5,bold:true);
                status.Margin=new Thickness(2,0,2,0);
                identity.Children.Add(status);
                indicators[a.Id]=(dot,status);
                UpdatePresence(a.Id);
            }
            line.Children.Add(identity);p.Children.Add(line);
            var score=new DockPanel();
            if(a.Votes>0){
                score.Children.Add(Stars(1,1));
                score.Children.Add(Text($"{a.Average:0.0}",12.5,"#233B52",true));
                score.Children.Add(Text($"·  {a.Votes} đánh giá",12,"#526F88"));
            }else score.Children.Add(Text("Xem đánh giá",12,"#0879BF"));
            Link(score,()=>review(a),"Xem đánh giá");
            if(!staff){
                var request=Btn("Yêu cầu hỗ trợ",()=>create(a));
                request.Margin=new Thickness(1,8,1,2);p.Children.Add(request);
            }
            people.Children.Add(new Border{Child=p,Padding=new Thickness(1,10,1,10),BorderBrush=Color("#E3EBF2"),BorderThickness=new Thickness(0,0,0,1)});
        }
    }
}
#endif
