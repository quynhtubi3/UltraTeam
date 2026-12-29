using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using ThreeTView.Desktop.Services;
namespace ThreeTView.Desktop;
public partial class App:Application {
    static App(){
        FrameworkElement.UseLayoutRoundingProperty.OverrideMetadata(typeof(Window),new FrameworkPropertyMetadata(true));
        UIElement.SnapsToDevicePixelsProperty.OverrideMetadata(typeof(Window),new FrameworkPropertyMetadata(true));
        TextOptions.TextFormattingModeProperty.OverrideMetadata(typeof(Window),new FrameworkPropertyMetadata(TextFormattingMode.Display));
    }
#if !SUPPORT_SDK && !WIN7
    private DesktopUpdates? updates;
    private Mutex? instance;
#endif
    private static string? settingsRoot=null;
    internal static Uri IconUri=>new($"pack://application:,,,/{typeof(App).Assembly.GetName().Name};component/Assets/3TViewer.ico");
    public static ImageSource ProductIcon=>System.Windows.Media.Imaging.BitmapFrame.Create(IconUri);
    public static bool IsLight {get;private set;}
    internal static string InstanceName(string root)=>"Local\\NovaRemote-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)))[..24];
#if SUPPORT_SDK
    protected override void OnStartup(StartupEventArgs e)
    {
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        if(e.Args is not (["--support-list"] or ["--staff-host"]) || !Console.IsInputRedirected){Shutdown();return;}
        base.OnStartup(e);
        System.Windows.Forms.Application.EnableVisualStyles();
        if(e.Args[0]=="--staff-host")
        {
            using var context=new StaffHost();
            System.Windows.Forms.Application.Run(context);
        }
        else using(var form=new SupportListForm())
        using(var loop=new System.Windows.Forms.ApplicationContext())
        {
            // Run(Form) shows its main window before the customer command arrives.
            form.FormClosed+=(_,_)=>loop.ExitThread();
            form.StartCustomerHost();
            System.Windows.Forms.Application.Run(loop);
        }
        Shutdown();
    }
#elif !WIN7
    private static bool TryOpenRenamedApp(string[] args){
        var source=Environment.ProcessPath;
        if(source is null || !string.Equals(Path.GetFileName(source),"3TView.exe",StringComparison.OrdinalIgnoreCase))return false;
        var target=Path.Combine(AppContext.BaseDirectory,"3TViewer.exe");
        try{
            using var oldFile=File.OpenRead(source);
            using var newFile=File.OpenRead(target);
            if(!SHA256.HashData(oldFile).SequenceEqual(SHA256.HashData(newFile)))return false;
            var info=new System.Diagnostics.ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory};
            foreach(var arg in args)info.ArgumentList.Add(arg);
            using var process=System.Diagnostics.Process.Start(info);
            return process!=null;
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){return false;}
    }
    protected override void OnStartup(StartupEventArgs e){
        if(e.Args is ["--sdk-v1", ..]){base.OnStartup(e);ShutdownMode=ShutdownMode.OnExplicitShutdown;_=RunPluginAsync(e.Args);return;}
        if(e.Args is ["--apply-zip", ..]){
            Shutdown(ZipUpdate.Apply(e.Args));
            return;
        }
        if(e.Args is ["--verify-update",var nonce] && Guid.TryParseExact(nonce,"N",out _)){
            ZipUpdate.SignalReady(nonce);
            Shutdown();
            return;
        }
        var restarting=e.Args is ["--updated",var token] && Guid.TryParseExact(token,"N",out _);
        if(!restarting && ZipUpdate.InProgress()){Shutdown();return;}
        // Legacy shortcuts after a ZIP upgrade. Forward only ordinary starts, never
        // the update handshake, diagnostics or additional command-line arguments.
        if(e.Args is [] or ["--receive-support"] && TryOpenRenamedApp(e.Args)){
            Shutdown();return;
        }
        DesktopShell.Initialize();base.OnStartup(e);var root=ProfilePaths.DefaultRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));if(e.Args.Length==2 && e.Args[0]=="--diagnostic-profile")root=Path.GetFullPath(e.Args[1]);settingsRoot=root;UiLanguage.Load(root);Theme(ReadTheme(root),persist:false);var name=InstanceName(root);instance=new Mutex(true,name,out bool created);if(!created){ViewerDialog.Show("3TViewer đang chạy trong hồ sơ này.","3TViewer");Shutdown();return;}var window=new MainWindow(root,true,e.Args is ["--receive-support"]);MainWindow=window;window.Show();
        if(restarting)ZipUpdate.SignalReady(e.Args[1]);
        if((restarting || e.Args is [] or ["--receive-support"]) && window.DataContext is ViewModels.MainViewModel vm){
            bool Idle()=>window.IsLoaded && window.IsEnabled && vm.IsIdleForUpdate;
            updates=DesktopUpdates.Start(Idle,revision=>new Views.UpdatePrompt(window,revision).ShowDialog()==true,
                status=>{
                    window.RestartNotice.Text=UiLanguage.Text(status);
                    window.RestartNotice.Visibility=Visibility.Visible;
                },window.Close);
            if(updates is null)return;
            _=Task.Run(async ()=>{
                await Task.Delay(6000);
                try{ZipUpdate.Cleanup();}catch(Exception ex){System.Diagnostics.Trace.WriteLine("Update cache: "+ex.GetType().Name);}
            });
        }
    }
    protected override void OnExit(ExitEventArgs e){if(e.ApplicationExitCode==0)updates?.InstallOnExit();
        updates?.Dispose();instance?.Dispose();base.OnExit(e);}
    private static bool ReadTheme(string root){try{var path=Path.Combine(root,"theme.txt");return !File.Exists(path) || File.ReadAllText(path).Trim()=="light";}catch(IOException){return true;}}
#endif
    public static void Theme(bool light,bool persist=true){IsLight=light;var values=light?new[]{"#F5F6F8","#FFFFFF","#EBF6FC","#D3DEE8","#213547","#566B7E","#0879BF","#FFFFFF","#DEE1E6","#FFFFFF","#5F6368","#E8EAED","#C7CBD1","#1E8E3E","#D99A00","#D93025","#D6E8E5","#294E4B"}:new[]{"#0B1220","#121D2F","#17253B","#26374F","#ECF3FC","#98ABC5","#63BCF1","#09253A","#1A2536","#26334A","#A7B4C6","#202D42","#34445E","#3DDC97","#F5C451","#FF6B6B","#294542","#D0E8E4"};var keys=new[]{"Page","Panel","PanelAlt","Line","Ink","Muted","Accent","AccentInk","TabStrip","TabActiveBg","TabInactiveInk","TabHoverBg","TabOutline","StatusOk","StatusWait","StatusBad","ParkedTabBg","ParkedTabInk"};for(int i=0;i<keys.Length;i++)Current.Resources[keys[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(values[i]));Current.Resources["TabAddHover"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(light?"#A8C7FA":"#415D84"));if(!persist || settingsRoot is null)return;try{Directory.CreateDirectory(settingsRoot);File.WriteAllText(Path.Combine(settingsRoot,"theme.txt"),light?"light":"dark");}catch(IOException){ }}
}
