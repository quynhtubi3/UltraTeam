using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
[CollectionDefinition("Native owner pipe timing", DisableParallelization=true)]
public sealed class NativeOwnerPipeTimingCollection { }
// Exercise production deadlines without unrelated WPF/crypto fixtures competing
// for test-host scheduling. Concurrent routing is tested inside FocusBurstTests.
[Collection("Native owner pipe timing")]
public sealed class NativeFocusPipeTests {
    [Theory][InlineData(0,false,1)][InlineData(1500,false,1)][InlineData(0,true,1)][InlineData(0,false,500)]
    public async Task ActualOwnerPipeAcknowledgesFocusWithoutGrantingControl(int ownerReadDelayMs,bool unbuffered,int cycles){
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null && !File.Exists(Path.Combine(root.FullName,"AGENTS.md")))root=root.Parent;
        Assert.NotNull(root);var binary=Path.Combine(root!.FullName,"build","network","bin","Release","3TView.NetworkTests.exe");Assert.True(File.Exists(binary));
        var name="ThreeTView-focus-fixture-"+Guid.NewGuid().ToString("N");
        // Match the bounded production NativeEngine owner pipe. Zero buffers
        // make the native writer depend on the test thread being scheduled.
        int buffer=unbuffered?0:PipeProtocol.MaximumMessageBytes+4;
        await using var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,buffer,buffer);
        var start=new ProcessStartInfo(binary){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add("--focus-pipe-fixture");start.ArgumentList.Add(name);start.ArgumentList.Add(Environment.ProcessId.ToString());
        using var process=Process.Start(start)!;process.BeginOutputReadLine();var errors=process.StandardError.ReadToEndAsync();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try{
            await pipe.WaitForConnectionAsync(timeout.Token);PipeProtocol.VerifyClient(pipe,process.Id);
            await PipeProtocol.WriteAsync(pipe,new JsonObject{["type"]="initialize",["config"]=new JsonObject()},timeout.Token);
            if(unbuffered){
                // Deterministic reproduction of the old fixture: withhold every
                // read, so the zero-buffer native ready write must time out.
                await process.WaitForExitAsync(timeout.Token);Assert.Equal(2,process.ExitCode);
                Assert.Contains("FOCUS_PIPE_FIXTURE_FAILED code=268436916",await errors);return;
            }
            if(ownerReadDelayMs>0)await Task.Delay(ownerReadDelayMs,timeout.Token);
            var ready=await PipeProtocol.ReadAsync(pipe,timeout.Token);Assert.Equal("ready",ready.GetProperty("type").GetString());Assert.False(ready.GetProperty("authorized").GetBoolean());
            var focus=new NativeFocusHandshake();
            async Task Select(bool value){
                var pending=focus.RequestAsync(value,v=>PipeProtocol.WriteAsync(pipe,v,timeout.Token));
                var ack=await PipeProtocol.ReadAsync(pipe,timeout.Token);Assert.Equal("focus-result",ack.GetProperty("type").GetString());
                focus.Complete(ack.GetProperty("focusEpoch").GetInt64(),ack.GetProperty("focused").GetBoolean());await pending;
            }
            await Select(true);Assert.True(focus.Epoch>0);
            // Local selection is not application authorization. Native refuses
            // text even with the current focus ID and a well-formed input packet.
            await PipeProtocol.WriteAsync(pipe,new JsonObject{["type"]="input",["focusEpoch"]=focus.Epoch,["inputEpoch"]=1,["input"]=new JsonObject{["t"]="text",["text"]="fixture",["request"]=1,["epoch"]=1}},timeout.Token);
            var rejected=await PipeProtocol.ReadAsync(pipe,timeout.Token);Assert.Equal("input-text-result",rejected.GetProperty("type").GetString());Assert.False(rejected.GetProperty("applied").GetBoolean());
            await Select(false);Assert.Equal(0,focus.Epoch);
            // Repeated real native IPC transitions, never OS input, media,
            // approval, or an assertion of release on a remote computer.
            for(int i=1;i<cycles;i++){await Select(true);await Select(false);}
            Assert.Equal(0,focus.Epoch);
            await PipeProtocol.WriteAsync(pipe,new JsonObject{["type"]="disconnect"},timeout.Token);
            await process.WaitForExitAsync(timeout.Token);Assert.Equal(0,process.ExitCode);
        }finally{if(!process.HasExited){process.Kill();await process.WaitForExitAsync();}}
    }
}
