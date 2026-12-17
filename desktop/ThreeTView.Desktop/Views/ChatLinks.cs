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
            block.Inlines.Add(new Run(text[offset..match.Index]));
            var link=new Hyperlink(new Run(label)){NavigateUri=uri,ToolTip=uri.AbsoluteUri};
            link.SetBinding(TextElement.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=block});
            link.Click+=(_,e)=>{
                e.Handled=true;
                try{Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}
                catch(Exception error) when(error is Win32Exception or InvalidOperationException){MessageBox.Show("Không mở được trình duyệt.");}
            };
            block.Inlines.Add(link);offset=match.Index+label.Length;
        }
        block.Inlines.Add(new Run(text[offset..]));
    }
}
