namespace ThreeTView.Desktop.Views;
public enum ViewerLayoutMode {Tabs,Tile,Columns,Rows,Auto}
public static class ViewerLayout {
    public static (int Rows,int Columns) Shape(ViewerLayoutMode mode,int count){
        if(!Enum.IsDefined(mode)||count is <0 or >12)throw new ArgumentOutOfRangeException(nameof(count));
        return mode switch{ViewerLayoutMode.Columns=>(1,2),ViewerLayoutMode.Rows=>(2,1),ViewerLayoutMode.Tile=>(2,2),_=>(1,1)};
    }
}
