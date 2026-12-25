using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using ThreeTView.Desktop.ViewModels;

namespace ThreeTView.Desktop.Views;

internal static class DirectFiles {
    internal const string Invalid="Chọn tối đa 32 tệp có sẵn trên máy này. Hãy nén thư mục trước khi gửi.";
    internal static bool Valid(string[] paths)=>paths.Length is >0 and <=FileTransferViewModel.MaximumQueuedFiles &&
        paths.All(p=>Path.IsPathFullyQualified(p) && Path.GetPathRoot(p) is {Length:3} && File.Exists(p));

    internal static async Task SubmitAsync(FileTransferViewModel target,long generation,
        string[] paths,bool group,Func<bool> current){
        foreach(var path in paths){
            if(!current() || !target.CanSend || target.Generation!=generation)return;
            await target.OfferAsync(path,group);
        }
    }

    internal static string[]? ReadFiles(IDataObject data)=>
        data.GetData(DataFormats.FileDrop) is string[] paths && Valid(paths)?paths:null;

    internal static void BindDrop(UIElement area,Func<Point,Action<string[]>?> resolve){
        area.AllowDrop=true;
        void Route(object sender,DragEventArgs e){
            e.Handled=true;
            e.Effects=DragDropEffects.None;
            if((e.AllowedEffects & DragDropEffects.Copy)==0)return;
            try{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop) || resolve(e.GetPosition(area)) is not {} submit)return;
                if(e.RoutedEvent==DragDrop.PreviewDropEvent){
                    var files=ReadFiles(e.Data);
                    if(files==null){
                        area.Dispatcher.InvokeAsync(()=>ViewerDialog.Show(Invalid,"3TViewer"));
                        return;
                    }
                    submit(files);
                }
                e.Effects=DragDropEffects.Copy;
            }catch(Exception ex) when(ex is ExternalException or InvalidOperationException or ArgumentException or NotSupportedException){
                if(e.RoutedEvent==DragDrop.PreviewDropEvent)
                    area.Dispatcher.InvokeAsync(()=>ViewerDialog.Show(Invalid,"3TViewer"));
            }
        }
        area.PreviewDragEnter+=Route;
        area.PreviewDragOver+=Route;
        area.PreviewDrop+=Route;
    }

    // One clipboard snapshot for the selected viewer. File lists outrank text aliases.
    internal static (bool Files,string[]? Parts)? ReadPaste(IDataObject? data,bool canType){
        if(data is null)return null;
        if(data.GetDataPresent(DataFormats.FileDrop))
            return (true,ReadFiles(data));
        if(canType && data.GetData(DataFormats.UnicodeText) is string text)
            return (false,Services.LocalTextPaste.Split(text));
        return null;
    }

    // Do not poll the clipboard. Text and remote Ctrl+V retain their normal routing.
    internal static string[]? Paste(KeyEventArgs e){
        if(e.Handled || e.IsRepeat || e.Key!=Key.V || Keyboard.Modifiers!=ModifierKeys.Control ||
           !LocalConsentInput.IsLocalGesture())return null;
        try{
            if(!Clipboard.ContainsFileDropList())return null;
            e.Handled=true;
            var paths=Clipboard.GetFileDropList().Cast<string>().ToArray();
            if(Valid(paths))return paths;
            ViewerDialog.Show(Invalid,"3TViewer");
        }catch(Exception ex) when(ex is ExternalException or InvalidOperationException){
            if(e.Handled)ViewerDialog.Show("Không đọc được danh sách tệp.","3TViewer");
        }
        return null;
    }
}
