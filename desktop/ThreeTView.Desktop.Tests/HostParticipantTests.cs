using System.Reflection;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class HostParticipantTests {
    [Fact][Trait("Category","WindowsNative")] public async Task ManagedKeeperMappingIsAcceptedByNativeSecurityAndOwnershipChecks(){
        using var control=new HostControlReservation();string host="managed-parent-"+Guid.NewGuid().ToString("N");control.ProtectHost(host);
        var directory=new DirectoryInfo(AppContext.BaseDirectory);while(directory is not null&&!File.Exists(Path.Combine(directory.FullName,"AGENTS.md")))directory=directory.Parent;
        Assert.NotNull(directory);string executable=Path.Combine(directory!.FullName,"build","network","bin","Release","3TView.ConcurrentInputTests.exe");Assert.True(File.Exists(executable),"Build ThreeTView.ConcurrentInputTests first.");
        var start=new System.Diagnostics.ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};start.ArgumentList.Add("--parent-map");start.ArgumentList.Add(host);
        using var child=System.Diagnostics.Process.Start(start)!;var output=child.StandardOutput.ReadToEndAsync();var error=child.StandardError.ReadToEndAsync();
        try{await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));Assert.Equal(0,child.ExitCode);Assert.Contains("MANAGED_PARENT_MAP_PASS",await output);Assert.Equal("",await error);}
        finally{if(!child.HasExited){child.Kill();await child.WaitForExitAsync();}} // Isolated fake-input fixture only.
    }
    [Fact] public void NegotiatedConcurrentReservationAllowsFourAndReleasesIndependently(){
        using var control=new HostControlReservation();control.SetConcurrent(true);
        for(int slot=0;slot<4;++slot)Assert.True(control.Acquire(slot));
        Assert.False(control.Acquire(4));Assert.False(control.Acquire(-1));
        control.Release(1);Assert.True(control.Acquire(1));
        control.SetConcurrent(false);Assert.False(control.Available(2));
        for(int slot=0;slot<4;++slot)control.Release(slot);Assert.True(control.Acquire(3));
    }
    [Fact] public void ConcurrentModeCannotOverrideViewOnlyOrPoison(){
        using var restricted=new HostControlReservation();restricted.SetConcurrent(true);restricted.RestrictToViewOnly();
        for(int slot=0;slot<4;++slot)Assert.False(restricted.Acquire(slot));
        using var control=new HostControlReservation();control.SetConcurrent(true);var host="concurrent-"+Guid.NewGuid().ToString("N");control.ProtectHost(host);
        using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
        using var poison=EventWaitHandle.OpenExisting("Local\\3TView.HostControl."+identity.User!.Value+"."+host+".poison");poison.Set();
        for(int slot=0;slot<4;++slot)Assert.False(control.Acquire(slot));
    }
    [Fact] public void RestrictiveDiagnosticCannotGrantAnyControlSlot(){
        using var control=new HostControlReservation();control.RestrictToViewOnly();
        for(int slot=0;slot<4;slot++)Assert.False(control.Acquire(slot));
    }
    [Fact] public async Task SynchronouslyCompletedStopDoesNotCacheAndSkipLaterCleanup(){
        await using var host=new HostParticipant(1,Dispatcher.CurrentDispatcher,new(),()=>new(),0,"unused");
        await host.StopAsync(false);
        var field=typeof(HostParticipant).GetField("engine",BindingFlags.NonPublic|BindingFlags.Instance)!;
        field.SetValue(host,new NativeEngine());await host.StopAsync(false);Assert.Null(field.GetValue(host));
    }
    [Fact] public async Task DisposeRetiresAWorkerCreatedByAnAlreadyRunningRestart(){
        var host=new HostParticipant(1,Dispatcher.CurrentDispatcher,new(),()=>new(),0,"unused");
        var stop=typeof(HostParticipant).GetField("stopTask",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var engine=typeof(HostParticipant).GetField("engine",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var pending=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);stop.SetValue(host,pending.Task);
        var disposing=host.DisposeAsync().AsTask();engine.SetValue(host,new NativeEngine());stop.SetValue(host,null);pending.SetResult();
        await disposing;Assert.Null(engine.GetValue(host));
    }
    [Fact] public void CleanupPoisonSurvivesAutomaticWorkerReplacementUntilAppKeeperCloses(){
        var key="fixture-"+Guid.NewGuid().ToString("N");
        using var first=new HostControlReservation();using var second=new HostControlReservation();using var third=new HostControlReservation();
        first.ProtectHost(key);Assert.True(first.Available(0));
        using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent()){
            using var signal=EventWaitHandle.OpenExisting("Local\\3TView.HostControl."+identity.User!.Value+"."+key+".poison");signal.Set();
        }
        Assert.False(first.Available(0));second.ProtectHost(key);Assert.False(second.Available(1));
        first.Dispose();third.ProtectHost(key);Assert.False(third.Available(2));
    }
    [Fact] public void ControlReservationIsExclusiveAndForeignReleaseCannotUnlockIt(){
        var control=new HostControlReservation();Assert.True(control.Acquire(0));Assert.True(control.Acquire(0));
        for(int i=1;i<4;i++)Assert.False(control.Acquire(i));
        control.Release(2);Assert.False(control.Available(1));control.Release(0);Assert.True(control.Acquire(3));
    }
    [Fact] public async Task ParticipantsKeepConsentChatAndControlStateSeparate(){
        var control=new HostControlReservation();
        await using var a=new HostParticipant(1,Dispatcher.CurrentDispatcher,control,()=>new JsonObject(),0,"unused");
        await using var b=new HostParticipant(2,Dispatcher.CurrentDispatcher,control,()=>new JsonObject(),0,"unused");
        var ea=new NativeEngine();var eb=new NativeEngine();
        var field=typeof(HostParticipant).GetField("engine",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var method=typeof(HostParticipant).GetMethod("Observe",BindingFlags.NonPublic|BindingFlags.Instance)!;
        field.SetValue(a,ea);field.SetValue(b,eb);
        void Event(HostParticipant target,NativeEngine engine,object value)=>method.Invoke(target,[engine,JsonSerializer.SerializeToElement(value)]);
        Event(a,ea,new{type="approval-request",sessionId=new string('A',32),viewerId="11111111"});
        Event(b,eb,new{type="approval-request",sessionId=new string('B',32),viewerId="22222222"});
        Assert.True(a.IsPending);Assert.True(b.IsPending);Assert.False(a.IsActive);Assert.False(b.IsActive);
        Assert.True(control.Acquire(1));Assert.False(b.ApproveControl.CanExecute(null));Assert.True(b.Approve.CanExecute(null));
        Event(a,ea,new{type="permission",permission="view-control",chatAllowed=true});
        Event(a,ea,new{type="chat-state",ready=true});Event(a,ea,new{type="chat-message",local=false,text="fixture-a",sequence=1});
        Assert.True(a.CanControl);Assert.False(b.CanControl);Assert.Single(a.Chat.Messages);Assert.Empty(b.Chat.Messages);Assert.False(b.Chat.Ready);
        Event(a,ea,new{type="session-ended",reason="peer-disconnected"});
        Assert.False(a.Chat.Ready);Assert.True(b.IsPending);Assert.True(b.ApproveControl.CanExecute(null));
        // No approval command was executed and neither engine was started.
    }
    [Theory][InlineData(0)][InlineData(4)] public void AuxiliarySlotBoundsAreExplicit(int slot)=>Assert.Throws<ArgumentOutOfRangeException>(()=>new HostParticipant(slot,Dispatcher.CurrentDispatcher,new(),()=>new(),0,"unused"));
}
