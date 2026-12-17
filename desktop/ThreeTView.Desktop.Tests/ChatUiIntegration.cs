using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;

internal static class ChatUiIntegration {
    // Called on the existing STA fixture, so no second Application is created.
    // Only ChatWindow is automated: there is no IncomingWindow approval, desktop
    // capture, NativeEngine authorization or SendInput in this test.
    public static void Run(bool docked=false){
        var dispatcher=Dispatcher.CurrentDispatcher;
        var previous=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try{
            var frame=new DispatcherFrame();var operation=RunAsync(dispatcher,docked);
            _=operation.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.Default);
            Dispatcher.PushFrame(frame);operation.GetAwaiter().GetResult();
        }finally{SynchronizationContext.SetSynchronizationContext(previous);}
    }
    private static async Task RunAsync(Dispatcher dispatcher,bool docked){
        var root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"AGENTS.md")))root=root.Parent;
        Assert.NotNull(root);
        var binary=Path.Combine(root!.FullName,"build","network","bin","Release","3TView.ChatTests.exe");
        Assert.True(File.Exists(binary),"Build native Release before the desktop chat integration test.");
        var start=new ProcessStartInfo(binary){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8};
        start.ArgumentList.Add("--stdio-fixture");
        using var process=Process.Start(start)??throw new IOException("Cannot start native chat fixture.");
        process.ErrorDataReceived+=(_,_)=>{};process.BeginErrorReadLine();
        Task Send(string side,string text)=>process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new{side,text}));
        var left=new ChatViewModel(text=>Send("left",text));var right=new ChatViewModel(text=>Send("right",text));
        MainViewModel? shellA=null,shellB=null;
        Window a,b;
        if(docked){
            shellA=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-dock-left"),dispatcher);
            shellB=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-dock-right"),dispatcher);
            var dockA=new SharingWindow(shellA);var dockB=new SharingWindow(shellB);
            ((ChatPanel)dockA.FindName("EmbeddedChat")).DataContext=left;
            ((ChatPanel)dockB.FindName("EmbeddedChat")).DataContext=right;
            a=dockA;b=dockB;
        }else{
            a=new ChatWindow(left){Title="3TView — Chat UI fixture A",Left=30,Top=40};
            b=new ChatWindow(right){Title="3TView — Chat UI fixture B",Left=500,Top=40};
        }
        var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int rejected=0;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        async Task Read(){
            while(await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line){
                using var document=JsonDocument.Parse(line);var value=document.RootElement.Clone();
                await dispatcher.InvokeAsync(()=>{
                    var type=value.GetProperty("type").GetString();
                    if(type=="ready"){left.SetReady(true);right.SetReady(true);ready.TrySetResult();}
                    else if(type=="closed"){left.SetReady(false);right.SetReady(false);closed.TrySetResult();}
                    else{
                        var model=value.GetProperty("side").GetString()=="left"?left:right;
                        if(type=="rejected"){++rejected;model.Rejected();}
                        else model.Add(type=="sent",value.GetProperty("text").GetString()!);
                    }
                });
            }
        }
        Task reading=Task.CompletedTask;
        async Task Until(Func<bool> condition){while(!condition()){timeout.Token.ThrowIfCancellationRequested();if(reading.IsFaulted)await reading;await Task.Delay(10,timeout.Token);}}
        static T Find<T>(DependencyObject parent,string id) where T:DependencyObject {
            foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()){
                if(child is T match&&AutomationProperties.GetAutomationId(match)==id)return match;
                try{return Find<T>(child,id);}catch(KeyNotFoundException){}
            }
            throw new KeyNotFoundException(id);
        }
        try{
            a.Show();b.Show();
            if(docked){((SharingWindow)a).ExpandChat();((SharingWindow)b).ExpandChat();}
            await dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            var inputA=Find<TextBox>(a,"ChatDraft");var inputB=Find<TextBox>(b,"ChatDraft");
            var sendA=Find<Button>(a,"SendChat");var sendB=Find<Button>(b,"SendChat");
            Assert.False(inputA.IsEnabled);Assert.False(sendA.IsEnabled);
            reading=Read();
            await ready.Task.WaitAsync(timeout.Token);
            await dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            const string first="Xin chào Việt Nam 👋 — gửi từ cửa sổ A";
            inputA.Text=first;
            await dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Assert.Equal(first,left.Draft);Assert.True(sendA.IsEnabled);
            var invoke=(IInvokeProvider)new ButtonAutomationPeer(sendA).GetPattern(PatternInterface.Invoke)!;
            invoke.Invoke();
            await Until(()=>left.Messages.Count==1&&right.Messages.Count==1);
            Assert.Equal(first,right.Messages[0].Text);Assert.Equal(first,left.Messages[0].Text);Assert.Empty(left.Draft);
            Assert.True(left.Messages[0].IsLocal);Assert.False(right.Messages[0].IsLocal);
            const string reply="Máy B đã nhận — tiếng Việt và emoji ✅";
            inputB.Text=reply;
            await dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            inputB.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(b)!,Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
            await Until(()=>left.Messages.Count==2&&right.Messages.Count==2);
            Assert.Equal(reply,left.Messages[1].Text);Assert.Empty(right.Draft);
            Assert.False(left.Messages[1].IsLocal);Assert.True(right.Messages[1].IsLocal);
            const string escaped="Dòng 1\nDòng 2: \"trích dẫn\" \\ <b>vẫn là văn bản</b>";
            inputA.Text=escaped;await dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);invoke.Invoke();
            await Until(()=>left.Messages.Count==3&&right.Messages.Count==3);Assert.Equal(escaped,right.Messages[2].Text);
            inputA.Text=new string('ệ',683); // Character limit alone is insufficient.
            await dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Assert.False(sendA.IsEnabled);Assert.Equal(3,right.Messages.Count);
            await Send("left",new string('x',2049));await Until(()=>rejected==1);
            Assert.Equal(3,left.Messages.Count);Assert.Equal(3,right.Messages.Count);
            inputA.Text="bản nháp chưa gửi";
            await process.StandardInput.WriteLineAsync("{\"type\":\"disconnect\"}");await closed.Task.WaitAsync(timeout.Token);
            Assert.False(left.Ready);Assert.False(right.Ready);Assert.Empty(left.Messages);Assert.Empty(right.Messages);Assert.Empty(left.Draft);
            await Send("left","must not pass after disconnect");await Until(()=>rejected==2);
            Assert.Empty(right.Messages);Assert.False(right.Send.CanExecute(null));
            process.StandardInput.Close();await process.WaitForExitAsync(timeout.Token);await reading;
            Assert.Equal(0,process.ExitCode);
        }finally{
            left.SetReady(false);right.SetReady(false);
            if(a is SharingWindow dockA)dockA.CloseFromEngine();else a.Close();
            if(b is SharingWindow dockB)dockB.CloseFromEngine();else b.Close();
            if(shellA is not null)await shellA.DisposeAsync();if(shellB is not null)await shellB.DisposeAsync();
            if(!process.HasExited){process.StandardInput.Close();using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(3));try{await process.WaitForExitAsync(cleanup.Token);}catch(OperationCanceledException){if(!process.HasExited){process.Kill();await process.WaitForExitAsync();}}}
            timeout.Cancel();try{await reading;}catch(OperationCanceledException){}
        }
    }
}
