using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ThreeTView.Desktop.Views;

public static class ChatLinks {
    public static readonly DependencyProperty MessageProperty=DependencyProperty.RegisterAttached(
        "Message",typeof(string),typeof(ChatLinks),new PropertyMetadata("",Render));
    public static void SetMessage(TextBlock block,string text)=>block.SetValue(MessageProperty,text);
    public static string GetMessage(TextBlock block)=>(string)block.GetValue(MessageProperty);
    private static readonly Regex Url=new(@"(?<![\w@])(?:https?://|www\.)[^\s<>""“”]+",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static void AppendPlain(TextBlock block,string text){
#if SUPPORT_SDK
        // Preserve sender prefixes and normal runs. URLs are handled separately.
        int offset=0;
        int at;
        while((at=text.IndexOf("👍",offset,StringComparison.Ordinal))>=0){
            if(at>offset)block.Inlines.Add(new Run(text[offset..at]));
            var icon=new System.Windows.Shapes.Path{Width=15,Height=15,Margin=new Thickness(1,0,1,0)};
            icon.SetResourceReference(FrameworkElement.StyleProperty,"LikeArtwork");
            System.Windows.Automation.AutomationProperties.SetName(icon,"Thích");
            block.Inlines.Add(new InlineUIContainer(icon){BaselineAlignment=BaselineAlignment.Center});
            offset=at+2;
            if(offset<text.Length && text[offset] is '\uFE0F' or '\uFE0E')offset++;
        }
        text=text[offset..];
#endif
        if(text.Length>0)block.Inlines.Add(new Run(text));
    }
    private static void Render(DependencyObject sender,DependencyPropertyChangedEventArgs change){
        var block=(TextBlock)sender;
        var text=change.NewValue as string??"";
        block.Inlines.Clear();
        int offset=0;
        foreach(Match match in Url.Matches(text)){
            var label=match.Value.TrimEnd('.',',',';',':','!','?','\'','’');
            if(label.EndsWith(')') && label.Count(c=>c==')')>label.Count(c=>c=='('))label=label[..^1];
            var address=label.StartsWith("www.",StringComparison.OrdinalIgnoreCase)?"https://"+label:label;
            if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http")||uri.Host.Length==0||uri.UserInfo.Length!=0)continue;
            AppendPlain(block,text[offset..match.Index]);
            var link=new Hyperlink(new Run(label)){NavigateUri=uri,ToolTip=uri.AbsoluteUri};
            link.SetBinding(TextElement.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=block});
            link.Click+=(_,e)=>{
                e.Handled=true;
                try{Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}
                catch(Exception error) when(error is Win32Exception or InvalidOperationException){MessageBox.Show("Không mở được trình duyệt.");}
            };
            block.Inlines.Add(link);offset=match.Index+label.Length;
        }
        AppendPlain(block,text[offset..]);
    }
}
