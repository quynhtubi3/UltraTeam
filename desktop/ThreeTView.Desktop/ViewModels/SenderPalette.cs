namespace ThreeTView.Desktop.ViewModels;

// One shuffled bag per room. Keep assignments when old messages leave the rolling history.
internal sealed class SenderPalette {
    internal const int Count=7;
    readonly Dictionary<string,int> colors=new(StringComparer.Ordinal);
    readonly int[] order=Enumerable.Range(0,Count).ToArray();
    internal int For(string key){
        if(colors.TryGetValue(key,out var color))return color;
        int slot=colors.Count%Count;
        if(slot==0)Random.Shared.Shuffle(order);
        return colors[key]=order[slot];
    }
    internal int ForSupport(bool staff,int id,string name)=>For(!staff?"customer":id>0?$"staff:{id}":"legacy:"+name);
    internal void Clear()=>colors.Clear();
}
