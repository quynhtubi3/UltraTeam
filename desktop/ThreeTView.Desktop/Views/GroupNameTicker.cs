using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ThreeTView.Desktop.Views;

public sealed class GroupNameTicker : Canvas {
    public static readonly DependencyProperty NamesProperty=DependencyProperty.Register(
        nameof(Names),typeof(string),typeof(GroupNameTicker),new PropertyMetadata("",(d,_)=>((GroupNameTicker)d).Refresh()));
    public string Names {get=>(string)GetValue(NamesProperty);set=>SetValue(NamesProperty,value);}
    private readonly TextBlock text=new(){FontSize=11};
    private readonly TextBlock next=new(){FontSize=11};
    private readonly TranslateTransform slide=new();

    public GroupNameTicker(){
        Height=17;
        ClipToBounds=true;
        VerticalAlignment=VerticalAlignment.Center;
        Children.Add(text);
        Children.Add(next);
        text.RenderTransform=next.RenderTransform=slide;
        SizeChanged+=(_,_)=>Refresh();
        IsVisibleChanged+=(_,_)=>Refresh();
        Loaded+=(_,_)=>Refresh();
        Unloaded+=(_,_)=>slide.BeginAnimation(TranslateTransform.XProperty,null);
    }

    private void Refresh(){
        slide.BeginAnimation(TranslateTransform.XProperty,null);
        text.Text=next.Text=Names;
        System.Windows.Automation.AutomationProperties.SetName(this,Names);
        next.Visibility=Visibility.Collapsed;
        if(!IsLoaded || !IsVisible || ActualWidth<=0 || Names.Length==0)return;
        text.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        SetTop(text,(Height-text.DesiredSize.Height)/2);
        if(!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast){ToolTip=Names;return;}
        ToolTip=null;
        double distance=Math.Max(ActualWidth,text.DesiredSize.Width+24);
        SetLeft(next,distance);
        SetTop(next,GetTop(text));
        next.Visibility=Visibility.Visible;
        var animation=new DoubleAnimation(0,-distance,TimeSpan.FromSeconds(distance/26)){
            RepeatBehavior=RepeatBehavior.Forever
        };
        Timeline.SetDesiredFrameRate(animation,30);
        slide.BeginAnimation(TranslateTransform.XProperty,animation);
    }
}
