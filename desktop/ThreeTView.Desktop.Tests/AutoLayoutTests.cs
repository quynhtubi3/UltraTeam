using System;
using System.Collections.Generic;
using System.Linq;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class AutoLayoutTests {
    [Theory]
    [InlineData(1920,1040,1,1,800,480)]
    [InlineData(1920,1040,1.25,2,1200,675)]
    [InlineData(1920,1040,1,4,1080,640)]
    [InlineData(1280,680,1.5,4,1152,612)]
    public void ViewerDragFloorFitsWorkArea(int w,int h,double scale,int panes,int expectedW,int expectedH){
        Assert.Equal((expectedW,expectedH),ViewerWindow.MinimumTrack(w,h,scale,scale,panes));
    }
    public static IEnumerable<object[]> Matrix(){
        int[] counts=[1,2,3,4,5,6,8,9,12];
        double[] aspects=[16.0/9,16.0/10,21.0/9,4.0/3];
        foreach(var count in counts)foreach(var aspect in aspects)yield return[count,aspect];
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void EverySessionGetsAFittingNonOverlappingPane(int count,double aspect){
        const double width=1920,height=1080,gap=6;
        var items=Enumerable.Range(0,count).Select(_=>new LayoutItem(1,aspect)).ToArray();
        var rects=AutoLayout.Arrange(width,height,items,selectedIndex:count/2,gap:gap);
        Assert.Equal(count,rects.Length);
        foreach(var rect in rects){
            Assert.True(rect.Width>0&&rect.Height>0);
            Assert.InRange(rect.X,-0.01,width);
            Assert.InRange(rect.Y,-0.01,height);
            Assert.True(rect.Right<=width+0.01, $"right {rect.Right} exceeds {width}");
            Assert.True(rect.Bottom<=height+0.01,$"bottom {rect.Bottom} exceeds {height}");
        }
        for(int i=0;i<rects.Length;i++)for(int j=i+1;j<rects.Length;j++){
            var overlapX=Math.Min(rects[i].Right,rects[j].Right)-Math.Max(rects[i].X,rects[j].X);
            var overlapY=Math.Min(rects[i].Bottom,rects[j].Bottom)-Math.Max(rects[i].Y,rects[j].Y);
            Assert.False(overlapX>0.01&&overlapY>0.01,$"panes {i} and {j} overlap");
        }
        var selectedArea=rects[count/2].Area;
        Assert.True(selectedArea>=rects.Max(r=>r.Area)-0.01,"selected session must own the largest pane");
    }

    [Fact]
    public void TwoPaneSplitKeepsTheConfiguredGapExactly(){
        var rects=AutoLayout.Arrange(1920,1080,[new LayoutItem(1,16.0/9),new LayoutItem(1,16.0/9)],gap:6);
        var sideBySide=Math.Max(rects[0].X,rects[1].X)-Math.Min(rects[0].Right,rects[1].Right);
        var stacked=Math.Max(rects[0].Y,rects[1].Y)-Math.Min(rects[0].Bottom,rects[1].Bottom);
        Assert.Equal(6,Math.Max(sideBySide,stacked),3);
        Assert.True(rects.Sum(r=>r.Area)<1920*1080,"spacing must consume some viewport area");
    }

    [Theory]
    [InlineData(640,480,3)]
    [InlineData(1280,720,5)]
    [InlineData(2560,1080,12)]
    [InlineData(3840,2160,9)]
    public void ZeroGapTilesTheWholeViewport(double width,double height,int count){
        var items=Enumerable.Range(0,count).Select(_=>new LayoutItem(1,16.0/9)).ToArray();
        var rects=AutoLayout.Arrange(width,height,items);
        Assert.Equal(width*height,rects.Sum(r=>r.Area),3);
    }

    [Fact]
    public void EmptySelectionProducesNoPanes()=>Assert.Empty(AutoLayout.Arrange(1920,1080,[]));

    [Fact]
    public void SingleSessionFillsTheViewport(){
        var rect=Assert.Single(AutoLayout.Arrange(1920,1080,[new LayoutItem(1,16.0/9)],gap:6));
        Assert.Equal(new LayoutRect(0,0,1920,1080),rect);
    }

    [Fact]
    public void SelectedSessionWinsEvenWithTheLowestWeight(){
        var items=Enumerable.Range(0,6).Select(i=>new LayoutItem(i+1,16.0/9)).ToArray();
        var rects=AutoLayout.Arrange(1920,1080,items,selectedIndex:5,gap:6);
        Assert.Equal(rects.Max(r=>r.Area),rects[5].Area,6);
    }

    [Fact]
    public void HeavierSessionGetsProportionallyMoreArea(){
        var items=new[]{new LayoutItem(3,16.0/9),new LayoutItem(1,16.0/9)};
        var rects=AutoLayout.Arrange(1920,1080,items);
        Assert.True(rects[0].Area>rects[1].Area*1.5);
    }

    [Fact]
    public void PortraitViewportStacksRowsInsteadOfNarrowColumns(){
        var items=new[]{new LayoutItem(1,16.0/9),new LayoutItem(1,16.0/9)};
        var rects=AutoLayout.Arrange(1080,1920,items);
        Assert.Equal(1080,rects[0].Width,3);
        Assert.Equal(960,rects[0].Height,3);
        Assert.Equal(1080,rects[1].Width,3);
    }

    [Fact]
    public void InvalidViewportIsRejected(){
        Assert.Throws<ArgumentOutOfRangeException>(()=>AutoLayout.Arrange(0,1080,[new LayoutItem(1,1)]));
        Assert.Throws<ArgumentOutOfRangeException>(()=>AutoLayout.Arrange(1920,-1,[new LayoutItem(1,1)]));
        Assert.Throws<ArgumentOutOfRangeException>(()=>AutoLayout.Arrange(1920,1080,[new LayoutItem(1,1)],gap:-1));
    }

    [Fact]
    public void SameInputProducesTheSameLayout(){
        var items=Enumerable.Range(0,7).Select(i=>new LayoutItem(1+i%3,16.0/9)).ToArray();
        var first=AutoLayout.Arrange(1920,1080,items,selectedIndex:2,gap:6);
        var second=AutoLayout.Arrange(1920,1080,items,selectedIndex:2,gap:6);
        Assert.Equal(first,second);
    }
}
