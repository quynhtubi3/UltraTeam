using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class ViewerLayoutTests {
    [Theory]
    [InlineData(ViewerLayoutMode.Tile,0,2,2)] [InlineData(ViewerLayoutMode.Tile,1,2,2)]
    [InlineData(ViewerLayoutMode.Tile,2,2,2)] [InlineData(ViewerLayoutMode.Tile,3,2,2)] [InlineData(ViewerLayoutMode.Tile,4,2,2)]
    [InlineData(ViewerLayoutMode.Columns,4,1,2)] [InlineData(ViewerLayoutMode.Rows,4,2,1)] [InlineData(ViewerLayoutMode.Tabs,4,1,1)]
    public void LayoutFitsTheExistingFourSessionLimit(ViewerLayoutMode mode,int count,int rows,int columns)=>Assert.Equal((rows,columns),ViewerLayout.Shape(mode,count));
    [Theory][InlineData(-1)][InlineData(13)] public void InvalidCapacityIsRejected(int count)=>Assert.Throws<ArgumentOutOfRangeException>(()=>ViewerLayout.Shape(ViewerLayoutMode.Tile,count));
}
