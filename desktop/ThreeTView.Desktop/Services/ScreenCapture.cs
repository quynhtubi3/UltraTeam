using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ThreeTView.Desktop.Services;
internal static class ScreenCapture {
    internal static string ScreenshotFolder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"3TViewer");
    [StructLayout(LayoutKind.Sequential)] private struct Point32 {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] private struct Rect32 {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfoHeader {public uint Size;public int Width;public int Height;public ushort Planes;public ushort BitCount;public uint Compression;public uint SizeImage;public int XPelsPerMeter;public int YPelsPerMeter;public uint ClrUsed;public uint ClrImportant;}
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo {public BitmapInfoHeader Header;public uint Colors;}
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window,out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window,ref Point32 point);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window,nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc,ref BitmapInfo info,uint usage,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint destination,int x,int y,int width,int height,nint source,int sourceX,int sourceY,uint rop);
    private const uint DibRgbColors=0,SourceCopy=0x00CC0020;
    // Captures the on-screen pixels of the native video child. The window must
    // be visible and unoccluded; a minimized or covered surface yields no image.
    public static string Save(nint window){
        if(window==0||!GetClientRect(window,out var rect))throw new InvalidOperationException("Không xác định được vùng hiển thị.");
        int width=rect.Right-rect.Left,height=rect.Bottom-rect.Top;
        if(width<2||height<2)throw new InvalidOperationException("Vùng hiển thị chưa sẵn sàng.");
        var origin=new Point32{X=rect.Left,Y=rect.Top};
        if(!ClientToScreen(window,ref origin))throw new Win32Exception();
        var screen=GetDC(0);if(screen==0)throw new Win32Exception();
        var memory=CreateCompatibleDC(screen);if(memory==0){ReleaseDC(0,screen);throw new Win32Exception();}
        var info=new BitmapInfo{Header=new BitmapInfoHeader{Size=(uint)Marshal.SizeOf<BitmapInfoHeader>(),Width=width,Height=-height,Planes=1,BitCount=32,Compression=0}};
        var section=CreateDIBSection(memory,ref info,DibRgbColors,out var bits,0,0);
        if(section==0||bits==0){DeleteDC(memory);ReleaseDC(0,screen);throw new Win32Exception();}
        var previous=SelectObject(memory,section);
        try{
            if(!BitBlt(memory,0,0,width,height,screen,origin.X,origin.Y,SourceCopy))throw new Win32Exception();
            var pixels=new byte[width*height*4];Marshal.Copy(bits,pixels,0,pixels.Length);
            var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
            image.Freeze();
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            var folder=ScreenshotFolder;Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,"3TViewer-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".png");
            using var stream=File.Create(path);encoder.Save(stream);return path;
        }finally{
            SelectObject(memory,previous);DeleteObject(section);DeleteDC(memory);ReleaseDC(0,screen);
        }
    }
}