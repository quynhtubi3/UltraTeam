using System.IO;
using System.Text.Json.Nodes;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class NativeFocusHandshakeTests {
    [Fact] public async Task PipeWriteAloneCannotGrantInputAndWrongAcknowledgementIsIgnored(){
        var focus=new NativeFocusHandshake();long request=0;
        var transition=focus.RequestAsync(true,v=>{request=v["focusEpoch"]!.GetValue<long>();return Task.CompletedTask;});
        Assert.False(transition.IsCompleted);Assert.Equal(0,focus.Epoch);
        focus.Complete(request+1,true);focus.Complete(request,false);Assert.False(transition.IsCompleted);
        focus.Complete(request,true);await transition;Assert.Equal(request,focus.Epoch);
        long off=0;var release=focus.RequestAsync(false,v=>{off=v["focusEpoch"]!.GetValue<long>();return Task.CompletedTask;});
        Assert.Equal(0,focus.Epoch);Assert.False(release.IsCompleted);focus.Complete(off,false);await release;Assert.Equal(0,focus.Epoch);
    }
    [Fact] public async Task TimeoutIsClosedAndLateAcknowledgementCannotEnableInput(){
        var focus=new NativeFocusHandshake();long request=0;
        await Assert.ThrowsAsync<TimeoutException>(()=>focus.RequestAsync(true,v=>{request=v["focusEpoch"]!.GetValue<long>();return Task.CompletedTask;},TimeSpan.FromMilliseconds(25)));
        focus.Complete(request,true);Assert.Equal(0,focus.Epoch);
        long next=0;var retry=focus.RequestAsync(true,v=>{next=v["focusEpoch"]!.GetValue<long>();return Task.CompletedTask;});
        focus.Complete(request,true);Assert.False(retry.IsCompleted);focus.Complete(next,true);await retry;Assert.Equal(next,focus.Epoch);
    }
    [Fact] public async Task ResetCancelsPendingAndRejectsConcurrentRequests(){
        var focus=new NativeFocusHandshake();long request=0;
        var pending=focus.RequestAsync(true,v=>{request=v["focusEpoch"]!.GetValue<long>();return Task.CompletedTask;});
        await Assert.ThrowsAsync<IOException>(()=>focus.RequestAsync(false,_=>Task.CompletedTask));
        focus.Reset();focus.Complete(request,true);Assert.Equal(0,focus.Epoch);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending);
    }
}
