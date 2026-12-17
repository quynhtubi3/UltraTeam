using System.Windows;
namespace ThreeTView.Desktop.Views;
public static class DockPlacement {
    // Monitor work areas are physical pixels. Round the size first so the
    // right edge cannot overshoot the monitor by one pixel at fractional DPI.
    internal static Rect ChatPixels(Rect work,Size dips,DpiScale dpi,double vertical){
        var pixels=new Size(Math.Max(1,Math.Round(dips.Width*dpi.DpiScaleX)),
                            Math.Max(1,Math.Round(dips.Height*dpi.DpiScaleY)));
        var target=Floating(work,pixels,1,vertical,"right");
        return new Rect(target.Left,Math.Round(target.Top),target.Width,target.Height);
    }
    public static Rect Floating(Rect work,Size desired,double x,double y,string edge){
        var fit=BottomRight(work,desired,0);
        x=double.IsFinite(x)?Math.Clamp(x,0,1):1;y=double.IsFinite(y)?Math.Clamp(y,0,1):1;
        if(edge=="left")x=0;else if(edge=="right")x=1;
        return new(work.Left+(work.Width-fit.Width)*x,work.Top+(work.Height-fit.Height)*y,fit.Width,fit.Height);
    }
    public static Rect BottomRight(Rect area,Size desired,double margin=8){
        if(area.IsEmpty||area.Width<=0||area.Height<=0||!double.IsFinite(desired.Width)||!double.IsFinite(desired.Height)||desired.Width<=0||desired.Height<=0)throw new ArgumentException("Invalid dock bounds.");
        margin=Math.Clamp(margin,0,Math.Min(area.Width,area.Height)/4);
        double width=Math.Min(desired.Width,area.Width-2*margin),height=Math.Min(desired.Height,area.Height-2*margin);
        return new(area.Right-margin-width,area.Bottom-margin-height,width,height);
    }
    // Viewer mode: the compact chat tab lives inside the viewing window's right
    // edge, never over the title/toolbar or the disconnect controls.
    public static Rect InsideRight(Rect viewer,Size desired,double topInset,double bottomInset,double margin=6){
        if(viewer.IsEmpty||viewer.Width<=0||viewer.Height<=0||!double.IsFinite(desired.Width)||!double.IsFinite(desired.Height)||desired.Width<=0||desired.Height<=0)throw new ArgumentException("Invalid dock bounds.");
        margin=Math.Clamp(margin,0,Math.Min(viewer.Width,viewer.Height)/8);
        topInset=Math.Clamp(topInset,0,viewer.Height/4);
        bottomInset=Math.Clamp(bottomInset,0,viewer.Height/4);
        var available=Math.Max(1,viewer.Height-topInset-bottomInset);
        double width=Math.Min(desired.Width,viewer.Width-2*margin),height=Math.Min(desired.Height,available);
        return new(viewer.Right-margin-width,viewer.Top+topInset,width,height);
    }
}
