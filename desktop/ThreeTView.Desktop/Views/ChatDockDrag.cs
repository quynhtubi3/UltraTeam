using System.Windows;
namespace ThreeTView.Desktop.Views;
// Gesture bookkeeping only; no OS input injection, capture or remote commands.
public sealed class ChatDockDrag {
    private Point pointer,window;private double threshold;private bool armed;
    public void Begin(Point pointerOrigin,Point windowOrigin,bool primaryDown,double minimumDistance=5){pointer=pointerOrigin;window=windowOrigin;threshold=Math.Max(1,minimumDistance);armed=primaryDown;}
    public void Cancel()=>armed=false;
    public bool TryMove(Point current,bool primaryDown,out Point position){
        position=window;
        if(!armed||!primaryDown){Cancel();return false;}
        var delta=current-pointer;
        if(delta.Length<threshold)return false;
        position=window+delta;return true;
    }
}
