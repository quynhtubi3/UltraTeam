using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;

namespace ThreeTView.Desktop.Tests;

public sealed class InputFailureTests {
    [Fact] public async Task QueuedInputDeadlineIsDistinctFromPeerLossAndPipeWrite(){
        await using var engine=new NativeEngine();
        var writer=(SemaphoreSlim)typeof(NativeEngine).GetField("writer",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(engine)!;
        await writer.WaitAsync();
        try{
            var ex=await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>engine.SendAsync(new JsonObject{["type"]="input"},TimeSpan.FromMilliseconds(25)));
            Assert.Equal("queue-timeout",NativeEngine.InputFailureCause(ex));
            Assert.Equal(0,writer.CurrentCount);
        }finally{writer.Release();}
        foreach(var cause in new[]{"queue-timeout","write-timeout"}){
            var row=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="input-failure-detected",stage="owner-input",cause}));
            Assert.Contains(cause,row!);
        }
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PipeClosureDuringFocusPreservesTheFirstEngineFailure(bool terminalQueued){
        var name="ThreeTView-reader-end-"+Guid.NewGuid().ToString("N");
        await using var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
        await using var peer=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        var connected=pipe.WaitForConnectionAsync();await peer.ConnectAsync();await connected;
        await using var engine=new NativeEngine();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        typeof(NativeEngine).GetField("pipe",flags)!.SetValue(engine,pipe);
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events=new ConcurrentQueue<JsonElement>();
        engine.Observe=async value=>{await gate.Task;events.Enqueue(value);};
        var reader=(Task)typeof(NativeEngine).GetMethod("ReadEventsAsync",flags)!.Invoke(engine,null)!;
        var focus=engine.SetInputFocusAsync(true);
        try{
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await PipeProtocol.ReadAsync(peer,deadline.Token);
            if(terminalQueued)await PipeProtocol.WriteAsync(peer,new JsonObject{["type"]="failure",["code"]="video-startup-timeout"},deadline.Token);
            peer.Close();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>focus);
            await engine.AbortInputAsync("owner-focus","cancelled").WaitAsync(deadline.Token);
        }finally{gate.TrySetResult();}
        await reader.WaitAsync(TimeSpan.FromSeconds(5));
        var failure=Assert.Single(events,e=>e.GetProperty("type").GetString()=="failure");
        Assert.Equal(terminalQueued?"video-startup-timeout":"engine-unexpected-exit",failure.GetProperty("code").GetString());
        Assert.Equal("exited",events.Last().GetProperty("type").GetString());
    }
    [Fact] public async Task DisconnectedWriterLeavesExitReportingToActiveReader(){
        await using var pipe=new NamedPipeServerStream("3tview-read-drain-"+Guid.NewGuid().ToString("N"),PipeDirection.InOut);
        await using var engine=new NativeEngine();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        typeof(NativeEngine).GetField("pipe",flags)!.SetValue(engine,pipe);
        var draining=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        typeof(NativeEngine).GetField("reading",flags)!.SetValue(engine,draining.Task);
        var events=new ConcurrentQueue<JsonElement>();
        engine.Observe=value=>{events.Enqueue(value);return Task.CompletedTask;};
        try{
            await engine.AbortInputAsync(cause:"pipe-io").WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Empty(events);
        }finally{draining.TrySetResult();}
    }
    [Fact] public async Task ObserverFailureRetainsSafeCauseWhenFocusCancellationFollows(){
        await using var engine=new NativeEngine();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        engine.Observe=_=>throw new InvalidOperationException("PRIVATE-CALLBACK-TEXT");
        typeof(NativeEngine).GetMethod("QueueObservation",flags)!.Invoke(engine,[JsonSerializer.SerializeToElement(new{type="metrics"})]);
        await ((Task)typeof(NativeEngine).GetField("observations",flags)!.GetValue(engine)!).WaitAsync(TimeSpan.FromSeconds(5));
        var observed=typeof(NativeEngine).GetField("callbackFault",flags)!.GetValue(engine);Assert.NotNull(observed);
        Assert.Equal("invalid-operation",observed.GetType().GetProperty("Kind")!.GetValue(observed));Assert.Equal("metrics",observed.GetType().GetProperty("Event")!.GetValue(observed));
        var events=new ConcurrentQueue<JsonElement>();engine.Observe=value=>{events.Enqueue(value);return Task.CompletedTask;};
        await engine.AbortInputAsync("owner-focus","cancelled");
        var failure=events.Single(e=>e.GetProperty("type").GetString()=="failure");
        var safe=SessionDiagnostics.Filter(failure)!;
        Assert.Contains("invalid-operation",safe);Assert.Contains("metrics",safe);Assert.DoesNotContain("PRIVATE-CALLBACK-TEXT",safe);
        var hostile=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="failure",code="engine-unexpected-exit",observerKind="SECRET",observerTarget="SECRET",observerEvent="SECRET",observerLine=-1}));
        Assert.DoesNotContain("SECRET",hostile!);Assert.DoesNotContain("observerLine",hostile!);
    }
    [Fact] public void FailureEvidenceIsAllowlistedAndStripsExceptionText(){
        Assert.Equal("ack-timeout",NativeEngine.InputFailureCause(new TimeoutException("SECRET")));
        Assert.Equal("pipe-io",NativeEngine.InputFailureCause(new System.IO.IOException("SECRET")));
        var record=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="input-failure-detected",stage="owner-focus",cause="ack-timeout",readerCause="observation-backlog",password="SECRET"}));
        Assert.Contains("ack-timeout",record!);Assert.DoesNotContain("SECRET",record!);
        Assert.Contains("observation-backlog",record!);
        var unknown=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="input-failure-detected",stage="owner-input",cause="SECRET"}));
        Assert.Contains("unknown",unknown!);Assert.DoesNotContain("SECRET",unknown!);
        Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="host-capacity",capacity="SECRET"})));
        var malformed=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="input-failure-detected",stage="owner-focus",readStage="SECRET",readLength=-1}));
        Assert.DoesNotContain("SECRET",malformed!);Assert.DoesNotContain("readLength",malformed!);
        var fenced=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="input-fenced",stage="owner-input",cause="ack-timeout",released=true,epochPresent=true,focusPresent=true,password="SECRET"}));
        Assert.Contains("input-fenced",fenced!);Assert.Contains("released",fenced!);Assert.DoesNotContain("SECRET",fenced!);
        Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="input-fenced",stage="SECRET",cause="ack-timeout",released=true})));
        Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="input-fenced",stage="owner-input",cause="ack-timeout",released="SECRET"})));
    }
    [Fact] public async Task LivePipeFencesInputWithReleaseAndKeepsEngineRunning(){
        var name="ThreeTView-input-fence-"+Guid.NewGuid().ToString("N");
        await using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
        await using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        var connect=server.WaitForConnectionAsync();await client.ConnectAsync();await connect;
        await using var engine=new NativeEngine();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        typeof(NativeEngine).GetField("pipe",flags)!.SetValue(engine,server);
        typeof(NativeEngine).GetField("inputEpoch",flags)!.SetValue(engine,7L);
        var focus=(NativeFocusHandshake)typeof(NativeEngine).GetField("inputFocus",flags)!.GetValue(engine)!;
        var request=focus.RequestAsync(true,_=>Task.CompletedTask);focus.Complete(1,true);await request;
        var events=new ConcurrentQueue<JsonElement>();
        engine.Observe=value=>{events.Enqueue(value);return Task.CompletedTask;};
        var read=PipeProtocol.ReadAsync(client,CancellationToken.None);
        var abort=engine.AbortInputAsync("owner-focus","cancelled");
        var frame=await read.WaitAsync(TimeSpan.FromSeconds(5));await abort.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("input",frame.GetProperty("type").GetString());
        Assert.Equal(7,frame.GetProperty("inputEpoch").GetInt64());
        Assert.Equal(1,frame.GetProperty("focusEpoch").GetInt64());
        Assert.Equal("release",frame.GetProperty("input").GetProperty("t").GetString());
        var fenced=Assert.Single(events);
        Assert.Equal("input-fenced",fenced.GetProperty("type").GetString());
        Assert.True(fenced.GetProperty("released").GetBoolean());
        Assert.Equal("owner-focus",fenced.GetProperty("stage").GetString());
        Assert.False((bool)typeof(NativeEngine).GetField("stopping",flags)!.GetValue(engine)!);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>engine.SendInputAsync(new JsonObject{["t"]="release"}));
        await engine.AbortInputAsync();
        Assert.Single(events);
        Assert.False((bool)typeof(NativeEngine).GetField("stopping",flags)!.GetValue(engine)!);
    }
    [Fact] public async Task TimedOutFocusOffStillReleasesWithLastSentFocusGeneration(){
        var name="ThreeTView-input-focus-"+Guid.NewGuid().ToString("N");
        await using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
        await using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        var connect=server.WaitForConnectionAsync();await client.ConnectAsync();await connect;
        await using var engine=new NativeEngine();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        typeof(NativeEngine).GetField("pipe",flags)!.SetValue(engine,server);
        typeof(NativeEngine).GetField("inputEpoch",flags)!.SetValue(engine,9L);
        // The failed focus-off cleared the handshake epoch; the release must still
        // carry the last generation actually used by input.
        typeof(NativeEngine).GetField("lastFocusEpoch",flags)!.SetValue(engine,4L);
        var events=new ConcurrentQueue<JsonElement>();
        engine.Observe=value=>{events.Enqueue(value);return Task.CompletedTask;};
        var read=PipeProtocol.ReadAsync(client,CancellationToken.None);
        var abort=engine.AbortInputAsync("owner-focus","cancelled");
        var frame=await read.WaitAsync(TimeSpan.FromSeconds(5));await abort.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(9,frame.GetProperty("inputEpoch").GetInt64());
        Assert.Equal(4,frame.GetProperty("focusEpoch").GetInt64());
        Assert.True(Assert.Single(events).GetProperty("released").GetBoolean());
        Assert.False((bool)typeof(NativeEngine).GetField("stopping",flags)!.GetValue(engine)!);
    }
    [Fact] public void InputFenceDisablesControlForTheRestOfTheSession(){
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var session=new RemoteSession("12345678","fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var engine=new NativeEngine();typeof(RemoteSession).GetField("engine",flags)!.SetValue(session,engine);
        var handle=typeof(RemoteSession).GetMethod("OnEngineEvent",flags)!;
        handle.Invoke(session,[engine,JsonSerializer.SerializeToElement(new{type="permission",permission="view-control",inputEpoch=5})]);
        Assert.True(session.CanControl);
        handle.Invoke(session,[engine,JsonSerializer.SerializeToElement(new{type="input-fenced",stage="owner-input",cause="ack-timeout",released=true})]);
        Assert.False(session.CanControl);Assert.Contains("khóa",session.PermissionText);Assert.Contains("video vẫn tiếp tục",session.Status);Assert.False(session.SessionFailed);
        handle.Invoke(session,[engine,JsonSerializer.SerializeToElement(new{type="permission",permission="view-control",inputEpoch=6})]);
        Assert.False(session.CanControl);
        handle.Invoke(session,[engine,JsonSerializer.SerializeToElement(new{type="video-progress",presented=1})]);
        Assert.Contains("chỉ xem",session.Status);
    }
    [Fact] public async Task DetectionIsRecordedBeforeBlockedShutdownCompletes(){
        var root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"3TView-input-detection-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(root);
        await using var engine=new NativeEngine();var stopped=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        typeof(NativeEngine).GetField("reading",flags)!.SetValue(engine,stopped.Task);
        typeof(NativeEngine).GetField("diagnostics",flags)!.SetValue(engine,new SessionDiagnostics(root));
        var abort=engine.AbortInputAsync("owner-focus","ack-timeout");
        try{
            var path=System.IO.Path.Combine(root,"session-events.jsonl");var until=DateTime.UtcNow.AddSeconds(3);
            string text="";
            while(DateTime.UtcNow<until){
                try{using var file=new System.IO.FileStream(path,System.IO.FileMode.Open,System.IO.FileAccess.Read,System.IO.FileShare.ReadWrite);using var reader=new System.IO.StreamReader(file);text=await reader.ReadToEndAsync();}
                catch(System.IO.IOException){}
                if(text.Contains("input-failure-detected"))break;await Task.Delay(10);
            }
            Assert.Contains("input-failure-detected",text);Assert.False(abort.IsCompleted);
        } finally {stopped.TrySetResult();await abort.WaitAsync(TimeSpan.FromSeconds(5));}
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task ConcurrentAbortWaitsForInFlightShutdown(bool inputFailure) {
        await using var engine=new NativeEngine();
        var readerStopped=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        typeof(NativeEngine).GetField("reading",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.SetValue(engine,readerStopped.Task);
        var events=new ConcurrentQueue<JsonElement>();
        engine.Observe=value=>{events.Enqueue(value);return Task.CompletedTask;};
        var first=inputFailure?engine.AbortInputAsync():engine.StopAsync();
        var second=engine.AbortInputAsync();
        var third=engine.AbortInputAsync();
        try{
            Assert.False(first.IsCompleted);
            // A duplicate input failure never escalates or re-enters shutdown.
            Assert.True(second.IsCompleted);Assert.True(third.IsCompleted);Assert.Empty(events);
        }
        finally{readerStopped.SetResult();await Task.WhenAll(first,second,third).WaitAsync(TimeSpan.FromSeconds(5));}
        Assert.Equal(inputFailure?2:0,events.Count);
    }
    [Fact] public async Task OrdinaryShutdownDoesNotReportInputFailure() {
        await using var engine=new NativeEngine();
        var events=new ConcurrentQueue<JsonElement>();
        engine.Observe=value=>{events.Enqueue(value);return Task.CompletedTask;};
        await engine.StopAsync();await engine.AbortInputAsync();
        Assert.Empty(events);
    }
    [Fact] public async Task FailedInputCancelsOwnerAndNotifiesUiOnceUnderConcurrentFailures() {
        await using var engine=new NativeEngine();
        var events=new ConcurrentQueue<JsonElement>();
        engine.Observe=async value=>{await Task.Yield();events.Enqueue(value);};
        await Task.WhenAll(Enumerable.Range(0,20).Select(_=>engine.AbortInputAsync()));
        var received=events.ToArray();
        Assert.Equal(2,received.Length);
        Assert.Equal("failure",received[0].GetProperty("type").GetString());
        Assert.Equal("input-delivery-failed",received[0].GetProperty("code").GetString());
        Assert.Equal("exited",received[1].GetProperty("type").GetString());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>engine.SendInputAsync(new JsonObject{["t"]="release"}));
        await engine.AbortInputAsync();
        Assert.Equal(2,events.Count);
    }
}
