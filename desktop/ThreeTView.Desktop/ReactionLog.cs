#if SUPPORT_SDK
using Message=ThreeTView.Desktop.ViewModels.ChatLine;
namespace ThreeTView.Desktop;

// The live stream and SQL transcript use the same one-based sequence, including the request at 1.
internal static class ReactionLog
{
    const string Prefix="⟦3TVR1:";
    internal static string Encode(long sequence,int index)=>$"{Prefix}{sequence}:{index}⟧";
    internal static bool Apply(ThreeTView.Support.ChatLine entry,Dictionary<long,Message> lines,bool staff,int self){
        string raw=entry.Text;
        if(!raw.StartsWith(Prefix,StringComparison.Ordinal)||!raw.EndsWith('⟧'))return false;
        var parts=raw[Prefix.Length..^1].Split(':');
        if(parts.Length!=2||!long.TryParse(parts[0],out long target)||target<1||
            !int.TryParse(parts[1],out int choice)||choice<0||choice>Message.Emojis.Length)return false;
        if(lines.TryGetValue(target,out var line)){
            bool mine=staff?entry.Staff&&entry.SenderId==self:!entry.Staff;
            line.React(entry.Staff?entry.SenderId:-1,entry.Sender,choice,mine);
        }
        return true;
    }
}
#endif
