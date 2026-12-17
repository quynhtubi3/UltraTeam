using System.Reflection;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class InputStartupIsolationTests {
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private static bool Stopping(NativeEngine engine)=>(bool)typeof(NativeEngine).GetField("stopping",Private)!.GetValue(engine)!;
    [Fact] public async Task ViewerReleaseBeforeStartupDoesNotAbortItsEngine(){
        var session=new RemoteSession("fixture","fixture",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
        var engine=new NativeEngine();typeof(RemoteSession).GetField("engine",Private)!.SetValue(session,engine);
        try{session.ReleaseInput();Assert.False(Stopping(engine));Assert.False(session.IsClosed);}
        finally{await session.CloseAsync();}
        // No pipe/process/approval exists and no actual input is injected.
    }
    [Fact] public async Task MainWindowReleaseNeverTargetsTheIncomingHostWorker(){
        var model=new MainViewModel("unused-input-startup-fixture",Dispatcher.CurrentDispatcher);
        var host=new NativeEngine();typeof(MainViewModel).GetField("engine",Private)!.SetValue(model,host);
        try{model.ReleaseInput();Assert.False(Stopping(host));}
        finally{await model.DisposeAsync();}
        // The model is never initialized: no network, capture or SendInput.
    }
}
