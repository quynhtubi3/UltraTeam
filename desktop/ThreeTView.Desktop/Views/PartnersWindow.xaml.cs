using System.Windows;
using ThreeTView.Desktop.Services;
namespace ThreeTView.Desktop.Views;
public partial class PartnersWindow:Window {
    private readonly PartnerStore store;
    private readonly Action<string> select;
    public PartnersWindow(PartnerStore store,Action<string> select){InitializeComponent();this.store=store;this.select=select;Reload();}
    private void Reload(){var query=Search.Text.Trim();var rows=store.Load().Where(p=>p.Id.Contains(query,StringComparison.OrdinalIgnoreCase)||p.Name.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();Partners.ItemsSource=rows;Empty.Visibility=rows.Length==0?Visibility.Visible:Visibility.Collapsed;}
    private void SearchChanged(object sender,System.Windows.Controls.TextChangedEventArgs e){if(store is not null)Reload();}
    private void Choose(object sender,RoutedEventArgs e){if(Partners.SelectedItem is not PartnerEntry entry)return;select(entry.Id);Close();}
    private void Remove(object sender,RoutedEventArgs e){if(Partners.SelectedItem is not PartnerEntry entry)return;Change(()=>store.Remove(entry.Id));}
    private void Clear(object sender,RoutedEventArgs e){if(ViewerDialog.Show(this,"Xóa toàn bộ lịch sử đối tác trên máy này?","3TViewer",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;Change(store.Clear);}
    private void Change(Action action){
        try{action();Reload();}
        catch(Exception error) when(error is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException){ViewerDialog.Show(this,"Không cập nhật được lịch sử. Kiểm tra quyền truy cập và dung lượng đĩa.","3TViewer",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
