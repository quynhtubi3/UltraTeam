using System.IO;
using System.Text.Json.Nodes;
namespace ThreeTView.Desktop.Services;
// One acknowledged owner/native focus transition at a time; no unbounded queue.
// This confirms local input gating, not delivery of key-up to a remote OS.
public sealed class NativeFocusHandshake {
    private readonly object gate=new();private long sequence,epoch,pendingId;private bool requested;
    private TaskCompletionSource? pending;
    public long Epoch {get{lock(gate)return epoch;}}
    public void Complete(long id,bool focused){lock(gate){if(pending is null || pending.Task.IsCompleted || id!=pendingId || focused!=requested)return;epoch=focused?id:0;pending.TrySetResult();}}
    public void Reset(){lock(gate){epoch=0;pending?.TrySetCanceled();}}
    public async Task RequestAsync(bool focused,Func<JsonObject,Task> send,TimeSpan? timeout=null){
        TaskCompletionSource completion;long id;
        lock(gate){if(pending is not null)throw new IOException("Concurrent native focus request rejected");epoch=0;pendingId=id=++sequence;requested=focused;pending=completion=new(TaskCreationOptions.RunContinuationsAsynchronously);}
        try{await send(new JsonObject{["type"]="focus",["focused"]=focused,["focusEpoch"]=id});await completion.Task.WaitAsync(timeout??TimeSpan.FromSeconds(4));}
        catch{lock(gate){epoch=0;if(ReferenceEquals(pending,completion))pending=null;}throw;}
        finally{lock(gate){if(ReferenceEquals(pending,completion))pending=null;}}
    }
}
