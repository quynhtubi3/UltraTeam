using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Synthetic owner IPC only. No native process, real Host, capture or SendInput.
internal static class PasswordAccessOwnerChecks {
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    public static void Run(){
        var dispatcher=Dispatcher.CurrentDispatcher;var previous=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try{var task=RunAsync();var bounded=task.WaitAsync(TimeSpan.FromSeconds(20));var frame=new DispatcherFrame();_=bounded.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.Default);Dispatcher.PushFrame(frame);bounded.GetAwaiter().GetResult();}
        finally{SynchronizationContext.SetSynchronizationContext(previous);}
    }
    private sealed class Owner: IAsyncDisposable {
        public NativeEngine Engine=new();public NamedPipeServerStream Server;public NamedPipeClientStream Client;
        public Owner(){var name="3tview-policy-owner-"+Guid.NewGuid().ToString("N");Server=new(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);Client=new(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);}
        public async Task Connect(){var connect=Client.ConnectAsync();await Server.WaitForConnectionAsync();await connect;typeof(NativeEngine).GetField("pipe",Private)!.SetValue(Engine,Server);}
        public async ValueTask DisposeAsync(){Client.Dispose();await Engine.DisposeAsync();Server.Dispose();}
    }
    private static void Event(object model,string method,NativeEngine engine,object message)=>model.GetType().GetMethod(method,Private)!.Invoke(model,[engine,JsonSerializer.SerializeToElement(message)]);
    private static async Task RunAsync(){
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var dispatcher=Dispatcher.CurrentDispatcher;
        await using(var owner=new Owner()){
            await owner.Connect();await using var model=new MainViewModel("unused-policy-fixture",dispatcher);
            typeof(MainViewModel).GetField("engine",Private)!.SetValue(model,owner.Engine);
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.PasswordAccessEnabled))!.GetSetMethod(true)!.Invoke(model,[true]);
            Event(model,"OnEngineEvent",owner.Engine,new{type="host-capacity",capacity=1,concurrentControl=true,passwordAccessSupported=true});
            Event(model,"OnEngineEvent",owner.Engine,new{type="approval-request",sessionId=new string('A',32),viewerId="12345678",passwordAccessAuthorized=true});
            var decision=await PipeProtocol.ReadAsync(owner.Client,deadline.Token);Assert.Equal("decision",decision.GetProperty("type").GetString());Assert.True(decision.GetProperty("approve").GetBoolean());Assert.Equal("view-control",decision.GetProperty("permission").GetString());Assert.True(decision.GetProperty("chatAllowed").GetBoolean());Assert.False(model.Chat.Ready);
            await ((Task)typeof(MainViewModel).GetField("passwordDecision",Private)!.GetValue(model)!).WaitAsync(deadline.Token);
            Assert.True(model.IsActive);await model.DisconnectAsync();Assert.False(model.PasswordAccessEnabled);Assert.False(model.IsActive);
        }
        using var control=new HostControlReservation();control.SetConcurrent(true);
        for(var slot=1;slot<=3;slot++){
            await using var owner=new Owner();await owner.Connect();await using var actor=new HostParticipant(slot,dispatcher,control,()=>new JsonObject(),0,"unused",()=>true);
            typeof(HostParticipant).GetField("engine",Private)!.SetValue(actor,owner.Engine);
            Event(actor,"Observe",owner.Engine,new{type="host-capacity",passwordAccessSupported=true});
            Event(actor,"Observe",owner.Engine,new{type="approval-request",sessionId=new string((char)('A'+slot),32),viewerId="12345678",passwordAccessAuthorized=true});
            var decision=await PipeProtocol.ReadAsync(owner.Client,deadline.Token);Assert.True(decision.GetProperty("approve").GetBoolean());Assert.Equal("view-control",decision.GetProperty("permission").GetString());Assert.False(actor.Chat.Ready);
            await ((Task)typeof(HostParticipant).GetField("passwordDecision",Private)!.GetValue(actor)!).WaitAsync(deadline.Token);Assert.True(actor.IsActive);
        }
        await using(var model=new MainViewModel("unused-stop-all-fixture",dispatcher)){
            var reservation=(HostControlReservation)typeof(MainViewModel).GetField("hostControl",Private)!.GetValue(model)!;
            var actor=new HostParticipant(1,dispatcher,reservation,()=>new(),0,"unused");model.HostParticipants.Add(actor);
            typeof(HostParticipant).GetProperty(nameof(HostParticipant.IsActive))!.GetSetMethod(true)!.Invoke(actor,[true]);
            Assert.False(model.IsActive);Assert.True(model.Disconnect.CanExecute(null));await model.DisconnectAsync();Assert.Empty(model.HostParticipants);Assert.False(model.Disconnect.CanExecute(null));
        }
    }
}
