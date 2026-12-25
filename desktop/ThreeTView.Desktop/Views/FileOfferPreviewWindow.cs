using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Interop;
using ThreeTView.Desktop.ViewModels;

namespace ThreeTView.Desktop.Views;

public partial class FileOfferPreviewWindow : Window {
    private sealed record Entry(string Path,string Name,long Length) {
        public string Size=>TransferCard.FormatSize(Length);
    }
    private readonly ObservableCollection<Entry> files=new();
    internal string[] SelectedPaths=>files.Select(file=>file.Path).ToArray();

    private sealed class Destination(string name,int index){
        public string Name {get;}=string.IsNullOrWhiteSpace(name)?"Đối tác":name;
        public int Index {get;}=index;
        public bool Included {get;set;}=true;
    }
    private readonly Destination[] destinations;
    internal int[] SelectedIndices=>destinations.Where(d=>d.Included).Select(d=>d.Index).ToArray();
    public FileOfferPreviewWindow(IEnumerable<string> paths,IReadOnlyList<string> recipients){
        InitializeComponent();
        FileList.ItemsSource=files;
        destinations=recipients.Select((name,index)=>new Destination(name,index)).ToArray();
        RecipientList.ItemsSource=destinations;
        AppendFiles(paths);
        SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(BlockMove);
    }
    internal void AppendFiles(IEnumerable<string> paths){
        var seen=new HashSet<string>(SelectedPaths,StringComparer.OrdinalIgnoreCase);
        var batch=paths.Where(seen.Add).Select(path=>{
            var info=new FileInfo(path);
            return new Entry(path,info.Name,info.Length);
        }).ToArray();
        if(batch.Length+files.Count>FileTransferViewModel.MaximumQueuedFiles)
            throw new IOException("Quá giới hạn tệp.");
        foreach(var entry in batch)files.Add(entry);
        UpdateFooter();
    }
    private void AddFiles(object sender,RoutedEventArgs e){
        var picker=new Microsoft.Win32.OpenFileDialog{Multiselect=true,CheckFileExists=true,Title=UiLanguage.Text("Thêm tệp")};
        if(picker.ShowDialog(this)!=true)return;
        try{AppendFiles(picker.FileNames);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            ViewerDialog.Show(this,"Không thể thêm tệp. Kiểm tra quyền đọc và giới hạn 32 tệp mỗi lần gửi.","3TViewer");
        }
    }
    private void RemoveFile(object sender,RoutedEventArgs e){
        if(sender is not Button { DataContext: Entry file } || !files.Remove(file))return;
        UpdateFooter();
        if(files.Count==0)Close();
    }
    private void UpdateFooter(){
        TotalSize.Text=files.Count==0?UiLanguage.Text("Chưa chọn tệp"):UiLanguage.Count("{0} tệp",files.Count)+" · "+TransferCard.FormatSize(files.Sum(file=>file.Length));
        AddFilesButton.IsEnabled=files.Count<FileTransferViewModel.MaximumQueuedFiles;
        SendButton.IsEnabled=files.Count>0 && destinations.Any(d=>d.Included);
    }
    private void ToggleRecipient(object sender,RoutedEventArgs e){
        if(sender is CheckBox {DataContext:Destination row} box){
            row.Included=box.IsChecked==true;
            UpdateFooter();
            if(!destinations.Any(d=>d.Included))Close();
        }
    }
    private void Confirm(object sender,RoutedEventArgs e){if(SendButton.IsEnabled)DialogResult=true;}
    private void CloseOffersClick(object sender,RoutedEventArgs e)=>DialogResult=false;
    private static IntPtr BlockMove(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
        const int systemCommand=0x0112,moveWindow=0xF010;
        if(message==systemCommand && (wParam.ToInt64()&0xFFF0)==moveWindow)handled=true;
        return IntPtr.Zero;
    }
}
