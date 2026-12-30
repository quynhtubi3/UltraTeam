using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace ThreeTView.Desktop.Services;
public static class PipeProtocol {
    public const int Version=3,MaximumMessageBytes=16384;
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint pid);
    public static void VerifyClient(NamedPipeServerStream pipe,int expectedPid){if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out var pid) || pid!=(uint)expectedPid)throw new UnauthorizedAccessException("Native pipe client rejected");}
    public static async Task WriteAsync(Stream stream,JsonObject value,CancellationToken cancellation){value["v"]=Version;var payload=JsonSerializer.SerializeToUtf8Bytes(value);try{if(payload.Length>MaximumMessageBytes)throw new InvalidDataException("IPC size rejected");// Submit one frame: cancellation between separate header and body writes
        // would let the next command be interpreted as the unfinished body.
        var frame=new byte[4+payload.Length];
        try{
            BinaryPrimitives.WriteInt32LittleEndian(frame,payload.Length);
            payload.CopyTo(frame,4);
            await stream.WriteAsync(frame,cancellation).ConfigureAwait(false);
            await stream.FlushAsync(cancellation).ConfigureAwait(false);
        }finally{System.Security.Cryptography.CryptographicOperations.ZeroMemory(frame);}}finally{System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload);}}
    public static async Task<JsonElement> ReadAsync(Stream stream,CancellationToken cancellation,Action<int,int>? progress=null){progress?.Invoke(1,0);var header=new byte[4];await stream.ReadExactlyAsync(header,cancellation).ConfigureAwait(false);int count=BinaryPrimitives.ReadInt32LittleEndian(header);if(count<1 || count>MaximumMessageBytes)throw new InvalidDataException("IPC size rejected");progress?.Invoke(2,count);var payload=new byte[count];try{await stream.ReadExactlyAsync(payload,cancellation).ConfigureAwait(false);progress?.Invoke(3,count);using var json=JsonDocument.Parse(payload,new JsonDocumentOptions{MaxDepth=16});if(json.RootElement.ValueKind!=JsonValueKind.Object || !json.RootElement.TryGetProperty("v",out var version) || version.ValueKind!=JsonValueKind.Number || !version.TryGetInt32(out int v) || v!=Version || !json.RootElement.TryGetProperty("type",out var type) || type.ValueKind!=JsonValueKind.String || type.GetString() is not {Length:>0 and <=32})throw new InvalidDataException("IPC version/schema rejected");return json.RootElement.Clone();}catch(JsonException){throw new InvalidDataException("IPC JSON rejected (content omitted)");}finally{System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload);}}
}
public sealed class NativeEngine: IAsyncDisposable {
    private NamedPipeServerStream? pipe;private Process? process;
#if WIN7
    private Task? relay;
#endif
    private readonly CancellationTokenSource lifetime=new();private readonly SemaphoreSlim writer=new(1,1);
    private int ownerReadStage,ownerReadLength,ownerStartFailure;private Task? reading;private Task observations=Task.CompletedTask;private int observationCount,observationDropped;private Exception? observationFailure;private volatile bool stopping;private readonly object stopGate=new();private Task? stopTask;private int disposed,inputFailed;private long inputEpoch;private long chatEpoch;private long fileEpoch;private long lastFocusEpoch;
    private SessionDiagnostics? diagnostics;private string? diagnosticsRoot,mediaDirectory,journalDirectory;
    private volatile bool readerEnding;
    private string readerFailureCause="none";private OwnerCallbackFault? callbackFault;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> activeDiagnostics=new(StringComparer.OrdinalIgnoreCase);
    private static void TrimDiagnostics(string root)=>SessionDiagnostics.TrimSessions(root,activeDiagnostics.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));
    public Func<JsonElement,Task>? Observe {get;set;}
    private readonly TextInputDelivery textInput=new();
    private readonly NativeFocusHandshake inputFocus=new();
    private readonly NativeControlCommands controlCommands=new();
    public Task ControlAsync(string action,long ownerControlEpoch)=>SendAsync(controlCommands.Create(action,ownerControlEpoch));
    public Task SetInputFocusAsync(bool focused)=>inputFocus.RequestAsync(focused,command=>SendAsync(command));
    private Task SendFocusedAsync(JsonObject command){
        if(Volatile.Read(ref inputFailed)!=0)throw new OperationCanceledException("Owner input is fenced");
        var focus=inputFocus.Epoch;
        // A focus-off acknowledgement clears the live epoch. Reuse the last
        // generation actually delivered so an all-keys release stays valid
        // instead of being rejected as a zero generation.
        if(focus<=0)focus=Interlocked.Read(ref lastFocusEpoch);
        if(focus>0)Interlocked.Exchange(ref lastFocusEpoch,focus);
        command["focusEpoch"]=focus;return SendAsync(command);
    }
    public Task<bool> SendTextAsync(string text)=>textInput.SendAsync(text,SendFocusedAsync);
    public async Task StartAsync(JsonObject config,nint parentWindow,string diagnosticsDirectory,CancellationToken cancellation) {
        if(process is not null)throw new InvalidOperationException("Native engine already started");
        controlCommands.Configure(config["role"]?.GetValue<string>()=="host");
        var binary=Path.Combine(AppContext.BaseDirectory,"engine","3TViewer.Network.exe");
        if(!File.Exists(binary))throw new FileNotFoundException("Thiếu Video Engine trong gói ứng dụng.");
        Directory.CreateDirectory(diagnosticsDirectory);
        mediaDirectory=journalDirectory=Path.GetFullPath(diagnosticsDirectory);activeDiagnostics.TryAdd(mediaDirectory,0);
        diagnostics=new(diagnosticsDirectory);diagnosticsRoot=Path.GetDirectoryName(mediaDirectory);
        if(diagnosticsRoot is not null)TrimDiagnostics(diagnosticsRoot);
        var name="ThreeTView-"+Guid.NewGuid().ToString("N");
        // One maximum framed message per direction. Default zero-sized buffers
        // made native header/body writes depend on immediate reader scheduling
        // when several workers initialized together. Queues remain capped at 64.
#if WIN7
        pipe=Win7Platform.CreateLocalPipe(name,PipeProtocol.MaximumMessageBytes+4);
#else
        pipe=new(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,PipeProtocol.MaximumMessageBytes+4,PipeProtocol.MaximumMessageBytes+4);
#endif
        var start=new ProcessStartInfo(binary){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        var arguments=new List<string>{"--desktop-pipe",name,"--owner-pid",Environment.ProcessId.ToString(),"--parent-window",((ulong)parentWindow).ToString(),"--allow-software","--profile","balanced","--seconds","18000","--csv",Path.Combine(diagnosticsDirectory,"media.csv")};
        // Idle listening is separate from finite runs and authenticated renewable leases.
        if(config["stayOnline"] is JsonValue online && online.TryGetValue(out bool stayOnline) && stayOnline){arguments.Add("--listen-seconds");arguments.Add("604800");}
        foreach(var argument in arguments)start.ArgumentList.Add(argument);
        process=Process.Start(start)??throw new IOException("Không mở được Video Engine.");
        // Do not retain stdout/config/SDP in customer history. Structured pipe events
        // carry bounded scalar status, never uncompressed frames or credentials.
        process.OutputDataReceived+=(_,_)=>{};process.ErrorDataReceived+=(_,eventArgs)=>{
            // Classify only exact bootstrap failures; never retain stderr text.
            int code=eventArgs.Data switch{
                "NETWORK FAILED: Visible desktop owner required"=>1,
                "NETWORK FAILED: Cannot open desktop control pipe"=>2,
                "NETWORK FAILED: Desktop pipe owner mismatch"=>3,
                "NETWORK FAILED: Desktop initialization rejected"=>4,
                "NETWORK FAILED: Exclusive desktop owner configuration required"=>5,_=>0};
            if(code!=0)Interlocked.Exchange(ref ownerStartFailure,code);
        };process.BeginOutputReadLine();process.BeginErrorReadLine();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation,lifetime.Token);timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try {
            await pipe.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
            PipeProtocol.VerifyClient(pipe,process.Id);
#if WIN7
            // Keep WSS off the owner channel. A lease proof requires a second
            // authenticated socket while the primary connection is still open.
            relay=Win7Signaling.Start(name,process.Id,config,lifetime.Token);
#endif
            await writer.WaitAsync(timeout.Token).ConfigureAwait(false);
            try{await PipeProtocol.WriteAsync(pipe,new JsonObject{["type"]="initialize",["config"]=config},timeout.Token).ConfigureAwait(false);}
            finally{writer.Release();}
            reading=Task.Run(ReadEventsAsync);
        }catch(Exception error){
            if(!stopping && !cancellation.IsCancellationRequested && diagnostics is not null){
                int? exit=null;try{if(process.HasExited)exit=process.ExitCode;}catch(InvalidOperationException){}
                await diagnostics.RecordAsync(JsonSerializer.SerializeToElement(new{type="failure",code="engine-unexpected-exit",stage="owner-initialize",ownerFailureKind=error.GetType().Name,nativeExitCode=exit,ownerStartFailure=Volatile.Read(ref ownerStartFailure)})).ConfigureAwait(false);
            }
            await StopAsync();throw;
        }
    }
    private void QueueObservation(JsonElement value){
        if(Observe is null && diagnostics is null)return;
        bool voice=false,stopVoice=false;
        if(value.GetProperty("type").GetString()=="camera-frame"){
            if(value.TryGetProperty("packet",out var packet) && packet.ValueKind==JsonValueKind.String &&
               packet.GetString() is string text && text.StartsWith("1:",StringComparison.Ordinal)){
                voice=true;
                stopVoice=text.Length<=5 && text.EndsWith(':');
            }
            if(Volatile.Read(ref observationCount)>=(stopVoice?24:voice?12:3))return;
        }
        // A blocked Dispatcher must never take the whole session down: drop the
        // newest observation when the delivery chain is saturated. State events
        // are re-sent on later transitions; the terminal exit is delivered by
        // the reader's own finally path.
        if(Interlocked.Increment(ref observationCount)>64){Interlocked.Decrement(ref observationCount);Interlocked.Increment(ref observationDropped);return;}
        var previous=observations;
        // Observers may synchronously enter the Dispatcher before returning a
        // Task. Never let that callback run inline on the pipe reader.
        var deadline=voice&&!stopVoice?Environment.TickCount64+80:long.MaxValue;
        observations=Task.Run(()=>DeliverObservationAsync(previous,value,deadline));
    }
    private async Task DeliverObservationAsync(Task previous,JsonElement value,long deadline){
        try{
            await previous.ConfigureAwait(false);
            if(stopping || Volatile.Read(ref observationFailure) is not null || Environment.TickCount64>=deadline)return;
            if(value.GetProperty("type").GetString()!="camera-frame")await RecordObservationAsync(value).ConfigureAwait(false);
            var handler=Observe;if(handler is not null)await handler(value).ConfigureAwait(false);
        }catch(Exception error){
            Volatile.Write(ref callbackFault,OwnerCallbackFault.Capture(error,value.GetProperty("type").GetString()??""));
            Interlocked.CompareExchange(ref observationFailure,error,null);
            try{lifetime.Cancel();}catch(ObjectDisposedException){}
            pipe?.Dispose();
        }finally{Interlocked.Decrement(ref observationCount);}
    }
    private async Task RecordObservationAsync(JsonElement value){
        var kind=value.GetProperty("type").GetString();
        if(kind=="role-join-ready")return; // Contains a one-use secret for the other local worker.
        if(diagnostics is not null){
            // Raw approval requests stay excluded from exported reports. Emit
            // a separate scalar notification without copying session/peer IDs.
            if(kind=="approval-request")await diagnostics.RecordAsync(JsonSerializer.SerializeToElement(new{type="consent-status",pending=!string.IsNullOrEmpty(value.GetProperty("sessionId").GetString())}));
            else await diagnostics.RecordAsync(value);
        }
        // One engine now serves many sessions; rotate the capped journal so the
        // support report still sees the newest sessions instead of the first 256
        // records of a long-lived process.
        if((kind=="session-ended" || kind=="lease-progress" && value.TryGetProperty("stage",out var leaseStage) && leaseStage.GetString()=="granted" && value.TryGetProperty("generation",out var leaseGeneration) && leaseGeneration.TryGetInt64(out var leaseNumber) && leaseNumber>0) && diagnosticsRoot is not null)try{var next=Path.Combine(diagnosticsRoot,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(next);activeDiagnostics.TryAdd(next,0);if(journalDirectory is not null && journalDirectory!=mediaDirectory)activeDiagnostics.TryRemove(journalDirectory,out _);journalDirectory=next;diagnostics=new(next);TrimDiagnostics(diagnosticsRoot);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    private async Task ReadEventsAsync(){bool terminalReported=false;string? ownerFailureKind=null;int? ownerFailureLine=null;try{while(!lifetime.IsCancellationRequested && pipe is not null){var value=await PipeProtocol.ReadAsync(pipe,lifetime.Token,(stage,length)=>{ownerReadStage=stage;ownerReadLength=length;}).ConfigureAwait(false);
        var kind=value.GetProperty("type").GetString();
        if(kind=="focus-result"){
            if(!value.TryGetProperty("focusEpoch",out var focusId) || !focusId.TryGetInt64(out long id) || id<=0 || !value.TryGetProperty("focused",out var focusFlag) || focusFlag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new InvalidDataException("Invalid native focus acknowledgement");
            inputFocus.Complete(id,focusFlag.GetBoolean());continue;
        }
        if((kind is "input-text-capability" or "input-text-result") && (!value.TryGetProperty("inputEpoch",out var textGeneration) || !textGeneration.TryGetInt64(out long textEpoch) || textEpoch<=0 || textEpoch!=Interlocked.Read(ref inputEpoch)))continue;
        if(kind=="input-text-capability")textInput.Capability(value.GetProperty("inputEpoch").GetInt64(),value.GetProperty("supported").GetBoolean());
        if(kind=="input-text-result")textInput.Complete(value.GetProperty("inputEpoch").GetInt64(),value.GetProperty("request").GetInt64(),value.GetProperty("applied").GetBoolean());
        if(kind is "ended" or "failure" or "session-ended"){textInput.Reset();controlCommands.Reset();}
        if(kind=="control-state")controlCommands.Apply(value);
        if((kind is "chat-message" or "chat-error" or "chat-delivered") && (!value.TryGetProperty("chatEpoch",out var chatGeneration) || !chatGeneration.TryGetInt64(out var epochValue) || epochValue<=0 || epochValue!=Interlocked.Read(ref chatEpoch)))continue;
        // File events belong to one authorized session. file-state carries its own
        // generation; every other file event must match the open generation, so a
        // late frame from a closed session can never surface in a new one.
        if(kind=="file-state"){var ready=value.TryGetProperty("ready",out var flag) && flag.ValueKind==JsonValueKind.True;Interlocked.Exchange(ref fileEpoch,ready && value.TryGetProperty("fileEpoch",out var generation) && generation.TryGetInt64(out var fileGeneration)?fileGeneration:0);}
        else if(kind is not null && kind.StartsWith("file-",StringComparison.Ordinal) && (!value.TryGetProperty("fileEpoch",out var fileGeneration) || !fileGeneration.TryGetInt64(out var fileEpochValue) || fileEpochValue<=0 || fileEpochValue!=Interlocked.Read(ref fileEpoch)))continue;
        if(kind is "ended" or "failure" or "session-ended")terminalReported=true;
        if(kind=="chat-state"){Interlocked.Exchange(ref chatEpoch,value.GetProperty("ready").GetBoolean()?value.GetProperty("chatEpoch").GetInt64():0);}
        if(kind=="permission"){if(!value.TryGetProperty("inputEpoch",out var generation) || generation.ValueKind!=JsonValueKind.Number || !generation.TryGetInt64(out long epoch) || epoch<0)throw new InvalidDataException("Input generation rejected");Interlocked.Exchange(ref inputEpoch,epoch);textInput.Reset(epoch);}
        else if(kind=="state" && value.TryGetProperty("state",out var state)){
            // A stay-online host reuses one process for many sessions, so a later
            // exit must still be reported as unexpected when no new terminal event
            // preceded it.
            if(state.GetString() is "AwaitingApproval" or "Streaming")terminalReported=false;
            if(state.GetString() is "Suspended" or "Backoff" or "Terminated"){controlCommands.Reset();Interlocked.Exchange(ref inputEpoch,0);Interlocked.Exchange(ref chatEpoch,0);Interlocked.Exchange(ref fileEpoch,0);textInput.Reset();}
        }
        QueueObservation(value);}}catch(Exception e){var source=Volatile.Read(ref observationFailure)??e;Volatile.Write(ref readerFailureCause,source is InvalidDataException && source.Message=="Owner observation backlog"?"observation-backlog":InputFailureCause(source));ownerFailureKind=source.GetType().Name;ownerFailureLine=new StackTrace(source,true).GetFrames()?.FirstOrDefault(frame=>frame?.GetMethod()?.DeclaringType?.Assembly==typeof(NativeEngine).Assembly)?.GetFileLineNumber();}finally{readerEnding=true;controlCommands.Reset();inputFocus.Reset();textInput.Reset();if(!stopping){lifetime.Cancel();pipe?.Dispose();await observations.ConfigureAwait(false);if(!terminalReported || observationFailure is not null){int? nativeExitCode=null;try{if(process is not null && process.HasExited)nativeExitCode=process.ExitCode;}catch(InvalidOperationException){}var failure=JsonSerializer.SerializeToElement(new{type="failure",code="engine-unexpected-exit",ownerFailureKind,ownerFailureLine,nativeExitCode,ownerReadStage,ownerReadLength,observerKind=callbackFault?.Kind,observerTarget=callbackFault?.Target,observerEvent=callbackFault?.Event,observerLine=callbackFault?.Line,v=PipeProtocol.Version});if(diagnostics is not null)await diagnostics.RecordAsync(failure);if(Observe is not null)await Observe(failure);}if(Observe is not null)await Observe(JsonSerializer.SerializeToElement(new{type="exited",v=PipeProtocol.Version}));}}}
    internal static bool StaleVoiceBeforeWrite(JsonObject command,long waitedMs)=>
        waitedMs>=80 && command["type"]?.GetValue<string>()=="media-packet" &&
        command["packet"]?.GetValue<string>() is { Length: >5 } text &&
        text.StartsWith("1:",StringComparison.Ordinal);
    public async Task SendAsync(JsonObject command,TimeSpan? deadline=null){
        var queuedAt=Environment.TickCount64;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(deadline??TimeSpan.FromSeconds(5));
        bool acquired=false;
        try{
            await writer.WaitAsync(timeout.Token).ConfigureAwait(false);
            acquired=true;
            if(stopping && command["type"]?.GetValue<string>()!="disconnect")throw new OperationCanceledException("Native owner is stopping");
            if(pipe is null || !pipe.IsConnected)throw new IOException("Native owner pipe closed");
            // Drop late PCM only before writing the frame. Never cancel an
            // in-flight pipe write, or time out a stop as if it were speech.
            if(StaleVoiceBeforeWrite(command,Environment.TickCount64-queuedAt))return;
            await PipeProtocol.WriteAsync(pipe,command,timeout.Token).ConfigureAwait(false);
        }catch(OperationCanceledException ex) when(!stopping && !lifetime.IsCancellationRequested &&
            timeout.IsCancellationRequested && command["type"]?.GetValue<string>() is "input" or "focus"){
            throw new InputDeadlineException(acquired,ex);
        }finally{if(acquired)writer.Release();}
    }
    private sealed class InputDeadlineException(bool writing,OperationCanceledException inner)
        :OperationCanceledException("Input IPC deadline",inner,inner.CancellationToken){
        public bool Writing=>writing;
    }
    public Task DecideAsync(string session,bool approve,string permission="view-only",bool renewableAvailable=false)=>SendAsync(SessionConsent.IncomingDecision(session,approve,permission,renewableAvailable));
    // Capture before waiting on the writer: queued commands from an old peer
    // must never acquire the generation of a newly authorized peer.
    public Task SendChatAsync(string text)=>SendAsync(new JsonObject{["type"]="chat",["chatEpoch"]=Interlocked.Read(ref chatEpoch),["text"]=text});
    internal Task SendRoomCopyAsync(string text,string sender,long epoch){
        if(epoch<=0 || epoch!=Interlocked.Read(ref chatEpoch))throw new IOException("Chat generation changed");
        return SendAsync(new JsonObject{["type"]="chat",["chatEpoch"]=epoch,["roomSender"]=sender,["text"]=text});
    }
    // Paths never leave the machine except as a local command to the engine; the
    // engine opens the file, hashes and streams it on its own worker thread.
    public Task SendFileOfferAsync(string path,bool inGroup=false)=>SendFileAsync("offer",new JsonObject{["path"]=path,["inGroup"]=inGroup});
    public Task AcceptFileAsync(string transferId,string directory,bool overwrite)=>SendFileAsync("accept",new JsonObject{["transferId"]=transferId,["directory"]=directory,["overwrite"]=overwrite});
    public Task RejectFileAsync(string transferId)=>SendFileAsync("reject",new JsonObject{["transferId"]=transferId,["code"]="declined"});
    public Task CancelFileAsync(string transferId)=>SendFileAsync("cancel",new JsonObject{["transferId"]=transferId});
    private Task SendFileAsync(string action,JsonObject fields){var command=new JsonObject{["type"]="file",["action"]=action,["fileEpoch"]=Interlocked.Read(ref fileEpoch)};foreach(var pair in fields)command[pair.Key]=pair.Value?.DeepClone();return SendAsync(command);}
    public Task SendInputAsync(JsonObject input)=>SendFocusedAsync(new JsonObject{["type"]="input",["inputEpoch"]=Interlocked.Read(ref inputEpoch),["input"]=input});
    public static string InputFailureCause(Exception error)=>error switch {
        InputDeadlineException ex=>ex.Writing?"write-timeout":"queue-timeout",
        TimeoutException=>"ack-timeout",OperationCanceledException=>"cancelled",ObjectDisposedException=>"disposed",
        InvalidDataException=>"invalid-data",IOException=>"pipe-io",_=>"unknown"
    };
    public async Task AbortInputAsync(string stage="owner-input",string cause="unknown"){
        // A second failure must not escalate: the first call already fenced input
        // and either recovered the session or is tearing it down.
        // A closed reader cancels the outstanding focus handshake. Let it drain queued
        // terminal events and report the engine failure before the UI retires the session.
        if(stopping || readerEnding || Interlocked.Exchange(ref inputFailed,1)!=0)return;
        var detectedAt=DateTimeOffset.UtcNow;
        var fault=Volatile.Read(ref callbackFault);
        var readerCause=Volatile.Read(ref readerFailureCause);var readStage=Volatile.Read(ref ownerReadStage);var readLength=Volatile.Read(ref ownerReadLength);var observationsPending=Volatile.Read(ref observationCount);
        var safeStage=stage=="owner-focus"?"owner-focus":"owner-input";
        var epoch=Interlocked.Read(ref inputEpoch);var focus=inputFocus.Epoch;
        // A timed-out focus-off frame resets the handshake epoch even though the
        // native side may never have seen it; the last generation used by sent
        // input still releases any keys held before that request.
        if(focus<=0)focus=Interlocked.Read(ref lastFocusEpoch);
        var detected=JsonSerializer.SerializeToElement(new{type="input-failure-detected",stage=safeStage,cause,readerCause,readStage,readLength,observationsPending,observerKind=fault?.Kind,observerTarget=fault?.Target,observerEvent=fault?.Event,observerLine=fault?.Line});
        var recording=diagnostics?.RecordAsync(detected,detectedAt)??Task.CompletedTask;
        // A live pipe can carry an all-keys release, so input failures must never
        // kill video/chat/file. While the pipe is connected we always fence input
        // and keep the session alive, even if this attempt could not enqueue the
        // release yet (a resize/split burst can stall the writer longer than the
        // 2 s release window). The session is only torn down when the pipe itself
        // is gone, which means the native process already ended and no session can
        // survive it anyway.
        bool canFence=!stopping && pipe?.IsConnected==true,released=false;
        if(canFence && epoch>0 && focus>0){
            try{
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                await writer.WaitAsync(timeout.Token).ConfigureAwait(false);
                try{
                    if(pipe is not null && pipe.IsConnected)
                        await PipeProtocol.WriteAsync(pipe,new JsonObject{["type"]="input",["inputEpoch"]=epoch,["focusEpoch"]=focus,["input"]=new JsonObject{["t"]="release"}},timeout.Token).ConfigureAwait(false);
                }finally{writer.Release();}
                released=true;
            }catch(Exception e) when(e is IOException or OperationCanceledException or ObjectDisposedException){released=false;}
        }
        // Whenever the pipe is connected we fence instead of tearing the session
        // down, even if the release frame could not be enqueued within its 2 s
        // window (a split/resize input burst can stall the writer). Zero
        // epoch/focus already means the native gate rejects every press and any
        // queued unfocus carries its own release barrier, so no key stays held.
        if(canFence){
            textInput.Reset();
            await recording.ConfigureAwait(false);
            var fenced=JsonSerializer.SerializeToElement(new{type="input-fenced",stage=safeStage,cause,released,epochPresent=epoch>0,focusPresent=focus>0,observerKind=fault?.Kind,observerTarget=fault?.Target,observerEvent=fault?.Event,observerLine=fault?.Line,v=PipeProtocol.Version});
            if(diagnostics is not null)await diagnostics.RecordAsync(fenced);
            if(Observe is not null)await Observe(fenced);
            return;
        }
        // A failed write can mark the pipe broken while the reader still has
        // terminal events queued. The reader owns exit reporting for a live run.
        if(reading is not null && pipe is {IsConnected:false}){
            await recording.ConfigureAwait(false);
            return;
        }
        var shutdown=StopAsync(); // No active reader to deliver the terminal event.
        try{await shutdown;}
        finally{await recording;var failure=JsonSerializer.SerializeToElement(new{type="failure",code="input-delivery-failed",stage=safeStage,observerKind=callbackFault?.Kind,observerTarget=callbackFault?.Target,observerEvent=callbackFault?.Event,observerLine=callbackFault?.Line,v=PipeProtocol.Version});if(diagnostics is not null)await diagnostics.RecordAsync(failure);if(Observe is not null){await Observe(failure);await Observe(JsonSerializer.SerializeToElement(new{type="exited",v=PipeProtocol.Version}));}}
    }
    public Task StopAsync(){lock(stopGate)return stopTask??=StopCoreAsync();}
    private async Task StopCoreAsync(){stopping=true;controlCommands.Reset();inputFocus.Reset();textInput.Reset();Interlocked.Exchange(ref chatEpoch,0);Interlocked.Exchange(ref fileEpoch,0);Interlocked.Exchange(ref inputEpoch,0);if(pipe?.IsConnected==true)try{await SendAsync(new JsonObject{["type"]="disconnect"},TimeSpan.FromSeconds(1));}catch(Exception e) when(e is IOException or OperationCanceledException or ObjectDisposedException){ }if(process is not null && !process.HasExited){using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));try{await process.WaitForExitAsync(deadline.Token);}catch(OperationCanceledException){if(!process.HasExited){process.Kill();await process.WaitForExitAsync();}}}lifetime.Cancel();pipe?.Dispose();try{if(reading is not null)await reading;await observations.ConfigureAwait(false);}finally{process?.Dispose();}}
    public async ValueTask DisposeAsync(){try{await StopAsync();
#if WIN7
        if(relay!=null)await relay.ConfigureAwait(false);
#endif
    }finally{if(Interlocked.Exchange(ref disposed,1)==0){if(mediaDirectory is not null)activeDiagnostics.TryRemove(mediaDirectory,out _);if(journalDirectory is not null)activeDiagnostics.TryRemove(journalDirectory,out _);lifetime.Dispose();writer.Dispose();}}}
}
