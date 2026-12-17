using System.Text;
using System.Text.Json.Nodes;
namespace ThreeTView.Desktop.Services;
// Bounded in-flight commits. Natural typing commits several syllables per
// second; a single-slot lock would drop characters. A timeout is an unknown
// result, NEVER an automatic retry.
public sealed class TextInputDelivery {
    public const int MaxInFlight=4;
    private readonly object gate=new();private long sequence,epoch;private bool supported;
    private readonly Dictionary<long,TaskCompletionSource<bool>> inFlight=new();
    public static bool IsValid(string text){
        if(text.Length is <1 or >128 || text.Any(c=>c<32 || c is >=(char)127 and <=(char)159))return false;
        try{return new UTF8Encoding(false,true).GetByteCount(text)<=256;}catch(EncoderFallbackException){return false;}
    }
    public void Reset(long generation=0){lock(gate){epoch=generation;supported=false;foreach(var pending in inFlight.Values)pending.TrySetCanceled();inFlight.Clear();}}
    public void Capability(long generation,bool value){lock(gate){if(epoch>0 && generation==epoch)supported=value;}}
    public void Complete(long generation,long request,bool applied){lock(gate){if(epoch>0 && generation==epoch && inFlight.Remove(request,out var pending))pending.TrySetResult(applied);}}
    public async Task<bool> SendAsync(string text,Func<JsonObject,Task> send,TimeSpan? deadline=null){
        if(!IsValid(text))throw new ArgumentException("Tối đa 128 ký tự / 256 byte, không kèm xuống dòng hoặc phím điều khiển.");
        TaskCompletionSource<bool> completion;long generation,id;
        lock(gate){
            if(!supported || epoch<=0)throw new InvalidOperationException("Kênh gõ chữ chưa sẵn sàng.");
            if(inFlight.Count>=MaxInFlight)throw new InvalidOperationException("Kênh gõ chữ đang bận.");
            generation=epoch;id=++sequence;inFlight[id]=completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        try{
            await send(new JsonObject{["type"]="input",["inputEpoch"]=generation,["input"]=new JsonObject{["t"]="text",["text"]=text,["request"]=id,["epoch"]=generation}});
            return await completion.Task.WaitAsync(deadline??TimeSpan.FromSeconds(3));
        }finally{lock(gate)inFlight.Remove(id);}}
}
