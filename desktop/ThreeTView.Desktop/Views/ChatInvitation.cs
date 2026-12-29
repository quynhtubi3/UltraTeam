using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;

namespace ThreeTView.Desktop.Views;

internal sealed class ChatInvitation : Border
{
    readonly TextBlock title=new(){TextWrapping=TextWrapping.Wrap,FontSize=12};
    readonly StackPanel actions=new(){Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,6,0,0)};
    readonly DispatcherTimer timeout=new();
#if SUPPORT_SDK
    readonly TextBlock caption=new(){FontSize=11,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,5)};
#endif
    readonly DateTimeOffset expires;
    Action<bool>? reply;

    internal static TextBlock Timestamp(DateTimeOffset at){
        var label=new TextBlock{Text=at.LocalDateTime.ToString("HH:mm"),FontSize=9,Opacity=.78,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        return label;
    }

    internal ChatInvitation(ChatViewModel chat,string text,DateTimeOffset until,Action<bool> answer,bool outgoing=false,string? resolved=null)
    {
        expires=until;reply=answer;
        SetResourceReference(BackgroundProperty,"PanelAlt");
        CornerRadius=new CornerRadius(8);Padding=new Thickness(9);Margin=new Thickness(0,3,0,3);MaxWidth=240;
        title.Text=text;title.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        var panel=new StackPanel();panel.Children.Add(title);panel.Children.Add(actions);Child=panel;
        #if SUPPORT_SDK
        MaxWidth=350;HorizontalAlignment=HorizontalAlignment.Stretch;
        Background=System.Windows.Media.Brushes.White;
        BorderThickness=new Thickness(1);SetResourceReference(BorderBrushProperty,"Line");
        Padding=new Thickness(12,9,12,10);Margin=new Thickness(5,5,5,5);
        caption.Text=outgoing?"Đang chờ phản hồi":"Yêu cầu xác nhận";caption.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
        panel.Children.Insert(0,caption);
        title.LineHeight=17;actions.Margin=new Thickness(0,9,0,0);
        #endif
        foreach(bool yes in new[]{false,true}){
            if(outgoing && yes)continue;
            var b=new Button{Content=yes?"Chấp nhận":"Hủy",Padding=new Thickness(8,4,8,4),Margin=new Thickness(4,0,0,0),FontSize=12};
            #if SUPPORT_SDK
            b.MinWidth=yes?92:66;b.Height=28;b.FontSize=11;b.Padding=new Thickness(8,2,8,2);b.Margin=new Thickness(7,0,0,0);
            #endif
            if(yes){b.SetResourceReference(BackgroundProperty,"Accent");b.SetResourceReference(Control.ForegroundProperty,"AccentInk");}
            b.Click+=(_,_)=>{
                if(reply==null||!LocalConsentInput.IsLocalGesture())return;
                if(DateTimeOffset.UtcNow>=expires){End();return;}
                var callback=reply;End(yes?"Đã chấp nhận":outgoing?"Đã hủy":"Đã từ chối");callback(yes);
            };
            actions.Children.Add(b);
        }
        if(resolved!=null){
            End(resolved);
            var status=panel.Children[panel.Children.Count-1];
            panel.Children.Remove(status);
            var footer=new Grid{Margin=new Thickness(0,4,0,0)};
            ((FrameworkElement)status).Margin=default;
            footer.Children.Add(Timestamp(until));
            footer.Children.Add(status);panel.Children.Add(footer);
            chat.History.Add(this);return;
        }
        timeout.Interval=TimeSpan.FromMilliseconds(Math.Max(1,(until-DateTimeOffset.UtcNow).TotalMilliseconds));
        timeout.Tick+=(_,_)=>End();timeout.Start();
        chat.ShowInvitation(this);
    }
    internal void End(string status="Lời mời đã hết hạn"){
        if(reply==null)return;
        reply=null;timeout.Stop();actions.Children.Clear();actions.Visibility=Visibility.Collapsed;
        #if SUPPORT_SDK
        caption.Visibility=Visibility.Collapsed;
        title.FontSize=11;title.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        Padding=new Thickness(12,7,12,7);Background=System.Windows.Media.Brushes.Transparent;
        #endif
        var result=new TextBlock{Text=status,HorizontalAlignment=HorizontalAlignment.Right,
            FontSize=11,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,4,0,0)};
        result.SetResourceReference(TextBlock.ForegroundProperty,status switch{
            "Đã chấp nhận"=>"StatusOk","Đã từ chối" or "Đã hủy"=>"StatusBad",_=>"Muted"});
        ((StackPanel)Child).Children.Add(result);
    }
}
