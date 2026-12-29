using System.IO;
using System.Text.Json;
namespace ThreeTView.Desktop.Services;

// UI preferences only. No session, identity, credentials or media state.
public sealed record DockPreferences {
    public double MonitorX {get;init;}
    public double MonitorY {get;init;}
    public double X {get;init;}=1;
    public double Y {get;init;}=1;
    public string Edge {get;init;}="right";
    public bool Pinned {get;init;}=true;
    public bool Topmost {get;init;}=true;
    public bool AutoCollapse {get;init;}=true;
    public bool Expanded {get;init;}
    public double Height {get;init;}=380;
    public bool ShouldCollapse(TimeSpan idle,bool expanded,bool interacting,bool hasDraft)=>!Pinned&&AutoCollapse&&expanded&&!interacting&&!hasDraft&&idle>=TimeSpan.FromSeconds(20);
    public DockPreferences Normalize()=>this with {
        MonitorX=double.IsFinite(MonitorX)?Math.Clamp(MonitorX,-100000,100000):0,
        MonitorY=double.IsFinite(MonitorY)?Math.Clamp(MonitorY,-100000,100000):0,
        X=double.IsFinite(X)?Math.Clamp(X,0,1):1,Y=double.IsFinite(Y)?Math.Clamp(Y,0,1):1,
        Edge=Edge is "left" or "right"?Edge:"free",Height=double.IsFinite(Height)?Math.Clamp(Height,335,600):380
    };
    public static DockPreferences Load(string? root){
        if(root is null)return new();
        try{var file=new FileInfo(Path.Combine(root,"dock-ui.json"));return file.Exists&&file.Length<=4096?(JsonSerializer.Deserialize<DockPreferences>(File.ReadAllText(file.FullName))??new()).Normalize():new();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return new();}
    }
    public void Save(string? root)=>TrySave(root);
    internal bool TrySave(string? root){
        if(root is null)return true;
        try{
            new LocalStore(root).Write("dock-ui.json",JsonSerializer.SerializeToUtf8Bytes(Normalize()));
            return true;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
    }
}
