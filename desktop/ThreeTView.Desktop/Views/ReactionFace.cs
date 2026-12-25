using System.Windows;
using System.Windows.Media;
namespace ThreeTView.Desktop.Views;

// Draw at the target DPI, including machines with monochrome emoji fonts.
public sealed class ReactionFace:System.Windows.Controls.Decorator
{
    public static readonly DependencyProperty KindProperty=DependencyProperty.Register(nameof(Kind),typeof(int),typeof(ReactionFace),
        new FrameworkPropertyMetadata(0,FrameworkPropertyMetadataOptions.AffectsRender,(sender,e)=>{
            var face=(ReactionFace)sender;
            face.Child=(int)e.NewValue==1?new System.Windows.Controls.Viewbox{
                Child=new System.Windows.Shapes.Path{Style=(Style)face.FindResource("LikeArtwork"),Margin=default}
            }:null;
        }));
    public int Kind{get=>(int)GetValue(KindProperty);set=>SetValue(KindProperty,value);}
    protected override void OnRender(DrawingContext dc){
        base.OnRender(dc);
        if(Kind==1)return;
        dc.PushTransform(new ScaleTransform(ActualWidth/24,ActualHeight/24));
        var ink=Brushes.SaddleBrown;
        var pen=new Pen(ink,1.55){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        void Shape(string path,Brush? fill,Pen? border=null)=>dc.DrawGeometry(fill,border,Geometry.Parse(path));
        if(Kind==2){
            Shape("M12,22 C10,20 1,14 1,8.5 C1,2.5 8,1 12,6 C16,1 23,2.5 23,8.5 C23,14 14,20 12,22 Z",new LinearGradientBrush(new GradientStopCollection{
                new(Color.FromRgb(255,169,160),0),new(Color.FromRgb(255,63,68),.43),new(Color.FromRgb(229,28,54),1)
            },90));
        }else{
            dc.DrawEllipse(new LinearGradientBrush(Kind==6?Colors.OrangeRed:Colors.Gold,Colors.Orange,90),null,new Point(12,12),11,11);
            if(Kind==3){
                Shape("M5,10 Q8,5 10,10 M14,10 Q17,5 19,10",null,pen);
                Shape("M5,13 Q12,15 19,13 C17,22 7,22 5,13 Z",ink);
                Shape("M9,18 Q12,15 15,18 Q12,20 9,18",Brushes.Salmon);
            }else{
                foreach(int x in new[]{8,16})dc.DrawEllipse(ink,null,new Point(x,10),1.45,1.9);
                if(Kind==4)dc.DrawEllipse(ink,null,new Point(12,17),2.7,3.6);
                else Shape("M8,18 Q12,14 16,18",null,pen);
                if(Kind==5)Shape("M5,11 Q0,19 5,19 Q10,19 5,11",Brushes.DeepSkyBlue);
                if(Kind==6)Shape("M5,6 L10,9 M14,9 L19,6",null,pen);
            }
        }
        dc.Pop();
    }
}
