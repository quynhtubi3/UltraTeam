#if SUPPORT_SDK
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ThreeTView.Support;

namespace ThreeTView.Desktop;
internal sealed partial class ChatHub
{
    string? legacyLabelFile;
    void ForgetLegacyLabel(Guid id){
        if(legacyLabelFile is not {} path || !File.Exists(path))return;
        try{
            var legacy=JsonSerializer.Deserialize<Dictionary<Guid,string>>(File.ReadAllText(path));
            if(legacy?.Remove(id)!=true)return;
            File.WriteAllText(path+".tmp",JsonSerializer.Serialize(legacy));
            File.Move(path+".tmp",path,true);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
    }
    enum FinishMode { Top, End, Modal }

    static Border Timing(ThreadSummary row){
        var grid=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=3};
        var span=row.Started is {} start && start<=row.Ended?row.Ended-start:(TimeSpan?)null;
        void Add(string title,string value,string? tip){
            var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,ToolTip=tip};
            stack.Children.Add(Text(title,11,"#647D96"));
            stack.Children.Add(Text(value,14,"#135F96",true));
            foreach(var item in stack.Children.OfType<TextBlock>()){item.TextAlignment=TextAlignment.Center;item.Margin=new Thickness(0,1,0,1);}
            grid.Children.Add(new Border{Child=stack,BorderThickness=new Thickness(grid.Children.Count>0?1:0,0,0,0),BorderBrush=Color("#E1EBF4")});
        }
        Add("Bắt đầu",row.Started?.LocalDateTime.ToString("HH:mm:ss")??"—",row.Started?.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss"));
        Add("Kết thúc",row.Ended.LocalDateTime.ToString("HH:mm:ss"),row.Ended.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss"));
        Add("Thời lượng",span is {} d?$"{(int)d.TotalHours:00}:{d.Minutes:00}:{d.Seconds:00}":"—",row.Team);
        return new Border{Child=grid,Background=Brushes.White,CornerRadius=new CornerRadius(10),Padding=new Thickness(6,4,6,4),Height=LargeComposerHeight*LargeChatScale,
            BorderBrush=Color("#D9E6F2"),BorderThickness=new Thickness(1),Margin=new Thickness(6*LargeChatScale,0,6*LargeChatScale,6*LargeChatScale)};
    }

    const string ReviewPrompt="Vui lòng đánh giá chất lượng hỗ trợ, để 3TCloud cải thiện tốt hơn.";
    static Border ReviewNotice(bool mini){
        var text=Text(ReviewPrompt,mini?12:13,"#28567A",true);
        text.Inlines.Add(new System.Windows.Documents.LineBreak());
        text.Inlines.Add(new System.Windows.Documents.Run("XIN CẢM ƠN!"){FontStyle=FontStyles.Italic});
        text.TextAlignment=TextAlignment.Center;
        text.LineHeight=mini?17:19;
        text.Margin=default;
        return new Border{Background=Color("#EDF7FF"),CornerRadius=new CornerRadius(9),Child=text,
            Padding=new Thickness(10,8,10,8),Margin=new Thickness(0,0,0,8)};
    }

    SupportConversation? miniReview;
    void CloseMiniReview(){
        var previous=miniReview;
        miniReview=null;
        previous?.Dispose();
    }
    internal void FinishMini(SupportConversation session,bool notify){
        CloseMiniReview();
        miniReview=session;
        live=null;current=null;selected=pendingFinish=Guid.Empty;selection++;version++;
        ClearPinned();
        var body=new StackPanel();
        body.Children.Add(ReviewNotice(true));
        var heading=new DockPanel();
        body.Children.Add(heading);
        void Close(){
            if(miniReview!=session||shutdown)return;
            CloseMiniReview();
            Exit?.Invoke();
        }
        ReviewEditor(session.Id,body,heading,true,(_,_)=>Close());
        var card=new Border{Background=Brushes.White,BorderBrush=Color("#CCDFEE"),BorderThickness=new Thickness(1),
            Padding=new Thickness(9),CornerRadius=new CornerRadius(11),Child=body,Margin=new Thickness(4,4,4,2)};
        session.ShowReview(card,Close);
        if(notify)ViewerDialog.Show(Window.GetWindow(card)??this,"Phiên hỗ trợ đã kết thúc.");
    }
    void ReviewEditor(Guid id,StackPanel content,DockPanel headingRow,bool mini,Action<int,string> complete){
            var stars=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=mini?HorizontalAlignment.Center:HorizontalAlignment.Right};
            headingRow.Children.Add(new Viewbox{Child=stars,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=mini?HorizontalAlignment.Center:HorizontalAlignment.Right});
            var note=new TextBox{TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Height=44,MaxLength=1000,FontSize=13,Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,6,0,7),
                ToolTip="Nội dung đánh giá",VerticalContentAlignment=VerticalAlignment.Top};
            note.Background=Brushes.Transparent;note.BorderThickness=default;
            var editor=new Grid();
            var hint=Text("Nhận xét (nếu có).",13,"#74899E");
            hint.IsHitTestVisible=false;hint.Margin=new Thickness(10,5,0,0);hint.VerticalAlignment=VerticalAlignment.Top;
            note.TextChanged+=(_,_)=>hint.Visibility=note.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            editor.Children.Add(note);editor.Children.Add(hint);
            content.Children.Add(new Border{Child=editor,Background=Color("#F6FAFE"),BorderBrush=Color("#D7E6F3"),
                BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Margin=note.Margin});
            note.Margin=default;
            int score=0;
            var submit=Btn("Xác nhận",Submit,true);submit.HorizontalAlignment=mini?HorizontalAlignment.Center:HorizontalAlignment.Right;
            submit.Margin=default;submit.Padding=new Thickness(18,6,18,6);submit.IsEnabled=false;content.Children.Add(submit);
            void Paint(int count){
                for(int j=0;j<5;j++){
                    var shape=(System.Windows.Shapes.Path)((Button)stars.Children[j]).Content;
                    shape.Fill=Color(j<count?"#FFC32E":"#FFF5D9");shape.Stroke=Color(j<count?"#FFAD08":"#F4BB45");
                }
            }
            for(int n=1;n<=5;n++){
                int rating=n;
                var star=new System.Windows.Shapes.Path{Data=StarShape,Width=24,Height=24,Stretch=Stretch.Uniform,StrokeLineJoin=PenLineJoin.Round,StrokeThickness=1.1};
                var b=Btn(star,()=>{score=rating;Paint(score);submit.IsEnabled=true;});
                b.Template=(ControlTemplate)FindResource("HubQuietButton");b.Background=Brushes.Transparent;b.BorderThickness=default;
                b.Width=33;b.Height=30;b.Padding=new Thickness(3);b.Margin=default;b.ToolTip=$"{n} sao";
                b.MouseEnter+=(_,_)=>Paint(rating);stars.Children.Add(b);
            }
            stars.MouseLeave+=(_,_)=>Paint(score);Paint(0);
            async void Submit(){
                if(score<1||!content.IsEnabled)return;
                content.IsEnabled=false;
                var submitted=SupportListForm.SubmittedText(note.Text);
                var reply=await fetch(new("rate",id,Text:submitted,Stars:score));
                if(shutdown || !content.IsLoaded)return;
                if(reply.Error!=null||reply.RatedRequest!=id){
                    var verify=await fetch(new("history",Skip:Math.Max(0,rows.FindIndex(r=>r.Id==id)/50*50)));
                    if(verify.History?.Any(r=>r.Id==id&&r.Stars==score)!=true){
                        content.IsEnabled=true;
                        if(!shutdown)ViewerDialog.Show(Window.GetWindow(content)??this,reply.Error??"Chưa nhận được xác nhận từ máy chủ.");
                        return;
                    }
                }
                complete(score,submitted);
            }
    }
    FrameworkElement FinishedPanel(ThreadSummary row,Views.ChatPanel panel,FinishMode mode,string? comment=null){
        var root=new Grid{ClipToBounds=false,Margin=new Thickness(0,6,0,0)};
        root.Children.Add(panel);
        var scroll=panel.Lines;
        void ShowRating(int rating,string? review){
            var box=new StackPanel();
            var line=new DockPanel{LastChildFill=false};
            line.Children.Add(Text("Đánh giá",12,"#143A5A",true));
            var rated=Stars(rating,5);DockPanel.SetDock(rated,Dock.Right);line.Children.Add(rated);
            box.Children.Add(line);
            if(!string.IsNullOrWhiteSpace(review)){
                var message=Text(review,11.2);message.TextWrapping=TextWrapping.Wrap;
                message.Margin=new Thickness(0,7,0,0);box.Children.Add(message);
            }
            var saved=new Border{Background=Brushes.White,CornerRadius=new CornerRadius(9),
                BorderBrush=Color("#D7E6F3"),BorderThickness=new Thickness(1),Child=box,
                HorizontalAlignment=HorizontalAlignment.Center,Padding=new Thickness(13,10,13,10),
                Margin=new Thickness(6,12,6,9),Effect=new DropShadowEffect{BlurRadius=7,ShadowDepth=2,Opacity=.12}};
            saved.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=scroll});
            saved.MaxWidth=260;
            ((ViewModels.ChatViewModel)panel.DataContext).History.Add(saved);
        }
        if(!staff && row.Stars is int savedStars)ShowRating(savedStars,comment);
        if(!staff&&(row.Stars!=null||row.Started==null)){
            if(mode==FinishMode.End)panel.Loaded+=(_,_)=>scroll.ScrollIntoView(scroll.Items[^1]);
            return root;
        }
        var shade=new Border{Background=Color("#330F2942")};
        root.Children.Add(shade);
        var content=new StackPanel();
        var heading=Text(staff?"Phân loại":"Đánh giá",15,"#143A5A",true);
        var headingRow=new DockPanel();
        heading.VerticalAlignment=VerticalAlignment.Center;
        heading.HorizontalAlignment=HorizontalAlignment.Left;
        heading.Margin=new Thickness(0,0,8,0);
        if(staff){
            headingRow.Children.Add(new System.Windows.Shapes.Path{
                Data=Geometry.Parse("M2,3 L10,3 L18,11 L11,18 L2,9 Z M6,6 A1,1 0 1 0 8,6 A1,1 0 1 0 6,6"),
                Fill=Color("#E2F3FF"),Stroke=Color("#1688C7"),StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,
                Width=20,Height=20,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)
            });
        }
        headingRow.Children.Add(heading);
        if(!staff && mode==FinishMode.End)content.Children.Add(ReviewNotice(false));
        content.Children.Add(headingRow);
        var card=new Border{Background=Brushes.White,BorderBrush=Color("#CCDFEE"),BorderThickness=new Thickness(1),
            Padding=new Thickness(15,12,15,12),CornerRadius=new CornerRadius(13),Child=content,
            Effect=new DropShadowEffect{Color=Colors.SteelBlue,BlurRadius=15,ShadowDepth=3,Opacity=.18}};

        var floatBox=new Grid{MaxWidth=staff?320:350,Margin=new Thickness(18,0,18,0),RenderTransform=new TranslateTransform()};
        card.Margin=new Thickness(0,10,0,10);
        floatBox.Children.Add(card);
        var pins=new Grid{Margin=new Thickness(23,-5,23,0),VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false};
        foreach(var side in new[]{HorizontalAlignment.Left,HorizontalAlignment.Right}){
            var pin=new Border{Width=9,Height=23,CornerRadius=new CornerRadius(5),HorizontalAlignment=side,
                Background=Color("#39A6E8"),BorderBrush=Color("#208ACA"),BorderThickness=new Thickness(1)};
            pin.Child=new Border{Background=Brushes.White,Width=4,Height=4,CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,3)};
            pins.Children.Add(pin);
        }
        floatBox.Children.Add(pins);root.Children.Add(floatBox);
        var position=mode;
        // End spacers belong to the scrollable transcript. There is no fixed blank band
        // across the viewport when the reader is in the middle of a long conversation.
        var transcript=((ViewModels.ChatViewModel)panel.DataContext).History;
        var leading=new Border{Height=0,IsHitTestVisible=false};
        var trailing=new Border{Height=0,IsHitTestVisible=false};
        void ReserveEnds(double height){
            if(height<=0)return;
            leading.Height=trailing.Height=height;
            if(transcript[0]!=leading){
                transcript.Insert(0,leading);
                transcript.Add(trailing);
            }
        }
        bool adjusting=false;
        void Place(FinishMode to,bool animate){
            if(adjusting||!floatBox.IsVisible&&animate)return;
            double h=floatBox.ActualHeight;
            double from=floatBox.TranslatePoint(new Point(),root).Y;
            position=to;
            bool modal=to==FinishMode.Modal,top=to==FinishMode.Top;
            shade.Visibility=modal?Visibility.Visible:Visibility.Collapsed;
            panel.Effect=modal?new BlurEffect{Radius=1.4}:null;
            panel.IsEnabled=!modal;
            pins.Visibility=top?Visibility.Visible:Visibility.Collapsed;
            floatBox.VerticalAlignment=modal?VerticalAlignment.Center:top?VerticalAlignment.Top:VerticalAlignment.Bottom;
            if(!modal)ReserveEnds(h/((ScaleTransform)panel.LayoutTransform).ScaleY);
            var move=(TranslateTransform)floatBox.RenderTransform;
            move.BeginAnimation(TranslateTransform.YProperty,null);
            if(!animate)return;
            adjusting=true;
            root.UpdateLayout();
            double delta=from-floatBox.TranslatePoint(new Point(),root).Y;

            var slide=new DoubleAnimation(delta,0,TimeSpan.FromMilliseconds(270)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
            slide.Completed+=(_,_)=>adjusting=false;
            move.BeginAnimation(TranslateTransform.YProperty,slide);
        }
        void CloseModal(){
            if(position!=FinishMode.Modal)return;
            if(staff&&labels.ContainsKey(row.Id)){floatBox.Visibility=shade.Visibility=Visibility.Collapsed;panel.Effect=null;panel.IsEnabled=true;return;}
            Place(FinishMode.Top,true);
        }
        root.PreviewMouseWheel+=(_,e)=>{
            if(shade.Visibility==Visibility.Visible && !card.IsMouseOver)e.Handled=true;
        };
        card.MouseWheel+=(_,e)=>{
            if(shade.Visibility==Visibility.Visible)e.Handled=true;
        };
        shade.MouseLeftButtonDown+=(_,e)=>{CloseModal();e.Handled=true;};
        root.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&position==FinishMode.Modal){CloseModal();e.Handled=true;}};
        floatBox.SizeChanged+=(_,_)=>{if(!adjusting&&floatBox.Visibility==Visibility.Visible)Place(position,false);};
        void Done(){
            floatBox.Visibility=shade.Visibility=Visibility.Collapsed;
            panel.IsEnabled=true;panel.Effect=null;
            foreach(var spacer in new[]{leading,trailing}){
                if(spacer.Height<=0)continue;
                var shrink=new DoubleAnimation(spacer.Height,0,TimeSpan.FromMilliseconds(180));
                spacer.BeginAnimation(HeightProperty,shrink);
            }
        }
        if(staff){
            const string empty="Chưa phân loại";
            var old=labels.GetValueOrDefault(row.Id);
            if(string.IsNullOrWhiteSpace(old)||old==empty)old=null;
            var names=categories.Select(c=>c.Name).ToArray();
            string[] options=old!=null&&!names.Contains(old)?[empty,old,..names]:[empty,..names];
            var pick=new ComboBox{Style=(Style)FindResource("HubPicker"),ItemsSource=options,SelectedItem=old??empty,
                IsEditable=false,Background=Brushes.Transparent,Height=34,Margin=new Thickness(0,7,0,2),
                ToolTip=catalogAvailable?"Phân loại":"Cần cập nhật máy chủ và danh mục eZSupport",MaxDropDownHeight=260,
                IsEnabled=catalogAvailable};
            ToolTipService.SetShowOnDisabled(pick,true);
            content.Children.Add(pick);
            bool restoring=false;
            pick.SelectionChanged+=async (_,_)=>{
                if(restoring||pick.SelectedItem is not string choice||choice==(old??empty)||selected!=row.Id)return;
                var category=categories.FirstOrDefault(c=>c.Name==choice);
                void Restore(){
                    restoring=true;pick.SelectedItem=labels.GetValueOrDefault(row.Id)??empty;restoring=false;
                }
                if((choice!=empty && category==null)||!savingCategories.Add(row.Id)){Restore();return;}
                pick.IsEnabled=false;
                try{
                    var reply=await fetch(new("classify",row.Id,CategoryId:category?.Id));
                    if(shutdown)return;
                    if(reply.Error!=null || reply.ClassifiedRequest!=row.Id){
                        Restore();ViewerDialog.Show(this,reply.Error??"Chưa lưu được phân loại.");return;
                    }
                    if(category==null)labels.Remove(row.Id);else labels[row.Id]=category.Name;
                    old=category?.Name;
                    // Discard this machine's pre-SQL value only after the server confirms the change.
                    ForgetLegacyLabel(row.Id);
                    Filters();filter.SelectedIndex=0;Render();
                    if(position==FinishMode.Modal)Done();
                    Load();
                }finally{savingCategories.Remove(row.Id);pick.IsEnabled=true;}
            };
            if(old!=null&&mode!=FinishMode.Modal){Done();return root;}
        }else{
            ReviewEditor(row.Id,content,headingRow,false,(score,submitted)=>{
                if(selected!=row.Id||!root.IsLoaded){Load();return;}
                for(int i=0;i<rows.Count;i++)if(rows[i].Id==row.Id)rows[i]=row with{Stars=score};
                Done();
                ShowRating(score,submitted);
                scroll.ScrollIntoView(scroll.Items[^1]);
                Render();Load();
            });
        }
        floatBox.Measure(new Size(385,double.PositiveInfinity));
        if(mode!=FinishMode.Modal)ReserveEnds(floatBox.DesiredSize.Height/((ScaleTransform)panel.LayoutTransform).ScaleY);
        Place(mode,false);
        panel.Loaded+=(_,_)=>{
            if(mode==FinishMode.End)scroll.ScrollIntoView(scroll.Items[^1]);else scroll.ScrollIntoView(scroll.Items[0]);
            if(mode==FinishMode.Modal){floatBox.Focusable=true;floatBox.Focus();}
        };
        scroll.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{
            if(adjusting||position==FinishMode.Modal||e.VerticalChange==0||e.OriginalSource is not ScrollViewer sv)return;
            if(!floatBox.IsVisible)return;
            var gap=sv.ScrollableHeight-sv.VerticalOffset;
            if(position==FinishMode.Top&&gap<=2&&e.VerticalChange>0)Place(FinishMode.End,true);
            else if(position==FinishMode.End&&gap>2&&e.VerticalChange<0)Place(FinishMode.Top,true);
        }));
        scroll.PreviewMouseWheel+=(_,e)=>{
            if(adjusting||position==FinishMode.Modal||!floatBox.IsVisible)return;
            var viewer=Views.ChatPanel.FindScroll(scroll);
            if(viewer!=null&&viewer.ScrollableHeight<2){
                var target=e.Delta<0?FinishMode.End:FinishMode.Top;
                if(position!=target)Place(target,true);
            }
        };
        return root;
    }
}
#endif
