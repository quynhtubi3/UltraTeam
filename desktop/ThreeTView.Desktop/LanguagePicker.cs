using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ThreeTView.Desktop;

public partial class MainWindow
{
    private void InitLanguages()
    {
        RenderLanguage();
        LanguageButton.Click += (_,_) => CreateLanguageMenu().IsOpen=true;
    }

    internal ContextMenu CreateLanguageMenu()
    {
        var menu = new ContextMenu {
            PlacementTarget=LanguageButton, Placement=PlacementMode.Bottom, VerticalOffset=5,
            Width=190, FontFamily=FontFamily, FontSize=13, UseLayoutRounding=true,
            Template=(ControlTemplate)FindResource("LanguageMenu")
        };
        for(int i=0;i<UiLanguage.Codes.Length;i++)
        {
            int choice=i;
            var item=new MenuItem {
                Header=UiLanguage.Names[i], Icon=Flag(i), IsChecked=i==UiLanguage.Index,
                Template=(ControlTemplate)FindResource("LanguageChoice"),
                FontWeight=i==UiLanguage.Index ? FontWeights.SemiBold : FontWeights.Normal
            };
            item.Click+=(_,_)=>SelectLanguage(choice,profileRoot);
            menu.Items.Add(item);
        }
        return menu;
    }

    internal void SelectLanguage(int index,string root)
    {
        UiLanguage.Apply(index);
        RenderLanguage();
        UiLanguage.Save(root,index);
    }

    private void RenderLanguage()
    {
        var panel = new StackPanel {Orientation=Orientation.Horizontal};
        panel.Children.Add(Flag(UiLanguage.Index,24));
        var chevron=new System.Windows.Shapes.Path {
            Data=Geometry.Parse("M1,1 L4.5,4.5 8,1"), StrokeThickness=1.4,
            StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round, Margin=new Thickness(7,0,1,0),
            VerticalAlignment=VerticalAlignment.Center
        };
        chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Muted");
        panel.Children.Add(chevron);
        LanguageButton.Content=panel;
        System.Windows.Automation.AutomationProperties.SetHelpText(LanguageButton,UiLanguage.Names[UiLanguage.Index]);
    }

    private static Image Flag(int index,int width=30)
    {
        var group = new DrawingGroup();
        var red=new SolidColorBrush(Color.FromRgb(222,35,40));
        var blue=new SolidColorBrush(Color.FromRgb(20,62,135));
        var white=Brushes.White;
        using(var dc=group.Open())
        {
            var bounds=new Rect(0,0,30,20);
            dc.PushClip(new RectangleGeometry(bounds,3,3));
            void Box(Brush b,double x,double y,double w,double h)=>dc.DrawRectangle(b,null,new Rect(x,y,w,h));
            void Disk(Brush b,double x,double y,double r)=>dc.DrawEllipse(b,null,new Point(x,y),r,r);
            void Star(double x,double y,double radius,double angle=0)
            {
                var geo=new StreamGeometry();
                using(var g=geo.Open())
                {
                    for(int i=0;i<10;i++)
                    {
                        double a=angle+i*Math.PI/5,r=i%2==0?radius:radius*.4;
                        var p=new Point(x+Math.Sin(a)*r,y-Math.Cos(a)*r);
                        if(i==0)g.BeginFigure(p,true,true);else g.LineTo(p,true,false);
                    }
                }
                dc.DrawGeometry(Brushes.Yellow,null,geo);
            }
            Box(index==5 ? white:red,0,0,30,20);
            switch(index)
            {
                case 0: Star(15,10,6.6); break;
                case 1:
                    for(int r=1;r<13;r+=2)Box(white,0,r*20.0/13,30,20.0/13);
                    Box(blue,0,0,13,11);
                    for(int y=2;y<=10;y+=2)for(int x=2;x<13;x+=3)Disk(white,x,y,.62);
                    break;
                case 2: // 简体中文
                case 3: // 繁體中文
                    Star(5,5,3);
                    foreach(var (x,y) in new[]{(10,2),(12,4),(12,7),(10,9)})
                        Star(x,y,1,Math.Atan2(5-x,y-5));
                    break;
                case 4:
                    Box(white,0,0,30,20);
                    dc.PushTransform(new RotateTransform(33.7,15,10));
                    Disk(red,15,10,5);
                    dc.DrawGeometry(blue,null,Geometry.Parse("M10,10 A5,5 0 0 0 20,10 A2.5,2.5 0 0 0 15,10 A2.5,2.5 0 0 1 10,10Z"));
                    dc.Pop();
                    foreach(int x in new[]{-1,1})foreach(int y in new[]{-1,1})
                    {
                        double a=15+x*9,b=10+y*6;
                        dc.PushTransform(new RotateTransform(x*y*33.7,a,b));
                        for(int i=-1;i<=1;i++)
                        {
                            Box(Brushes.Black,a+i*1.5-.5,b-2.6,1,5.2);
                            if(x>0 && y>0 || x*y<0 && (x>0)==(i!=0))Box(white,a+i*1.5-.5,b-.4,1,.8);
                        }
                        dc.Pop();
                    }
                    break;
                case 5: Disk(red,15,10,6); break;
            }
            dc.DrawRoundedRectangle(null,new Pen(new SolidColorBrush(Color.FromArgb(45,0,0,0)),1),bounds,3,3);
            dc.Pop();
        }
        group.Freeze();
        return new Image { Source=new DrawingImage(group),Width=width,Height=width*2/3,VerticalAlignment=VerticalAlignment.Center };
    }
}
