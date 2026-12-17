using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using ThreeTViewer.Sdk;

namespace ViewerWpf;

public partial class Main : Window
{
    private ViewerMode mode = ViewerMode.Workspace;
    private bool stopping, stopped;
    private readonly string runtime;
    [STAThread]
    public static int MainEntry(string[] args) => new Application().Run(new Main(args));

    public Main(string[] args)
    {
        InitializeComponent();
        runtime = args.Length == 0 ? Path.Combine(AppContext.BaseDirectory, "runtime", "3TViewer.exe") : args[0];
        Remote.ViewFailed += (_,e) => Status.Text = e.Message;
        Closing += async (_,e) =>
        {
            if (stopped) return;
            e.Cancel = true;
            if (stopping) return;
            stopping = true;
            try { await Remote.DisposeAsync(); }
            catch (OperationCanceledException) { MessageBox.Show("3TViewer vẫn đang dừng."); }
            stopped = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        };
    }

    private async Task Run(Func<Task> action)
    {
        try { await action(); Status.Text = mode.ToString(); }
        catch (Exception e) { Status.Text = e.Message; }
    }

    private async void Start(object sender, RoutedEventArgs e) => await Run(() => Remote.StartAsync(runtime, mode));
    private async void Connection(object sender, RoutedEventArgs e)
    {
        if (Remote.Client != null) await Run(() => Remote.Client.ShowConnectionAsync());
    }
    private async void Switch(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var next = mode switch { ViewerMode.Workspace => ViewerMode.Video, ViewerMode.Video => ViewerMode.Separate, _ => ViewerMode.Workspace };
        await Remote.SetModeAsync(next);
        mode = next;
    });
}

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) => ViewerWpf.Main.MainEntry(args);
}