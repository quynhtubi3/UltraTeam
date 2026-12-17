namespace ThreeTView.Desktop.Services;
public enum RemoteTextDecisionType { None, RawKeyDown, UnicodeText }
public readonly record struct RemoteTextDecision(RemoteTextDecisionType Type,int Vk);
// Withholds text-producing keys until the matching TextInput arrives. A plain
// character forwards the raw key (games/layouts keep working); IME/Unikey
// output sends authenticated unicode text instead, so Vietnamese needs no
// composer. Keys outside IsTextCandidate are untouched by this tracker.
public sealed class RemoteTextTracker {
    private enum Phase { WithheldDown, RawDownSent }
    private sealed class Entry { public Phase Phase; public bool ModifierHeld; }
    private readonly Dictionary<int,Entry> entries=new();
    private int lastWithheldVk;
    private readonly HashSet<int> shortcutKeys=new();
    public bool RouteShortcut(int vk,bool down,bool shortcutModifier){
        if(!down)return shortcutKeys.Remove(vk);
        if(shortcutKeys.Contains(vk))return true;
        if(!shortcutModifier || !IsTextCandidate(vk) || entries.ContainsKey(vk))return false;
        shortcutKeys.Add(vk);
        return true;
    }
    public static bool IsTextCandidate(int vk)=>vk is >=0x30 and <=0x39 or >=0x41 and <=0x5A or >=0x60 and <=0x69 or >=0xBA and <=0xC0 or >=0xDB and <=0xDF or 0x20 or 0x6E or 0xE2;
    public void Withhold(int vk,bool modifierHeld){
        if(!IsTextCandidate(vk))return;
        lastWithheldVk=vk;
        if(entries.TryGetValue(vk,out var entry))entry.ModifierHeld|=modifierHeld;
        else entries[vk]=new Entry{Phase=Phase.WithheldDown,ModifierHeld=modifierHeld};
    }
    // True when the caller must swallow the key event. sendTap asks for a
    // down+up pair so Ctrl+C style shortcuts still reach the host even though
    // they produce no text. sendUp releases a key-down that was already
    // forwarded as RawKeyDown; without it the host keeps the key held.
    public bool TryResolveKeyUp(int vk,bool modifierHeld,out bool sendTap,out bool sendUp){
        sendTap=false;sendUp=false;
        if(!entries.Remove(vk,out var entry))return false;
        if(entry.Phase==Phase.RawDownSent)sendUp=true;
        else if(entry.ModifierHeld||modifierHeld)sendTap=true;
        return true;
    }
    public void Clear(){entries.Clear();shortcutKeys.Clear();lastWithheldVk=0;}
    // mapVirtualKeyToChar returns the unshifted character for a vk, 0 or
    // negative when the key has no direct translation (dead keys, modifiers).
    public RemoteTextDecision TextCommitted(string text,Func<int,int> mapVirtualKeyToChar){
        if(shortcutKeys.Count>0 && entries.Count==0)return new(RemoteTextDecisionType.None,0);
        if(entries.Count==0)return new(RemoteTextDecisionType.UnicodeText,0);
        int lastVk=lastWithheldVk;
        if(entries.TryGetValue(lastVk,out var entry)&&text.Length==1){
            int mapped=mapVirtualKeyToChar(lastVk);
            if(mapped>0&&mapped<=0xFFFF&&char.ToLowerInvariant((char)mapped)==char.ToLowerInvariant(text[0])){
                if(entry.Phase==Phase.WithheldDown){entry.Phase=Phase.RawDownSent;return new(RemoteTextDecisionType.RawKeyDown,lastVk);}
                return new(RemoteTextDecisionType.None,0); // OS key-repeat of an already forwarded key.
            }
        }
        entries.Clear();
        return new(RemoteTextDecisionType.UnicodeText,0);
    }
}
