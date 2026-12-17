using System.IO;
using System.Reflection;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class RemoteSessionLifetimeTests {
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    [Fact] public async Task InterruptedTabKeepsHistoryThroughReauthorizationOnly(){
        var session=new RemoteSession("12345678","fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var engine=new NativeEngine();
        typeof(RemoteSession).GetField("engine",Private)!.SetValue(session,engine);
        var handler=typeof(RemoteSession).GetMethod("OnEngineEvent",Private)!;
        void Emit(object message)=>handler.Invoke(session,[engine,System.Text.Json.JsonSerializer.SerializeToElement(message)]);
        try{
            Emit(new{type="chat-state",ready=true,chatEpoch=1});
            session.Chat.Add(false,"before");
            Emit(new{type="interruption",source="relay-peer-silent"});
            foreach(var state in new[]{"Suspended","Backoff","Connecting","Authenticating","Negotiating","Streaming"}){
                Emit(new{type="state",state});
                Assert.False(session.Chat.Ready);
                Assert.Single(session.Chat.History);
            }
            Emit(new{type="chat-state",ready=true,chatEpoch=2});
            Assert.True(session.Chat.Ready);
            session.Chat.Add(false,"after");
            Assert.Equal(2,session.Chat.History.Count);
            Emit(new{type="state",state="Terminated"});
            Assert.Empty(session.Chat.History);
        }finally{await session.CloseAsync();}
    }
    [Fact] public async Task FocusFailureStillDisposesEngineAndRemovesOnlyOnce(){
        var removals=0;var session=new RemoteSession("12345678","fixture",Dispatcher.CurrentDispatcher,_=>{removals++;return Task.CompletedTask;},CancellationToken.None);
        var engine=new NativeEngine();
        typeof(RemoteSession).GetField("engine",Private)!.SetValue(session,engine);
        typeof(RemoteSession).GetField("focusWrite",Private)!.SetValue(session,Task.FromException(new IOException("fixture focus fault")));
        await Assert.ThrowsAsync<IOException>(()=>session.CloseAsync());
        Assert.Equal(1,(int)typeof(NativeEngine).GetField("disposed",Private)!.GetValue(engine)!);
        Assert.Null(typeof(RemoteSession).GetField("engine",Private)!.GetValue(session));
        Assert.Equal(1,removals);Assert.True(session.IsClosed);
    }
    [Fact] public async Task ReentrantCloseSharesOneCompletionAndOneRemoval(){
        int removals=0;Task? reentered=null;
        var session=new RemoteSession("12345678","fixture",Dispatcher.CurrentDispatcher,s=>{if(++removals==1)reentered=s.CloseAsync();return Task.CompletedTask;},CancellationToken.None);
        var closing=session.CloseAsync();await closing;
        Assert.Equal(1,removals);Assert.Same(closing,reentered);Assert.Same(closing,session.CloseAsync());
    }
    [Fact] public async Task EngineReadFailureStillRemovesActiveDiagnosticsAndDisposes(){
        var engine=new NativeEngine();var path=Path.Combine(Path.GetTempPath(),"unused-active-diagnostic-"+Guid.NewGuid().ToString("N"));
        var active=(System.Collections.Concurrent.ConcurrentDictionary<string,byte>)typeof(NativeEngine).GetField("activeDiagnostics",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        active.TryAdd(path,0);
        typeof(NativeEngine).GetField("mediaDirectory",Private)!.SetValue(engine,path);
        typeof(NativeEngine).GetField("reading",Private)!.SetValue(engine,Task.FromException(new IOException("fixture read fault")));
        try{await Assert.ThrowsAsync<IOException>(()=>engine.DisposeAsync().AsTask());Assert.False(active.ContainsKey(path));Assert.Equal(1,(int)typeof(NativeEngine).GetField("disposed",Private)!.GetValue(engine)!);}
        finally{active.TryRemove(path,out _);}
    }
}
