using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Synthetic workers only: no native process, approval, capture or OS input.
public sealed class PrimaryDisconnectTests {
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    [Fact] public async Task PrimaryRowStopDoesNotStopSiblingOrDisableAccessPolicy(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-primary-fixture-"+Guid.NewGuid().ToString("N"));
        await using var model=new MainViewModel(root,Dispatcher.CurrentDispatcher);
        var control=(HostControlReservation)typeof(MainViewModel).GetField("hostControl",Private)!.GetValue(model)!;
        var sibling=new HostParticipant(1,Dispatcher.CurrentDispatcher,control,()=>new JsonObject(),0,root);
        typeof(HostParticipant).GetField("active",Private)!.SetValue(sibling,true);model.HostParticipants.Add(sibling);
        typeof(MainViewModel).GetField("passwordAccessEnabled",Private)!.SetValue(model,true);
        var old=new NativeEngine();typeof(MainViewModel).GetField("engine",Private)!.SetValue(model,old);
        bool notified=false;model.SharingChanged=_=>{notified=true;Assert.True((bool)typeof(NativeEngine).GetField("stopping",Private)!.GetValue(old)!);};
        await ((Task)typeof(MainViewModel).GetMethod("StopPrimarySessionAsync",Private)!.Invoke(model,null)!).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(notified);Assert.True(sibling.IsActive);Assert.Same(sibling,Assert.Single(model.HostParticipants));Assert.True(model.PasswordAccessEnabled);
    }
    [Fact] public async Task RegistrationRetryExhaustionKeepsAnotherActiveHostSlot(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-listener-fixture-"+Guid.NewGuid().ToString("N"));
        await using var model=new MainViewModel(root,Dispatcher.CurrentDispatcher);
        var control=(HostControlReservation)typeof(MainViewModel).GetField("hostControl",Private)!.GetValue(model)!;
        var sibling=new HostParticipant(1,Dispatcher.CurrentDispatcher,control,()=>new JsonObject(),0,root);
        typeof(HostParticipant).GetField("active",Private)!.SetValue(sibling,true);
        model.HostParticipants.Add(sibling);
        var now=DateTimeOffset.UtcNow;
        var enrollment=new Enrollment("fixture","1234",now.AddMinutes(1),now.AddMinutes(2),"host","fixture","viewer","fixture");
        typeof(MainViewModel).GetField("enrollment",Private)!.SetValue(model,enrollment);
        // Exercise exit cleanup without scheduling a replacement process.
        typeof(MainViewModel).GetField("autoResuming",Private)!.SetValue(model,true);
        var old=new NativeEngine();
        typeof(MainViewModel).GetField("engine",Private)!.SetValue(model,old);
        var failure=System.Text.Json.JsonSerializer.SerializeToElement(new{type="failure",code="registration-retries-exhausted"});
        typeof(MainViewModel).GetMethod("OnEngineEvent",Private)!.Invoke(model,[old,failure]);
        await ((Task)typeof(MainViewModel).GetMethod("FinishedAsync",Private)!.Invoke(model,[old])!).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(sibling.IsActive);
        Assert.Same(sibling,Assert.Single(model.HostParticipants));
    }
    [Fact] public async Task GlobalStopWaitsForAnAlreadyRetiringPrimaryWorker(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-primary-fixture-"+Guid.NewGuid().ToString("N"));
        await using var model=new MainViewModel(root,Dispatcher.CurrentDispatcher);
        var old=new NativeEngine();var reader=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        typeof(NativeEngine).GetField("reading",Private)!.SetValue(old,reader.Task);
        typeof(MainViewModel).GetField("engine",Private)!.SetValue(model,old);
        var primary=(Task)typeof(MainViewModel).GetMethod("StopPrimarySessionAsync",Private)!.Invoke(model,null)!;
        var all=model.DisconnectAsync();
        try{Assert.False(primary.IsCompleted);Assert.False(all.IsCompleted);}
        finally{reader.TrySetResult();await Task.WhenAll(primary,all).WaitAsync(TimeSpan.FromSeconds(5));}
    }
}
