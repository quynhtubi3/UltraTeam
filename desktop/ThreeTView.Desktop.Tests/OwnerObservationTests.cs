using System.Collections.Concurrent;
using System.IO.Pipes;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class OwnerObservationTests {
    [Fact] public async Task QueuedApprovalCannotWriteAfterOwnerStopBegins(){
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));var name="3tview-stop-approve-"+Guid.NewGuid().ToString("N");
        await using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);await using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        var connect=client.ConnectAsync(deadline.Token);await server.WaitForConnectionAsync(deadline.Token);await connect;
        await using var engine=new NativeEngine();const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;typeof(NativeEngine).GetField("pipe",flags)!.SetValue(engine,server);
        var writer=(SemaphoreSlim)typeof(NativeEngine).GetField("writer",flags)!.GetValue(engine)!;await writer.WaitAsync(deadline.Token);
        var queued=engine.DecideAsync(new string('A',32),true,"view-control");var stopping=engine.StopAsync();writer.Release();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>queued);
        var only=await PipeProtocol.ReadAsync(client,deadline.Token);Assert.Equal("disconnect",only.GetProperty("type").GetString());await stopping.WaitAsync(deadline.Token);
    }
    [Fact] public async Task ChatAcknowledgementFromPreviousEpochCannotConfirmNewSession(){
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));var name="3tview-chat-epoch-"+Guid.NewGuid().ToString("N");
        await using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        var connect=client.ConnectAsync(deadline.Token);await server.WaitForConnectionAsync(deadline.Token);await connect;
        await using var engine=new NativeEngine();var seen=new ConcurrentQueue<long>();engine.Observe=value=>{if(value.GetProperty("type").GetString()=="chat-delivered")seen.Enqueue(value.GetProperty("chatEpoch").GetInt64());return Task.CompletedTask;};
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;typeof(NativeEngine).GetField("pipe",flags)!.SetValue(engine,server);
        var method=typeof(NativeEngine).GetMethod("ReadEventsAsync",flags)!;var reading=Task.Run(async()=>await (Task)method.Invoke(engine,null)!);typeof(NativeEngine).GetField("reading",flags)!.SetValue(engine,reading);
        try{
            foreach(var epoch in new[]{1,2})await PipeProtocol.WriteAsync(client,new JsonObject{["type"]="chat-state",["ready"]=true,["chatEpoch"]=epoch},deadline.Token);
            foreach(var epoch in new[]{0,1,2})await PipeProtocol.WriteAsync(client,new JsonObject{["type"]="chat-delivered",["sequence"]=1,["chatEpoch"]=epoch},deadline.Token);
            await PipeProtocol.WriteAsync(client,new JsonObject{["type"]="session-ended",["reason"]="peer-disconnected"},deadline.Token);client.Dispose();await reading.WaitAsync(deadline.Token);
            Assert.Equal(new long[]{2},seen.ToArray());
        }finally{client.Dispose();await reading.WaitAsync(deadline.Token);}
    }
    [Theory][InlineData(false,false)][InlineData(true,false)][InlineData(false,true)] public async Task BlockedUiCannotBlockFocusAcknowledgementOrAuthorizationFencing(bool synchronous,bool blockedDiagnostics){
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var name="ThreeTView-owner-observe-"+Guid.NewGuid().ToString("N");
        await using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        var connect=client.ConnectAsync(deadline.Token);await server.WaitForConnectionAsync(deadline.Token);await connect;
        await using var engine=new NativeEngine();
        string? journalRoot=null;SemaphoreSlim? journalGate=null;bool journalHeld=false;
        if(blockedDiagnostics){
            journalRoot=Path.Combine(Path.GetTempPath(),"3TView-observer-journal-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(journalRoot);
            var journal=new SessionDiagnostics(journalRoot);
            journalGate=(SemaphoreSlim)typeof(SessionDiagnostics).GetField("recordGate",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(journal)!;
            await journalGate.WaitAsync(deadline.Token);journalHeld=true;
            typeof(NativeEngine).GetField("diagnostics",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(engine,journal);
        }
        var first=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unblock=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen=new ConcurrentQueue<string>();
        engine.Observe=async value=>{var type=value.GetProperty("type").GetString()!;if(type=="state"&&seen.IsEmpty){first.TrySetResult();if(synchronous)unblock.Task.GetAwaiter().GetResult();else await unblock.Task;}seen.Enqueue(type);};
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        typeof(NativeEngine).GetField("pipe",flags)!.SetValue(engine,server);
        var method=typeof(NativeEngine).GetMethod("ReadEventsAsync",flags)!;
        var reading=Task.Run(async()=>await (Task)method.Invoke(engine,null)!);
        typeof(NativeEngine).GetField("reading",flags)!.SetValue(engine,reading);
        Task Send(JsonObject value)=>PipeProtocol.WriteAsync(client,value,deadline.Token);
        try{
            await Send(new(){["type"]="state",["state"]="AwaitingApproval"});if(!blockedDiagnostics)await first.Task.WaitAsync(deadline.Token);
            await Send(new(){["type"]="permission",["permission"]="view-control",["inputEpoch"]=7,["chatAllowed"]=false});
            var focus=engine.SetInputFocusAsync(true);var command=await PipeProtocol.ReadAsync(client,deadline.Token);
            Assert.Equal("focus",command.GetProperty("type").GetString());
            await Send(new(){["type"]="focus-result",["focusEpoch"]=command.GetProperty("focusEpoch").GetInt64(),["focused"]=true});
            await focus.WaitAsync(deadline.Token);Assert.False(unblock.Task.IsCompleted);
            Assert.Equal(7L,(long)typeof(NativeEngine).GetField("inputEpoch",flags)!.GetValue(engine)!);
            if(journalHeld){journalGate!.Release();journalHeld=false;}
            unblock.SetResult();
            await Send(new(){["type"]="session-ended",["reason"]="peer-disconnected"});
            await Send(new(){["type"]="state",["state"]="Terminated"});client.Dispose();
            await reading.WaitAsync(deadline.Token);
            Assert.Equal(new[]{"state","permission","session-ended","state","exited"},seen.ToArray());
        }finally{if(journalHeld)journalGate!.Release();unblock.TrySetResult();client.Dispose();try{await reading.WaitAsync(TimeSpan.FromSeconds(5));}catch{}if(journalRoot is not null)Directory.Delete(journalRoot,true); }
        // Only synthetic IPC notifications: no native process, approval or SendInput.
    }
}
