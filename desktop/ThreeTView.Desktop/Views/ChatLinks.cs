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
        foreach(var match in Url.Matches(text).OfType<Match>()){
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
                catch(Exception error) when(error is Win32Exception or InvalidOperationException){ViewerDialog.Show("Không mở được trình duyệt.");}
            };
            block.Inlines.Add(link);offset=match.Index+label.Length;
        }
        AppendPlain(block,text[offset..]);
    }
}

public sealed class BubbleLimit:System.Windows.Data.IValueConverter {
    public object Convert(object value,Type type,object parameter,System.Globalization.CultureInfo culture)
        =>value is double width && width>360?Math.Max(80,width*.90):340d;
    public object ConvertBack(object value,Type type,object parameter,System.Globalization.CultureInfo culture)=>System.Windows.Data.Binding.DoNothing;
}
public sealed class SelectableMessage:RichTextBox {
    public static readonly DependencyProperty MessageProperty=DependencyProperty.Register(nameof(Message),typeof(string),typeof(SelectableMessage),
        new FrameworkPropertyMetadata("",FrameworkPropertyMetadataOptions.AffectsMeasure,(d,e)=>((SelectableMessage)d).UpdateText()));
    public string Message{get=>(string)GetValue(MessageProperty);set=>SetValue(MessageProperty,value);}
    readonly TextBlock measure=new(){TextWrapping=TextWrapping.Wrap};
    public SelectableMessage(){
        IsReadOnly=true;IsDocumentEnabled=true;IsUndoEnabled=false;IsTabStop=false;
        Background=System.Windows.Media.Brushes.Transparent;BorderThickness=Padding=new Thickness(0);
        FocusVisualStyle=null;VerticalScrollBarVisibility=HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        Document.PagePadding=new Thickness(0);Document.ColumnWidth=double.PositiveInfinity;
        PreviewMouseWheel+=(_,e)=>{e.Handled=true; (Parent as UIElement)?.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta){RoutedEvent=MouseWheelEvent});};
    }
    void UpdateText(){
        var source=new TextBlock();
        source.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=this});
        ChatLinks.SetMessage(source,Message);
        var p=new Paragraph{Margin=new Thickness(0)};
        foreach(var part in source.Inlines.ToArray()){
            source.Inlines.Remove(part);
            if(part is Hyperlink link)link.SetBinding(TextElement.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=this});
            p.Inlines.Add(part);
        }
        Document.Blocks.Clear();Document.Blocks.Add(p);measure.Text=Message;
    }
    protected override Size MeasureOverride(Size size){
        measure.FontFamily=FontFamily;measure.FontSize=FontSize;measure.FontWeight=FontWeight;
        measure.Measure(new Size(Math.Max(1,size.Width-14),double.PositiveInfinity));
        double w=Math.Min(size.Width,Math.Ceiling(measure.DesiredSize.Width)+14);
        var measured=base.MeasureOverride(new Size(w,size.Height));
        return new Size(w,Math.Max(measured.Height,measure.DesiredSize.Height));
    }
}
