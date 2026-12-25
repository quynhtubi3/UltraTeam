using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;

namespace ThreeTView.Desktop.Views;
public sealed class ChatClock : Grid
{
    readonly TextBlock time=new(){FontFamily=new FontFamily("Consolas"),FontSize=11,FontWeight=FontWeights.SemiBold,
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock plus=new(){Text="+5",FontSize=11,FontWeight=FontWeights.Bold,Opacity=0,
        HorizontalAlignment=HorizontalAlignment.Center,RenderTransform=new TranslateTransform()};
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    long last=-1;
    readonly TextBlock lower;
    readonly System.Windows.Shapes.Path progress;
    readonly double dashLength;
    readonly Grid face=new();
    public ChatClock():this(false){}
    internal ChatClock(bool vertical){
        DirectFiles.BindDrop(this,_=>{
            if(DataContext is not ChatRecipient {IsAll:false} peer || peer.Chat.Files is not {CanSend:true} files)return null;
            var stamp=files.Generation;
            bool Current()=>IsLoaded && ReferenceEquals(DataContext,peer) && ReferenceEquals(files,peer.Chat.Files) && !peer.Chat.InGroup && files.CanSend && files.Generation==stamp;
            return paths=>Dispatcher.InvokeAsync(async ()=>{
                if(!Current()||Window.GetWindow(this) is not {} owner)return;
                var choice=ChatPanel.ConfirmFiles(owner,paths,[peer.Name]);
                if(choice.Indices.Length==1 && Current())await DirectFiles.SubmitAsync(files,stamp,choice.Paths,false,Current);
            });
        });
        plus.SetResourceReference(TextBlock.ForegroundProperty,"StatusOk");
        Width=vertical?38:42;Height=vertical?38:23;
        UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        time.FontFamily=new FontFamily("Segoe UI");
        time.FontSize=vertical?13:11;time.FontWeight=FontWeights.Bold;
        time.Foreground=new SolidColorBrush(Color.FromRgb(27,57,87));
        lower=new TextBlock{FontFamily=time.FontFamily,FontSize=11,FontWeight=FontWeights.SemiBold,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        lower.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
        FrameworkElement separator;
        if(vertical){
            face.Height=34;
            face.RowDefinitions.Add(new RowDefinition{Height=new GridLength(16)});
            face.RowDefinitions.Add(new RowDefinition{Height=new GridLength(3)});
            face.RowDefinitions.Add(new RowDefinition{Height=new GridLength(15)});
            SetRow(lower,2);
            var tint=Color.FromRgb(84,163,210);
            var line=new LinearGradientBrush{StartPoint=new Point(0,.5),EndPoint=new Point(1,.5)};
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0,tint.R,tint.G,tint.B),0));
            line.GradientStops.Add(new GradientStop(tint,.35));
            line.GradientStops.Add(new GradientStop(tint,.65));
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0,tint.R,tint.G,tint.B),1));
            line.Freeze();
            separator=new Border{Width=16,Height=1,Background=line,VerticalAlignment=VerticalAlignment.Center,
                HorizontalAlignment=HorizontalAlignment.Center,SnapsToDevicePixels=true,Margin=new Thickness(0,2,0,0)};
            SetRow(separator,1);
            face.Children.Add(separator);
        }else{
            Margin=new Thickness(0,0,5,0);
            face.HorizontalAlignment=HorizontalAlignment.Center;
            for(int i=0;i<3;i++)face.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            separator=new TextBlock{Text=":",FontSize=11,FontWeight=FontWeights.Bold,Foreground=time.Foreground,
                Margin=new Thickness(0),VerticalAlignment=VerticalAlignment.Center};
            SetColumn(separator,1);SetColumn(lower,2);face.Children.Add(separator);
        }
        void SyncBlink(object? sender,EventArgs args){
            separator.Opacity=!SystemParameters.ClientAreaAnimation||(args is RenderingEventArgs frame?frame.RenderingTime.Milliseconds:DateTime.UtcNow.Millisecond)<500?1:0;
        }
        Loaded+=(_,_)=>{SyncBlink(null,EventArgs.Empty);CompositionTarget.Rendering+=SyncBlink;};
        Unloaded+=(_,_)=>CompositionTarget.Rendering-=SyncBlink;
        face.Children.Add(time);face.Children.Add(lower);
        double radius=vertical?10:8;
        Children.Add(new Border{Background=Brushes.White,CornerRadius=new CornerRadius(radius+1),Child=face});
        var outline=Geometry.Parse(vertical
            ?"M19,1 H27 A10,10 0 0 1 37,11 V27 A10,10 0 0 1 27,37 H11 A10,10 0 0 1 1,27 V11 A10,10 0 0 1 11,1 Z"
            :"M21,1 H33 A8,8 0 0 1 41,9 V14 A8,8 0 0 1 33,22 H9 A8,8 0 0 1 1,14 V9 A8,8 0 0 1 9,1 Z");
        outline.Freeze();
        // Rounded perimeter in units of the two-DIP stroke.
        dashLength=Width+Height-4-4*radius+Math.PI*radius;
        Children.Add(new System.Windows.Shapes.Path{Data=outline,StrokeThickness=2,
            Stroke=new SolidColorBrush(Color.FromRgb(207,229,246))});
        progress=new System.Windows.Shapes.Path{Data=outline,StrokeThickness=2,StrokeDashCap=PenLineCap.Round,
            Stroke=new LinearGradientBrush(Color.FromRgb(0,125,220),Color.FromRgb(0,181,174),45)};
        Children.Add(progress);
        Children.Add(plus);
        timer.Tick+=(_,_)=>Update();
        Loaded+=(_,_)=>{Update();timer.Start();};
        Unloaded+=(_,_)=>timer.Stop();
        DataContextChanged+=(_,_)=>{last=-1;Update();};
    }
    void Update(){
        if(DataContext is not ChatRecipient peer)return;
        var span=DateTimeOffset.UtcNow-peer.Chat.StartedAt;
        if(span<TimeSpan.Zero)span=TimeSpan.Zero;
        bool hours=span.TotalHours>=1;
        double fraction=(hours?span.TotalMinutes:span.TotalSeconds)%60/60;
        progress.StrokeDashArray=new DoubleCollection{Math.Max(.1,fraction*dashLength),dashLength};
        time.Text=(hours?(int)span.TotalHours:span.Minutes).ToString("00");
        lower.Text=(hours?span.Minutes:span.Seconds).ToString("00");
        System.Windows.Automation.AutomationProperties.SetName(this,hours
            ?$"{time.Text} giờ {lower.Text} phút":$"{time.Text} phút {lower.Text} giây");
        ToolTip=(span.TotalHours<1?"Phút : giây":"Giờ : phút")+" · Thả tệp để gửi";
        long milestone=(long)span.TotalMinutes/5;
        if(last>=0&&milestone>last&&SystemParameters.ClientAreaAnimation){
            var length=TimeSpan.FromSeconds(2.2);
            face.BeginAnimation(OpacityProperty,new DoubleAnimation(.12,1,length));
            plus.BeginAnimation(OpacityProperty,new DoubleAnimation(1,0,length));
            plus.RenderTransform.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(10,-6,length));
        }
        last=milestone;
    }
}