using System.Text;
using System.Windows.Input;

namespace ThreeTView.Desktop.Services;

internal static class LocalTextPaste {
    public static bool IsShortcut(Key key,ModifierKeys modifiers) =>
        key==Key.V && modifiers==(ModifierKeys.Control|ModifierKeys.Shift);

    // A remote Ctrl+C/X owns Ctrl+V until the local clipboard changes again.
    internal static bool UseLocal(uint? remoteCopy,uint current,bool localGesture)=>
        localGesture && current!=0 && remoteCopy!=current;

    // Validate the entire selection before sending any part. No Enter, Tab or raw control keys.
    public static string[]? Split(string value) {
        if(value.Length is 0 or >2048)return null;
        List<string> parts=[];
        int start=0,bytes=0,offset=0;
        foreach(var rune in value.EnumerateRunes()){
            if(offset-start+rune.Utf16SequenceLength>128 || bytes+rune.Utf8SequenceLength>256){
                parts.Add(value[start..offset]);
                start=offset;bytes=0;
            }
            offset+=rune.Utf16SequenceLength;
            bytes+=rune.Utf8SequenceLength;
        }
        parts.Add(value[start..]);
        return parts.All(TextInputDelivery.IsValid)?parts.ToArray():null;
    }
}
