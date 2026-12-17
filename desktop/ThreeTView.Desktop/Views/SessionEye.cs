using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ThreeTView.Desktop.Views;

public sealed class SessionEye : Control {
    public static readonly DependencyProperty OpeningProperty=DependencyProperty.Register(
        nameof(Opening),typeof(double),typeof(SessionEye),
        new FrameworkPropertyMetadata(1d,FrameworkPropertyMetadataOptions.AffectsRender));
    public double Opening { get=>(double)GetValue(OpeningProperty); set=>SetValue(OpeningProperty,value); }

    protected override void OnRender(DrawingContext drawing){
        base.OnRender(drawing);
        drawing.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var open=Math.Clamp(Opening,0,1);
        var pen=new Pen(Foreground,1.35){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        // Symmetric rounded corners, with a single arc at the bottom of a blink.
        var upper=10.4-10*open;
        var lower=10.4+2.2*open;
        var lid=new StreamGeometry();
        using(var path=lid.Open()){
            path.BeginFigure(new Point(1,6.5),true,open>0);
            path.BezierTo(new Point(4.15,upper),new Point(10.85,upper),new Point(14,6.5),true,true);
            if(open>0)path.BezierTo(new Point(10.85,lower),new Point(4.15,lower),new Point(1,6.5),true,true);
        }
        if(open>0.01){
            drawing.PushClip(lid);
            drawing.DrawEllipse(null,new Pen(Foreground,1.1),new Point(7.5,6.5),1.95,1.95);
            drawing.Pop();
        }
        drawing.DrawGeometry(null,pen,lid);
        if(open==0 && !HasAnimatedProperties){
            drawing.DrawLine(pen,new Point(4,8.65),new Point(3,10.1));
            drawing.DrawLine(pen,new Point(11,8.65),new Point(12,10.1));
        }
    }
}
