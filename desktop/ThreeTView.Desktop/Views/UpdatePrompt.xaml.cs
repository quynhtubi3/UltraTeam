using System.Windows;

namespace ThreeTView.Desktop.Views;

public partial class UpdatePrompt : Window
{
    internal UpdatePrompt(Window owner,int revision)
    {
        InitializeComponent();
        Owner=owner;
        Icon=owner.Icon;
        Heading.Text=UiLanguage.Text("Có bản cập nhật mới");
        Description.Text=UiLanguage.Count("Đã có 3TViewer preview.{0}. Ứng dụng sẽ tự tải, cài đặt và mở lại khi không còn phiên điều khiển.",revision);
        Later.Content=UiLanguage.Text("Để sau");
        Install.Content=UiLanguage.Text("Cập nhật ngay");
        Later.Click+=(_,_)=>DialogResult=false;
        Install.Click+=(_,_)=>DialogResult=true;
        Loaded+=(_,_)=>Later.Focus();
    }
}
