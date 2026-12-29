using System.Windows;
using System.IO;
using ThreeTView.Desktop.Services;
using ThreeTView.Win7;

namespace ThreeTView.Desktop;

public partial class App
{
#if WIN7_SESSION
    private Mutex? instance;
    protected override void OnExit(ExitEventArgs e){
        instance?.Dispose();
        base.OnExit(e);
    }
#endif
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if WIN7_SESSION
        if(e.Args is [] or ["--receive-support"]){
            if(IntPtr.Size!=4 || !File.Exists(Path.Combine(AppContext.BaseDirectory,"engine","3TViewer.Network.exe"))){
                MessageBox.Show("Thiếu thành phần kết nối Windows 7. Hãy cài lại 3TViewer.","3TViewer");
                Shutdown(3);return;
            }
            DesktopShell.Initialize();
            var root=ProfilePaths.DefaultRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            settingsRoot=root;
            UiLanguage.Load(root);
            bool light=true;
            try{
                string file=Path.Combine(root,"theme.txt");
                light=!File.Exists(file) || File.ReadAllText(file).Trim()=="light";
            }catch(IOException){}
            Theme(light,false);
            instance=new Mutex(true,InstanceName(root),out bool created);
            if(!created){ViewerDialog.Show("3TViewer đang chạy trong hồ sơ này.","3TViewer");Shutdown();return;}
            MainWindow=new MainWindow(root,true,e.Args is ["--receive-support"]);
            MainWindow.Show();
            return;
        }
        if(e.Args is not (["--self-test"] or ["--check-windows"])){Shutdown(2);return;}
#endif
        bool offline=e.Args is ["--self-test"];
        if(IntPtr.Size!=4 || (!offline && e.Args.Length!=0 && e.Args is not ["--check-windows"])){Shutdown(2);return;}
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        Theme(true,false);
        UiLanguage.Apply(0);
        var window=new CheckWindow();
        MainWindow=window;
        if(!offline)
        {
            ShutdownMode=ShutdownMode.OnMainWindowClose;
            window.Show();
        }
        bool passed=await window.RunChecks();
        if(offline)Shutdown(passed ? 0 : 1);
    }
}
