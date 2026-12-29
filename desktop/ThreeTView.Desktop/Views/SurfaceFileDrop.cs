using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace ThreeTView.Desktop.Views;

// Register on the viewer-owned HWND immediately above the video worker.
// OLE walks from the child under the pointer to the nearest drop target.
[ComVisible(true),Guid("00000122-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ISurfaceDropTarget {
    [PreserveSig] int DragEnter([MarshalAs(UnmanagedType.Interface)] IDataObject data,uint keys,long point,ref uint effect);
    [PreserveSig] int DragOver(uint keys,long point,ref uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop([MarshalAs(UnmanagedType.Interface)] IDataObject data,uint keys,long point,ref uint effect);
}

[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class SurfaceFileDrop:ISurfaceDropTarget {
    private readonly Action<string[]> submit;
    internal SurfaceFileDrop(Action<string[]> submit)=>this.submit=submit;
    [DllImport("ole32.dll")] internal static extern int RegisterDragDrop(nint hwnd,ISurfaceDropTarget target);
    [DllImport("ole32.dll")] internal static extern int RevokeDragDrop(nint hwnd);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    private static FORMATETC Format()=>new(){cfFormat=15,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL};
    private bool accepts;
    public int DragEnter(IDataObject data,uint keys,long point,ref uint effect){
        accepts=false;
        var format=Format();
        try{accepts=data!=null && data.QueryGetData(ref format)==0;}
        catch(ExternalException){}
        return DragOver(keys,point,ref effect);
    }
    public int DragOver(uint keys,long point,ref uint effect){
        effect=accepts ? effect & 1u : 0; // Never request a move from Explorer.
        return 0;
    }
    public int DragLeave(){accepts=false;return 0;}
    public int Drop(IDataObject data,uint keys,long point,ref uint effect){
        bool allowed=accepts && (effect&1)!=0;
        effect=0;accepts=false;
        if(!allowed || data==null)return 0;
        try{
            var format=Format();
            data.GetData(ref format,out var medium);
            string[]? paths;
            try{
                if(medium.tymed!=TYMED.TYMED_HGLOBAL || medium.unionmember==IntPtr.Zero)return 0;
                paths=NativeSurface.ReadShellDrop(medium.unionmember);
            }finally{ReleaseStgMedium(ref medium);}
            submit(paths??[]);
            if(paths!=null)effect=1;
        }catch(Exception ex) when(ex is ExternalException or InvalidOperationException or ArgumentException or NotSupportedException){}
        return 0;
    }
}
