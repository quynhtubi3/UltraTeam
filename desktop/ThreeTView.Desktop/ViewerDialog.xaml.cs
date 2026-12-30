using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Input;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;

namespace ThreeTView.Desktop;

public partial class ViewerDialog:Window
{
    [DllImport("user32.dll")] static extern nint GetActiveWindow();
    internal ViewerDialog(string text,string title,bool question,bool warning,bool defaultYes){
        InitializeComponent();
        Title=string.IsNullOrWhiteSpace(title)?"3TViewer":title;
        Body.Text=text;
        var fallback=new Dictionary<string,string>{
            ["Panel"]="#FFFFFF",["Line"]="#D3DEE8",["Ink"]="#213547",["Muted"]="#566B7E",["Page"]="#F5F6F8",
            ["PanelAlt"]="#EBF6FC",["Accent"]="#0879BF",["AccentInk"]="#FFFFFF",["StatusWait"]="#D99A00"};
        foreach(var (key,color) in fallback)
            if(TryFindResource(key)==null)Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        WarningIcon.Visibility=warning?Visibility.Visible:Visibility.Collapsed;
        InfoIcon.Visibility=!warning&&!question?Visibility.Visible:Visibility.Collapsed;
        Glyph.Visibility=question&&!warning?Visibility.Visible:Visibility.Collapsed;
        var i=UiLanguage.Index;
        Negative.Content=new[]{"Không","No","否","否","아니요","いいえ"}[i];
        Positive.Content=question?new[]{"Có","Yes","是","是","예","はい"}[i]:"OK";
        Negative.Visibility=question?Visibility.Visible:Visibility.Collapsed;
        Negative.IsDefault=question&&!defaultYes;
        Positive.IsDefault=!Negative.IsDefault;
        Loaded+=(_,_)=>{if(Negative.IsDefault)Negative.Focus();else Positive.Focus();};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
    }
    void DragTitle(object sender,MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed)DragMove();}
    void Dismiss(object sender,RoutedEventArgs e)=>Close();
    void Accept(object sender,RoutedEventArgs e)=>DialogResult=true;
    internal static bool Ask(nint owner,string text,string title,bool question,bool warning,bool defaultYes=false){
        if(Thread.CurrentThread.GetApartmentState()!=ApartmentState.STA){
            bool accepted=false;
            var thread=new Thread(()=>accepted=Ask(0,text,title,question,warning,defaultYes));
            thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();return accepted;
        }
        if(owner==0)owner=GetActiveWindow();
        var dialog=new ViewerDialog(text,title,question,warning,defaultYes);
        if(owner!=0)new WindowInteropHelper(dialog).Owner=owner;
        dialog.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog()==true;
    }
    internal static MessageBoxResult Show(string text,string title="3TViewer")=>Show(null,text,title);
    internal static MessageBoxResult Show(Window? owner,string text,string title="3TViewer",MessageBoxButton buttons=MessageBoxButton.OK,MessageBoxImage image=MessageBoxImage.Information,MessageBoxResult initial=MessageBoxResult.None){
        bool choice=buttons==MessageBoxButton.YesNo;
        bool ok=Ask(owner?.IsVisible==true?new WindowInteropHelper(owner).Handle:0,text,title,choice,image==MessageBoxImage.Warning,initial==MessageBoxResult.Yes);
        return !choice?MessageBoxResult.OK:ok?MessageBoxResult.Yes:MessageBoxResult.No;
    }
}
#if SUPPORT_SDK
internal static class SupportDialog {
    internal static Forms.DialogResult Show(string text,string title="3TViewer",Forms.MessageBoxButtons buttons=Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon image=Forms.MessageBoxIcon.Information)=>Show(null,text,title,buttons,image);
    internal static Forms.DialogResult Show(Forms.IWin32Window? owner,string text,string title="3TViewer",Forms.MessageBoxButtons buttons=Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon image=Forms.MessageBoxIcon.Information){
        bool choice=buttons==Forms.MessageBoxButtons.YesNo;
        bool ok=ViewerDialog.Ask(owner?.Handle??IntPtr.Zero,text,title,choice,image==Forms.MessageBoxIcon.Warning);
        return !choice?Forms.DialogResult.OK:ok?Forms.DialogResult.Yes:Forms.DialogResult.No;
    }
}
#endif
