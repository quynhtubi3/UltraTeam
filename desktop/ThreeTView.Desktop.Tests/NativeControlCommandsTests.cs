using System.IO;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public class NativeControlCommandsTests {
    private static JsonElement State(long epoch,bool available=true,bool ready=true)=>JsonSerializer.SerializeToElement(new{available,ready,ownerControlEpoch=epoch});
    [Fact] public void ColdAndResetCommandsCannotAcquireFreshAuthority(){
        var fence=new NativeControlCommands();fence.Configure(true);
        Assert.Throws<InvalidOperationException>(()=>fence.Create("grant",1));
        fence.Apply(State(1));Assert.Equal(1,fence.Create("grant",1)["ownerControlEpoch"]!.GetValue<long>());
        fence.Reset();Assert.Throws<InvalidOperationException>(()=>fence.Create("grant",1));
        Assert.Throws<InvalidDataException>(()=>fence.Apply(State(1)));
        fence.Apply(State(2));Assert.Throws<InvalidOperationException>(()=>fence.Create("grant",1));
        Assert.Equal("revoke",fence.Create("revoke",2)["action"]!.GetValue<string>());
    }
    [Theory] [InlineData(true,"request")] [InlineData(false,"grant")] [InlineData(false,"revoke")]
    public void RolesCannotImpersonateEachOther(bool host,string action){var fence=new NativeControlCommands();fence.Configure(host);fence.Apply(State(1));Assert.Throws<InvalidOperationException>(()=>fence.Create(action,1));}
    [Fact] public void RepeatedCurrentNotificationsAreAllowedButNoGenerationRollback(){
        var fence=new NativeControlCommands();fence.Apply(State(3));fence.Apply(State(3));Assert.Equal("request",fence.Create("request",3)["action"]!.GetValue<string>());
        Assert.Throws<InvalidDataException>(()=>fence.Apply(State(2)));
        fence.Apply(State(0,false,false));Assert.Throws<InvalidDataException>(()=>fence.Apply(State(3)));
    }
    [Theory] [InlineData(-1,true,true)] [InlineData(0,true,true)] [InlineData(1,false,true)] [InlineData(1,true,false)]
    public void MalformedStatesRejected(long epoch,bool available,bool ready){var fence=new NativeControlCommands();Assert.Throws<InvalidDataException>(()=>fence.Apply(State(epoch,available,ready)));}
    [Fact] public void UnknownCommandsNeverEnterOwnerPipe(){var fence=new NativeControlCommands();fence.Apply(State(1));Assert.Throws<ArgumentException>(()=>fence.Create("execute",1));}
    [Fact] public void ControlDiagnosticsNeverIncludeWireSecretsOrOwnerEpoch(){
        var state=JsonSerializer.SerializeToElement(new{type="control-state",stage="waiting",available=true,ready=false,requested=true,ownerControlEpoch=42,controlToken="SECRET",nonce="SECRET",intentId="SECRET"});
        var safe=SessionDiagnostics.Filter(state)!;Assert.Contains("waiting",safe);Assert.DoesNotContain("SECRET",safe);Assert.DoesNotContain("ownerControlEpoch",safe);
        Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="control-state",stage="SECRET"})));
        var cleanup=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="control-cleanup",complete=true,nativeGeneration=42,controlToken="SECRET"}))!;
        Assert.Contains("true",cleanup);Assert.DoesNotContain("SECRET",cleanup);Assert.DoesNotContain("nativeGeneration",cleanup);
    }
}
