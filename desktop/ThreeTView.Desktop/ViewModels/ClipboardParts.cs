using System.Text;
namespace ThreeTView.Desktop.ViewModels;

internal sealed class ClipboardParts
{
    private string? transfer;
    private int next;
    private long deadline;
    private StringBuilder? buffer;
    private static readonly UTF8Encoding Utf8=new(false,true);

    // Split at character boundaries so a UTF-16 surrogate pair stays intact.
    internal static IEnumerable<(string Data,bool Last)> Split(string text){
        for(int start=0;start<text.Length;){
            int end=Math.Min(text.Length-start,1950)+start;
            if(end<text.Length && char.IsHighSurrogate(text[end-1]))end--;
            if(end==start)yield break;
            yield return (Convert.ToBase64String(Encoding.UTF8.GetBytes(text[start..end])),end==text.Length);
            start=end;
        }
    }

    internal void Clear(){buffer=null;transfer=null;next=0;}
    private async Task Expire(string id){
        while(transfer==id){
            long left=deadline-Environment.TickCount64;
            if(left<=0){Clear();return;}
            await Task.Delay((int)Math.Min(left,10000));
        }
    }
    internal bool Add(string frame,out string receipt,out string? complete){
        receipt="";complete=null;
        var fields=frame.Split(':');
        if(fields.Length!=6||fields[0]!="clip"||fields[1]!="b"||
           !Guid.TryParseExact(fields[2],"N",out _)||!int.TryParse(fields[3],out int index)||
           fields[4] is not ("0" or "1")||fields[5].Length is 0 or >7800)return false;
        string part;
        try{part=Utf8.GetString(Convert.FromBase64String(fields[5]));}
        catch(Exception ex) when(ex is FormatException or DecoderFallbackException){return false;}
        if(part.Length is 0 or >1950 || part.Contains('\0'))return false;
        if(index==0 && transfer!=fields[2]){
            Clear();transfer=fields[2];buffer=new();deadline=Environment.TickCount64+10000;
            _=Expire(transfer);
        }
        if(transfer!=fields[2]||next!=index||buffer==null||Environment.TickCount64>deadline)return false;
#if WIN7
        if((long)buffer.Length+part.Length>8L*1024*1024){Clear();return false;}
#else
        if(((long)buffer.Length+part.Length)*8>GC.GetGCMemoryInfo().TotalAvailableMemoryBytes){Clear();return false;}
#endif
        buffer.Append(part);next++;deadline=Environment.TickCount64+10000;
        receipt=transfer+":"+index;
        if(fields[4]=="1"){complete=buffer.ToString();Clear();}
        return true;
    }
}
