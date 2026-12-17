using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ThreeTView.Desktop.Views;

// Ask the Windows file association for its icon without opening a local or remote file.
public sealed class FileTypeIcon : Grid {
    public static readonly DependencyProperty FileNameProperty=DependencyProperty.Register(
        nameof(FileName),typeof(string),typeof(FileTypeIcon),new PropertyMetadata("",(d,_)=>((FileTypeIcon)d).Update()));
    public string FileName {get=>(string)GetValue(FileNameProperty);set=>SetValue(FileNameProperty,value);}
    private static readonly Dictionary<string,BitmapSource> icons=new(StringComparer.OrdinalIgnoreCase);
    private readonly Image image=new(){Stretch=Stretch.Uniform};
    public FileTypeIcon(){
        Width=Height=32;VerticalAlignment=VerticalAlignment.Center;
        var fallback=new TextBlock{Text="\uE8A5",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=23,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        Children.Add(fallback);Children.Add(image);
    }
    private void Update(){
        var ext=Path.GetExtension(FileName??"");
        if(ext.Length>16 || ext.Skip(1).Any(c=>!char.IsAsciiLetterOrDigit(c)))ext="";
        if(!icons.TryGetValue(ext,out var bitmap)){
            bitmap=ShellIcon("document"+ext,FileAttributes.Normal);
            if(bitmap!=null && icons.Count<128)icons.Add(ext,bitmap);
        }
        image.Source=bitmap;
        Children[0].Visibility=bitmap is null?Visibility.Visible:Visibility.Collapsed;
    }
    private static BitmapSource? ShellIcon(string name,FileAttributes attributes){
        const uint useFileAttributes=0x10,requestIcon=0x100;
        if(SHGetFileInfoW(name,(uint)attributes,out var info,(uint)Marshal.SizeOf<ShellInfo>(),useFileAttributes|requestIcon)==IntPtr.Zero || info.Icon==IntPtr.Zero)return null;
        try{
            var bitmap=Imaging.CreateBitmapSourceFromHIcon(info.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }finally{DestroyIcon(info.Icon);}
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct ShellInfo {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string TypeName;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern IntPtr SHGetFileInfoW(string path,uint attributes,out ShellInfo info,uint size,uint flags);
    [DllImport("user32.dll")]private static extern bool DestroyIcon(IntPtr icon);
}
