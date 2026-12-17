using System.Text.Json;

namespace ThreeTView.Desktop.ViewModels;

internal sealed record RemoteDisplays(int Count,int Current,long Epoch){
    public bool Allows(int index)=>index>=0 && index<Count && index!=Current;
    public static RemoteDisplays? Parse(JsonElement value){
        if(value.ValueKind!=JsonValueKind.Object ||
           !value.TryGetProperty("count",out var count) || count.ValueKind!=JsonValueKind.Number ||
           !count.TryGetInt32(out var size) || size is <2 or >32 ||
           !value.TryGetProperty("index",out var current) || current.ValueKind!=JsonValueKind.Number ||
           !current.TryGetInt32(out var index) || index<0 || index>=size ||
           !value.TryGetProperty("displayEpoch",out var epoch) || epoch.ValueKind!=JsonValueKind.Number ||
           !epoch.TryGetInt64(out var stamp) || stamp<=0)return null;
        return new(size,index,stamp);
    }
}
