namespace ThreeTView.Desktop.Views;

// A rectangle in viewport pixels. The engine is pure (no WPF types) so the
// scoring logic can be unit tested without creating windows or native surfaces.
public readonly record struct LayoutRect(double X,double Y,double Width,double Height){
    public double Right=>X+Width;
    public double Bottom=>Y+Height;
    public double Area=>Width*Height;
    public double Aspect=>Height>0?Width/Height:1;
}

// One remote screen: higher weight/priority earns more space, aspectRatio is
// the remote resolution ratio (width/height) used to penalise distortion.
public readonly record struct LayoutItem(double Weight,double AspectRatio,int Priority=0);

// Hybrid BSP/guillotine partition. Each group is split on one axis, with the
// split position chosen from several balanced candidates; every candidate is
// scored on aspect distortion, proportional area, narrow-viewport risk,
// selected-session priority and (optionally) movement from the previous layout.
public static class AutoLayout {
    private const double Epsilon=1e-7;

    public static LayoutRect[] Arrange(double width,double height,IReadOnlyList<LayoutItem>? items,int selectedIndex=-1,double gap=0,IReadOnlyList<LayoutRect>? previous=null){
        if(!(width>0)||double.IsInfinity(width)||double.IsNaN(width))throw new ArgumentOutOfRangeException(nameof(width));
        if(!(height>0)||double.IsInfinity(height)||double.IsNaN(height))throw new ArgumentOutOfRangeException(nameof(height));
        if(!(gap>=0)||double.IsInfinity(gap)||double.IsNaN(gap))throw new ArgumentOutOfRangeException(nameof(gap));
        if(items is null||items.Count==0)return [];
        var viewport=new LayoutRect(0,0,width,height);
        var count=items.Count;
        var weights=new double[count];
        var aspects=new double[count];
        var order=new int[count];
        for(int i=0;i<count;i++){
            var item=items[i];
            var weight=item.Weight>0&&!double.IsNaN(item.Weight)?Math.Clamp(item.Weight,0.2,4):1;
            weight*=1+0.35*Math.Max(0,item.Priority);
            if(i==selectedIndex)weight*=1.6;
            weights[i]=weight;
            aspects[i]=item.AspectRatio>0.05&&!double.IsNaN(item.AspectRatio)?item.AspectRatio:16.0/9.0;
            order[i]=i;
        }
        if(selectedIndex<0||selectedIndex>=count)selectedIndex=-1;
        if(count==1)return[Inset(viewport,viewport,gap)];

        // Evaluate a small, bounded set of strategies at the root: automatic
        // axis choice, forced row/column, each with weight- or count-balanced
        // halves. Nested splits stay automatic so the cost is O(n log n).
        (bool? Axis,bool ByCount)[] strategies=[(null,false),(null,true),(true,false),(true,true),(false,false),(false,true)];
        LayoutRect[]? best=null;double bestScore=double.NegativeInfinity;
        foreach(var (axis,byCount) in strategies){
            var built=Build(viewport,order,weights,aspects,axis,byCount);
            for(int i=0;i<built.Length;i++)built[i]=Inset(built[i],viewport,gap);
            var score=Score(built,viewport,weights,aspects,selectedIndex,previous);
            if(score>bestScore){bestScore=score;best=built;}
        }
        var result=best!;

        // The primary session must never be the smallest pane. If the weighting
        // did not already achieve it, hand it the largest rectangle.
        if(selectedIndex>=0){
            int largest=0;
            for(int i=1;i<result.Length;i++)if(result[i].Area>result[largest].Area)largest=i;
            if(largest!=selectedIndex&&result[selectedIndex].Area<result[largest].Area){
                (result[selectedIndex],result[largest])=(result[largest],result[selectedIndex]);
            }
        }
        return result;
    }

    private static LayoutRect[] Build(LayoutRect region,int[] indices,double[] weights,double[] aspects,bool? forcedAxis,bool byCount){
        if(indices.Length==1)return[region];
        var (splitAt,vertical)=ChooseSplit(region,indices,weights,aspects,forcedAxis,byCount);
        var first=new int[splitAt];
        var second=new int[indices.Length-splitAt];
        Array.Copy(indices,0,first,0,first.Length);
        Array.Copy(indices,splitAt,second,0,second.Length);
        double firstWeight=0,totalWeight=0;
        foreach(var index in indices)totalWeight+=weights[index];
        foreach(var index in first)firstWeight+=weights[index];
        var fraction=totalWeight>0?Math.Clamp(firstWeight/totalWeight,0.05,0.95):0.5;
        LayoutRect a,b;
        if(vertical){
            var w=region.Width*fraction;
            a=new LayoutRect(region.X,region.Y,w,region.Height);
            b=new LayoutRect(region.X+w,region.Y,region.Width-w,region.Height);
        }else{
            var h=region.Height*fraction;
            a=new LayoutRect(region.X,region.Y,region.Width,h);
            b=new LayoutRect(region.X,region.Y+h,region.Width,region.Height-h);
        }
        var leftRects=Build(a,first,weights,aspects,null,false);
        var rightRects=Build(b,second,weights,aspects,null,false);
        var merged=new LayoutRect[indices.Length];
        for(int i=0;i<first.Length;i++)merged[i]=leftRects[i];
        for(int i=0;i<second.Length;i++)merged[first.Length+i]=rightRects[i];
        return merged;
    }

    private static (int SplitAt,bool Vertical) ChooseSplit(LayoutRect region,int[] indices,double[] weights,double[] aspects,bool? forcedAxis,bool byCount){
        var n=indices.Length;
        double weightedAspect=0,totalWeight=0;
        foreach(var index in indices){weightedAspect+=aspects[index]*weights[index];totalWeight+=weights[index];}
        weightedAspect=totalWeight>0?weightedAspect/totalWeight:16.0/9.0;
        // A wide region should be carved into columns; a tall one into rows.
        var vertical=forcedAxis??region.Aspect>=weightedAspect;
        var splitAt=n/2;
        if(!byCount){
            double half=totalWeight/2,cumulative=0;
            var bestDistance=double.MaxValue;
            var minSplit=Math.Max(1,n/3);
            var maxSplit=Math.Min(n-1,n-minSplit);
            for(int k=1;k<n;k++){
                cumulative+=weights[indices[k-1]];
                if(k<minSplit||k>maxSplit)continue;
                var distance=Math.Abs(cumulative-half);
                if(distance<bestDistance){bestDistance=distance;splitAt=k;}
            }
        }
        return (Math.Clamp(splitAt,1,n-1),vertical);
    }

    private static double Score(LayoutRect[] rects,LayoutRect viewport,double[] weights,double[] aspects,int selectedIndex,IReadOnlyList<LayoutRect>? previous){
        double totalWeight=0;
        foreach(var weight in weights)totalWeight+=weight;
        var edgeTarget=Math.Min(Math.Min(viewport.Width,viewport.Height)*0.16,240);
        double score=0,selectedArea=0,largestArea=0;
        for(int i=0;i<rects.Length;i++){
            var rect=rects[i];
            score-=weights[i]*Math.Abs(Math.Log(Math.Max(rect.Aspect,1e-6)/aspects[i]));
            var expected=viewport.Area*weights[i]/Math.Max(totalWeight,1e-9);
            score-=0.20*Math.Abs(Math.Log(Math.Max(rect.Area,1e-9)/Math.Max(expected,1e-9)));
            var edge=Math.Min(rect.Width,rect.Height);
            if(edge<edgeTarget)score-=1.5*(1-edge/Math.Max(edgeTarget,1e-9));
            if(previous is not null&&i<previous.Count){
                var old=previous[i];
                if(old.Area>0){
                    var movement=Math.Abs(old.X-rect.X)+Math.Abs(old.Y-rect.Y)+Math.Abs(old.Width-rect.Width)+Math.Abs(old.Height-rect.Height);
                    score-=0.6*movement/(viewport.Width+viewport.Height);
                }
            }
            largestArea=Math.Max(largestArea,rect.Area);
            if(i==selectedIndex)selectedArea=rect.Area;
        }
        if(selectedIndex>=0&&selectedIndex<rects.Length&&selectedArea<largestArea)
            score-=(largestArea-selectedArea)/Math.Max(viewport.Area,1e-9);
        return score;
    }

    private static LayoutRect Inset(LayoutRect rect,LayoutRect viewport,double gap){
        if(gap<=0)return rect;
        var half=gap/2;
        var tolerance=Epsilon*Math.Max(1,Math.Max(viewport.Width,viewport.Height));
        var left=rect.X>tolerance?half:0;
        var top=rect.Y>tolerance?half:0;
        var right=rect.Right<viewport.Right-tolerance?half:0;
        var bottom=rect.Bottom<viewport.Bottom-tolerance?half:0;
        var width=Math.Max(1,rect.Width-left-right);
        var height=Math.Max(1,rect.Height-top-bottom);
        var x=Math.Clamp(rect.X+left,0,Math.Max(0,viewport.Width-width));
        var y=Math.Clamp(rect.Y+top,0,Math.Max(0,viewport.Height-height));
        return new LayoutRect(x,y,width,height);
    }
}
