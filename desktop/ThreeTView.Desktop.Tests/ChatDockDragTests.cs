using System.Windows;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class ChatDockDragTests {
    [Fact] public void DockAlwaysFitsPhysicalWorkAreaAtEveryWindowsScale(){
        foreach(var work in new Rect[]{new(0,0,1366,728),new(-1920,-240,1920,1040),
            new(1920,40,1080,1880),new(0,-2160,3840,2080),new(-1280,0,1280,640)})
        for(int percent=100;percent<=500;percent++){
            var scale=Math.Round(96*percent/100d)/96d;
            var dpi=new DpiScale(scale,scale);
            foreach(double y in new[]{0d,.37,1d}){
                var button=DockPlacement.ChatPixels(work,new Size(32,42),dpi,y);
                var hover=DockPlacement.ChatPixels(work,new Size(72,42),dpi,y);
                Assert.True(hover.Contains(button));
                foreach(var rect in new[]{button,hover,DockPlacement.ChatPixels(work,new Size(290,409),dpi,y)}){
                    Assert.True(work.Contains(rect));
                    Assert.Equal(work.Right,rect.Right);
                    Assert.Equal(Math.Round(rect.Left),rect.Left);
                    Assert.Equal(Math.Round(rect.Top),rect.Top);
                }
            }
        }
    }
    [Fact] public void MovingIntoHeaderWithButtonHeldDoesNotStartADrag(){var drag=new ChatDockDrag();Assert.False(drag.TryMove(new(50,50),true,out _));}
    [Fact] public void ReleaseBeforeQueuedMoveCancelsGesture(){var drag=new ChatDockDrag();drag.Begin(new(10,10),new(200,100),true);Assert.False(drag.TryMove(new(50,50),false,out _));Assert.False(drag.TryMove(new(90,90),true,out _));}
    [Fact] public void CaptureLossRequiresAFreshPress(){var drag=new ChatDockDrag();drag.Begin(new(10,10),new(200,100),true);drag.Cancel();Assert.False(drag.TryMove(new(50,50),true,out _));drag.Begin(new(50,50),new(300,200),true);Assert.True(drag.TryMove(new(60,70),true,out var position));Assert.Equal(new Point(310,220),position);}
    [Fact] public void DragRetainsPointerOffsetRatherThanAccumulatingDelta(){var drag=new ChatDockDrag();drag.Begin(new(10,10),new(-500,100),true);Assert.False(drag.TryMove(new(12,11),true,out _));Assert.True(drag.TryMove(new(20,30),true,out var first));Assert.Equal(new Point(-490,120),first);Assert.True(drag.TryMove(new(30,40),true,out var next));Assert.Equal(new Point(-480,130),next);}
    [Fact] public void ReleasedPressNeverArms(){var drag=new ChatDockDrag();drag.Begin(new(10,10),new(200,100),false);Assert.False(drag.TryMove(new(50,50),true,out _));}
}
