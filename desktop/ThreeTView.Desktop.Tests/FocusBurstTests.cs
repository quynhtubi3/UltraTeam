using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
using Xunit.Abstractions;
namespace ThreeTView.Desktop.Tests;
public sealed class FocusBurstTests(ITestOutputHelper output) {
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private sealed class Wire: IAsyncDisposable {
        public readonly NativeEngine Engine=new();
        public readonly ConcurrentQueue<bool> Focus=new();public int Releases;
        public readonly TaskCompletionSource First=new(TaskCreationOptions.RunContinuationsAsynchronously),Unblock=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly NamedPipeServerStream server;private readonly NamedPipeClientStream client;private Task reading=Task.CompletedTask,blockedAck=Task.CompletedTask;
        private Wire(string name){server=new(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);client=new(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);}
        public static async Task<Wire> Open(bool blocked=true){
            var wire=new Wire("ThreeTView-focus-burst-"+Guid.NewGuid().ToString("N"));using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var connect=wire.client.ConnectAsync(deadline.Token);await wire.server.WaitForConnectionAsync(deadline.Token);await connect;
            typeof(NativeEngine).GetField("pipe",Private)!.SetValue(wire.Engine,wire.server);
            if(!blocked)wire.Unblock.SetResult();wire.reading=wire.Read();return wire;
        }
        private async Task Read(){
            try{while(true){
                var message=await PipeProtocol.ReadAsync(client,CancellationToken.None);var type=message.GetProperty("type").GetString();
                if(type=="disconnect")return;
                if(type=="input"){Interlocked.Increment(ref Releases);continue;}
                if(type!="focus")throw new InvalidDataException("Unexpected fixture command");
                var id=message.GetProperty("focusEpoch").GetInt64();var focused=message.GetProperty("focused").GetBoolean();
                Focus.Enqueue(focused);First.TrySetResult();
                var handshake=(NativeFocusHandshake)typeof(NativeEngine).GetField("inputFocus",Private)!.GetValue(Engine)!;
                if(!Unblock.Task.IsCompleted){blockedAck=DelayedAck(handshake,id,focused);continue;}
                handshake.Complete(id,focused);
            }}catch(Exception error) when(error is IOException or ObjectDisposedException or OperationCanceledException){}
        }
        private async Task DelayedAck(NativeFocusHandshake handshake,long id,bool focused){await Unblock.Task;handshake.Complete(id,focused);}
        public RemoteSession Session(char id){
            var session=new RemoteSession(new string(id,24),"focus fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
            typeof(RemoteSession).GetField("engine",Private)!.SetValue(session,Engine);typeof(RemoteSession).GetField("started",Private)!.SetValue(session,true);return session;
        }
        public async ValueTask DisposeAsync(){Unblock.TrySetResult();try{await Engine.DisposeAsync();}finally{client.Dispose();server.Dispose();await reading.WaitAsync(TimeSpan.FromSeconds(5));await blockedAck;}}
    }
    [Fact] public async Task NativeFocusBurstKeepsOnlyCurrentIntentAndRequiredRelease(){
        await using var wire=await Wire.Open();var session=wire.Session('A');
        try{
            var first=session.SetFocusAsync(true);await wire.First.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for(int i=0;i<128;i++){_=session.SetFocusAsync(false);_=session.SetFocusAsync(true);}
            var final=session.SetFocusAsync(false);wire.Unblock.SetResult();await final.WaitAsync(TimeSpan.FromSeconds(15));
            output.WriteLine($"burst=258 native_focus_requests={wire.Focus.Count} extra_release_writes={wire.Releases}");
            Assert.InRange(wire.Focus.Count,1,3);Assert.False(wire.Focus.Last());Assert.Same(first,final);
            Assert.False((bool)typeof(RemoteSession).GetField("focused",Private)!.GetValue(session)!);
        }finally{wire.Unblock.TrySetResult();await session.CloseAsync();}
    }
    [Fact] public async Task TabSelectionBurstSharesOneRouterAndNeverEnablesSiblingBeforeRelease(){
        await using var a=await Wire.Open();await using var b=await Wire.Open(blocked:false);
        var first=a.Session('A');var second=b.Session('B');
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-focus-burst"),Dispatcher.CurrentDispatcher);
        Task Routing()=>(Task)typeof(MainViewModel).GetField("inputFocusTask",Private)!.GetValue(model)!;
        try{
            model.Sessions.Add(first);model.Sessions.Add(second);model.SelectedSession=first;model.SetViewerInputActive(true);
            await a.First.Task.WaitAsync(TimeSpan.FromSeconds(5));var tasks=new HashSet<Task>{Routing()};
            for(int i=0;i<128;i++){model.SelectedSession=second;tasks.Add(Routing());model.SelectedSession=first;tasks.Add(Routing());}
            model.SelectedSession=second;tasks.Add(Routing());Assert.Empty(b.Focus);
            a.Unblock.SetResult();await Routing().WaitAsync(TimeSpan.FromSeconds(15));
            output.WriteLine($"selection_changes=257 distinct_router_tasks={tasks.Count} a_focus={a.Focus.Count} b_focus={b.Focus.Count}");
            _=Assert.Single(tasks);Assert.False(a.Focus.Last());Assert.True(b.Focus.Last());
        }finally{a.Unblock.TrySetResult();await model.DisposeAsync();}
    }
    [Fact] public async Task ClosingDoesNotWaitForBlockedFocusAcknowledgement(){
        await using var wire=await Wire.Open();var session=wire.Session('A');
        try{
            _=session.SetFocusAsync(true);await wire.First.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(1));
            Assert.True(session.IsClosed);Assert.False(wire.Unblock.Task.IsCompleted);
        }finally{wire.Unblock.TrySetResult();await session.CloseAsync();}
    }
    [Fact] public async Task LateWindowDeactivationCannotDisableTheNewWindow(){
        await using var a=await Wire.Open(blocked:false);await using var b=await Wire.Open(blocked:false);
        var first=a.Session('A');var second=b.Session('B');
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-window-owner-fixture"),Dispatcher.CurrentDispatcher);
        Task Routing()=>(Task)typeof(MainViewModel).GetField("inputFocusTask",Private)!.GetValue(model)!;
        var windowA=new object();var windowB=new object();
        try{
            model.Sessions.Add(first);model.Sessions.Add(second);
            model.SetViewerInputActive(windowA,true,first);await Routing().WaitAsync(TimeSpan.FromSeconds(5));
            model.SetViewerInputActive(windowB,true,second);await Routing().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(a.Focus.Last());Assert.True(b.Focus.Last());
            int before=b.Focus.Count;model.SetViewerInputActive(windowA,false,first);await Routing();
            Assert.Equal(before,b.Focus.Count);Assert.Same(second,model.SelectedSession);Assert.True(b.Focus.Last());
            model.SetViewerInputActive(windowB,false,second);await Routing();Assert.False(b.Focus.Last());
        }finally{await model.DisposeAsync();}
    }
    [Fact] public async Task MissingFocusAckRetiresOnlyItsEngineAndKeepsSiblingRoutable(){
        await using var a=await Wire.Open();await using var b=await Wire.Open(blocked:false);
        var first=a.Session('A');var second=b.Session('B');
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-owner-timeout-fixture"),Dispatcher.CurrentDispatcher);
        Task Routing()=>(Task)typeof(MainViewModel).GetField("inputFocusTask",Private)!.GetValue(model)!;
        try{
            model.Sessions.Add(first);model.Sessions.Add(second);model.SelectedSession=first;model.SetViewerInputActive(true);
            await a.First.Task.WaitAsync(TimeSpan.FromSeconds(5));model.SelectedSession=second;
            await Routing().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(second.IsClosed);Assert.Same(second,model.SelectedSession);Assert.True(b.Focus.Last());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>a.Engine.SendInputAsync(new System.Text.Json.Nodes.JsonObject{["t"]="release"}));
            a.Unblock.TrySetResult();Assert.True(b.Focus.Last());
        }finally{a.Unblock.TrySetResult();await model.DisposeAsync();}
    }
}
