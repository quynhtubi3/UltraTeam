using System.Windows;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
public partial class SettingsWindow:Window {
    private readonly MainViewModel model;
    public SettingsWindow(MainViewModel model){InitializeComponent();this.model=model;DataContext=model;UpdateTheme();MaxHeight=SystemParameters.WorkArea.Height;MaxWidth=SystemParameters.WorkArea.Width;if(model.CurrentProfile is { } profile){ServerUrl.Text=profile.Url;ServerPin.Text=string.Join(",",profile.Pins);Development.IsChecked=profile.Development;RootFile.Text=profile.TrustedRootFile??"";}}
    private void UpdateTheme(){
        LightCheck.Visibility=App.IsLight?Visibility.Visible:Visibility.Hidden;
        DarkCheck.Visibility=App.IsLight?Visibility.Hidden:Visibility.Visible;
        ThemeLightButton.SetResourceReference(BorderBrushProperty,App.IsLight?"Accent":"Line");
        ThemeDarkButton.SetResourceReference(BorderBrushProperty,App.IsLight?"Line":"Accent");
    }
    private void DarkTheme(object sender,RoutedEventArgs e){App.Theme(false);UpdateTheme();}
    private void LightTheme(object sender,RoutedEventArgs e){App.Theme(true);UpdateTheme();}
    private async void RestoreDefault(object sender,RoutedEventArgs e){try{
        var profile=ServiceProfile.BundledDefault(AppContext.BaseDirectory);
        if(ViewerDialog.Show(this,string.Format(UiLanguage.Text("Dùng máy chủ {0} từ bộ cài và thay cấu hình kết nối hiện tại? ID được giữ nguyên. Ứng dụng sẽ xác thực lại, không cài chứng chỉ hoặc đổi firewall."),profile.Url),UiLanguage.Text("3TViewer — Xác nhận máy chủ"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await model.SaveProfileAsync(profile);Close();model.Resume.Execute(null);
    }catch(Exception){Error.Text=UiLanguage.Text("Không dùng được cấu hình mặc định. Hãy nhận bộ cài có cấu hình TLS công cộng hợp lệ từ đơn vị vận hành.");}}
    private async void Save(object sender,RoutedEventArgs e){try{
        var pins=ServerPin.Text.Split([',',';',' ','\t','\r','\n'],StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Trim()).Where(p=>p.Length>0).ToArray();
        var development=Development.IsChecked==true;
        var profile=new ServiceProfile(ServerUrl.Text.Trim(),pins.Length>0?pins[0]:"",string.IsNullOrWhiteSpace(RootFile.Text)?null:RootFile.Text.Trim(),development,pins.Length>0?pins:null,development?"development":"production");
        var current=model.CurrentProfile;
        var unchanged=current is not null && current.Url==profile.Url && current.Pins.SequenceEqual(profile.Pins,StringComparer.OrdinalIgnoreCase) && current.Development==profile.Development && (current.TrustedRootFile??"")==(profile.TrustedRootFile??"") && current.Environment==profile.Environment;
        if(!unchanged)await model.SaveProfileAsync(profile);
        Close();
    }catch(Exception){ServerTab.IsChecked=true;Error.Text=UiLanguage.Text("Không thể lưu. Kiểm tra địa chỉ WSS, mã SHA-256 và CA thử nghiệm.");}}
}
