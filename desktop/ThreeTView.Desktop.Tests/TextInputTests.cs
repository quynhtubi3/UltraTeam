using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class TextInputTests {
    [Theory]
    [InlineData("Tiếng Việt có dấu",true)]
    [InlineData("e\u0301",true)]
    [InlineData("😀",true)]
    [InlineData("",false)]
    [InlineData("a\nb",false)]
    [InlineData("a\t",false)]
    [InlineData("\u007f",false)]
    public void ValidatesUnicodeWithoutControlCharacters(string text,bool expected)=>Assert.Equal(expected,TextInputDelivery.IsValid(text));
    [Fact] public void RejectsMalformedAndOverBudgetText(){Assert.False(TextInputDelivery.IsValid("\ud800"));Assert.False(TextInputDelivery.IsValid(new string('a',129)));Assert.False(TextInputDelivery.IsValid(new string('ệ',86)));}
    [Fact] public async Task RequiresCapabilityAndFencesAcknowledgements(){
        var input=new TextInputDelivery();input.Reset(1);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>input.SendAsync("a",_=>Task.CompletedTask));
        input.Capability(2,true);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>input.SendAsync("a",_=>Task.CompletedTask));
        input.Capability(1,true);JsonObject? wire=null;
        var pending=input.SendAsync("Tiếng Việt",value=>{wire=value;return Task.CompletedTask;});
        Assert.Equal(1,wire!["inputEpoch"]!.GetValue<long>());long request=wire["input"]!["request"]!.GetValue<long>();
        input.Complete(2,request,true);input.Complete(1,request+1,true);Assert.False(pending.IsCompleted);
        // Natural typing commits several syllables per second: bounded
        // concurrency is allowed, excess commits are rejected, not queued.
        var extras=new List<Task<bool>>();var extraIds=new long[TextInputDelivery.MaxInFlight-1];
        for(int i=0;i<TextInputDelivery.MaxInFlight-1;i++){var slot=i;extras.Add(input.SendAsync("c",value=>{extraIds[slot]=value["input"]!["request"]!.GetValue<long>();return Task.CompletedTask;}));}
        await Assert.ThrowsAsync<InvalidOperationException>(()=>input.SendAsync("d",_=>Task.CompletedTask));
        input.Complete(1,request,true);Assert.True(await pending);
        foreach(var id in extraIds)input.Complete(1,id,true);
        foreach(var extra in extras)Assert.True(await extra);
        var revoked=input.SendAsync("b",_=>Task.CompletedTask);input.Reset(2);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>revoked);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>input.SendAsync("b",_=>Task.CompletedTask));
    }
    [Fact] public async Task TimeoutNeverRetriesOrAcceptsAnOldResult(){
        var input=new TextInputDelivery();input.Reset(7);input.Capability(7,true);int sends=0;long old=0;
        await Assert.ThrowsAsync<TimeoutException>(()=>input.SendAsync("a",v=>{sends++;old=v["input"]!["request"]!.GetValue<long>();return Task.CompletedTask;},TimeSpan.FromMilliseconds(25)));
        Assert.Equal(1,sends);
        long current=0;var pending=input.SendAsync("b",v=>{current=v["input"]!["request"]!.GetValue<long>();return Task.CompletedTask;});
        input.Complete(7,old,true);Assert.False(pending.IsCompleted);input.Complete(7,current,false);Assert.False(await pending);
    }
    [Fact] public void OnlyOwnMarkedInjectionIsRejectedSoLocalImeStillReachesTheWindow(){
        Assert.False(InjectedInputFilter.RejectInjected(true,0)); // Unikey/TSF synthesis stays allowed.
        Assert.True(InjectedInputFilter.RejectInjected(true,InjectedInputFilter.RemoteInputMarker));
        Assert.False(InjectedInputFilter.RejectInjected(false,InjectedInputFilter.RemoteInputMarker));
        foreach(var type in new[]{"input-text-result","input-text-capability","input"})Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type,text="PRIVATE"})));
    }
}
