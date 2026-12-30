using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using ThreeTViewer.Sdk;

namespace ThreeTView.Desktop;

public partial class App
{
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);

    // A 32-bit viewer cannot enumerate the modules of a 64-bit SDK host.
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder path, ref int length);

    private static string HostExecutable(Process parent)
    {
        int size = 32768;
        var path = new StringBuilder(size);
        if (!QueryFullProcessImageName(parent.SafeHandle, 0, path, ref size) || size == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return path.ToString();
    }

    private async Task RunPluginAsync(string[] args)
    {
        MainWindow? shell = null;
        try
        {
            if (args.Length != 3 || !Guid.TryParseExact(args[1], "N", out _) ||
                !int.TryParse(args[2], out int pid)) return;
            using var pipe = new NamedPipeClientStream(".", Wire.Prefix + args[1],
                PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(10000);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != pid) return;
            using var parent = Process.GetProcessById(pid);
            var exe = HostExecutable(parent);
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(exe.ToUpperInvariant())))[..24];
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "3TViewer.SDK", key);
            instance = new Mutex(true, InstanceName(root), out bool free);
            if (!free) return;
            settingsRoot = root;
            UiLanguage.Load(root);
            Theme(ReadTheme(root), false);
            shell = new MainWindow(root, false);
            MainWindow = shell;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            shell.Closed += (_,_) => pipe.Dispose();
            using var placement = new PanelPlacement(shell, pid);
            while (!parent.HasExited)
            {
                var request = await Wire.Receive<Request>(pipe, CancellationToken.None);
                Response response;
                try { response = shell.DispatchPlugin(request, placement); }
                catch (InvalidOperationException) { response = new("Action unavailable.", null); }
                await Wire.Send(pipe, response, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
            or ArgumentException or InvalidOperationException or System.Text.Json.JsonException
            or System.ComponentModel.Win32Exception or OperationCanceledException) { }
        finally
        {
            if (shell == null) Shutdown(1);
            else if (!Dispatcher.HasShutdownStarted && !shell.PluginClosing) shell.Close();
        }
    }
}

public partial class MainWindow
{
    private sealed class SessionKey { public readonly string Id = Guid.NewGuid().ToString("N"); }
    private readonly ConditionalWeakTable<RemoteSession, SessionKey> keys = new();
    private string KeyFor(RemoteSession session) => keys.GetValue(session, _ => new()).Id;
    private bool started;
    internal bool PluginClosing => closing || allowClose;
    internal ViewerWindow? PanelViewer => viewers?.Windows.FirstOrDefault(w =>
        model.SelectedSession != null && w.WindowSessions.Contains(model.SelectedSession)) ?? viewers?.Windows.FirstOrDefault();

    internal Response DispatchPlugin(Request request, PanelPlacement placement)
    {
        if (PluginClosing) return new("Closing.", null);
        var session = model.Sessions.FirstOrDefault(s => KeyFor(s) == request.Id);
        switch (request.Action)
        {
            case "start":
            case "view":
                if (request.Action == "start" && started) return new("Already started.", null);
                if (!placement.Bind(request.Mode, (nint)request.Handle)) return new("Invalid panel.", null);
                if (request.Action == "start")
                {
                    started = true;
                    _ = model.InitializeAsync(false);
                }
                break;
            case "state": break;
            case "main": placement.ShowMain(); break;
            case "settings" when started:
                Dispatcher.BeginInvoke(new Action(() => { if (!closing) model.OpenSettings?.Invoke(); }));
                break;
            case "connect" when started && model.Connect.CanExecute(null):
                if (request.Id is not {Length: >0 and <= 32} id || request.Pin is not {Length:4} pin ||
                    !EnrollmentClient.NumericPassword(pin) ||
                    !(EnrollmentClient.NumericId(MainViewModel.NormalizeId(id)) ||
                    (id.Length == 24 && id.All(Uri.IsHexDigit)))) return new("Invalid credentials.", null);
                model.RemoteId = MainViewModel.NormalizeId(id);
                RemoteSecret.Text = pin;
                model.RemotePassword = pin;
                model.Connect.Execute(null);
                break;
            case "disconnect" when session != null: session.Disconnect.Execute(null); break;
            case "select" when session != null:
            case "fullscreen" when session != null:
            case "capture" when session is { Presenting:true }:
            case "chat" when session != null:
                viewers!.Focus(session);
                var viewer = viewers.Windows.FirstOrDefault(w => w.WindowSessions.Contains(session));
                if (viewer == null) return new("Viewer unavailable.", null);
                if (request.Action == "chat") viewer.OpenSessionPanel();
                if (request.Action == "fullscreen") viewer.TogglePluginFullscreen();
                if (request.Action == "capture") viewer.CapturePluginFrame();
                break;
            case "stop" when started:
                _ = model.CloseRemoteSessionsAsync();
                if (model.Disconnect.CanExecute(null)) model.Disconnect.Execute(null);
                break;
            default: return new("Unknown session or action unavailable.", null);
        }
        return new(null, new(model.DeviceId, model.Status, model.ServerConnected,
            model.Connect.CanExecute(null), model.IsActive || model.HasAdditionalHostSessions,
            model.IsPending || model.HostParticipants.Any(p => p.IsPending),
            model.Sessions.Select(s => new SessionInfo(KeyFor(s), s.TargetId, s.Title, s.Presenting, s.IsEnded)).ToArray()));
    }

    internal void ReleasePluginInput() => model.ReleaseInput();
}

// Keep the engine's surface attached to its original top-level WPF window.
// The host panel supplies physical bounds, never a new parent for a live surface.
internal sealed class PanelPlacement : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Origin { public int X, Y; }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint h, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint h, ref Origin p);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h, uint flag);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
    private readonly MainWindow main;
    private readonly int pid;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private nint panel;
    private ViewerMode mode;
    private Window? attached;
    private bool hidden;

    internal PanelPlacement(MainWindow main, int pid)
    {
        this.main = main;
        this.pid = pid;
        timer.Tick += Tick;
    }

    private bool Owned(nint handle) => handle != 0 && GetWindowThreadProcessId(handle, out var owner) != 0 && owner == pid;

    internal bool Bind(ViewerMode next, nint handle)
    {
        if (!Enum.IsDefined(next) || (next != ViewerMode.Separate && (!Owned(handle) || !Owned(GetAncestor(handle,2)))))
            return false;
        Detach();
        panel = handle;
        mode = next;
        if (next == ViewerMode.Separate) { timer.Stop(); ShowMain(); return true; }
        if (next == ViewerMode.Video)
        {
            if (!main.IsLoaded) { main.ShowActivated = false; main.Show(); main.ShowActivated = true; }
            main.Hide();
        }
        timer.Start();
        Tick(null, EventArgs.Empty);
        return true;
    }

    internal void ShowMain()
    {
        main.Show();
        main.WindowState = WindowState.Normal;
        main.Activate();
    }

    private void Detach()
    {
        if (attached is { IsLoaded:true } window)
        {
            if (window is ViewerWindow viewer) viewer.SetVideoOnly(false);
            new WindowInteropHelper(window).Owner = IntPtr.Zero;
            if (hidden) window.Show();
        }
        attached = null;
        hidden = false;
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (main.PluginClosing) { timer.Stop(); return; }
        Window? target = main.PanelViewer;
        if (target == null && mode == ViewerMode.Workspace) target = main;
        if (attached != target)
        {
            Detach();
            if (target == null) return;
            attached = target;
            if (target is ViewerWindow viewer) viewer.SetVideoOnly(mode == ViewerMode.Video);
            if (target != main && mode == ViewerMode.Workspace) main.Hide();
            if (target == main && !main.IsVisible) ShowMain();
        }
        if (target == null || target is ViewerWindow { PluginFullscreen:true }) return;
        var origin = new Origin();
        var root = GetAncestor(panel,2);
        if (!Owned(panel) || !Owned(root) || !IsWindowVisible(panel) || IsIconic(root) ||
            !GetClientRect(panel, out var area) || area.Right < 1 || area.Bottom < 1 || !ClientToScreen(panel, ref origin))
        {
            if (target.IsVisible) { main.ReleasePluginInput(); target.Hide(); hidden = true; }
            return;
        }
        var helper = new WindowInteropHelper(target);
        if (helper.Owner != root) helper.Owner = root;
        if (hidden) { target.ShowActivated = false; target.Show(); target.ShowActivated = true; hidden = false; }
        if (target.WindowState != WindowState.Normal || !GetWindowRect(helper.Handle, out var current)) return;
        int w = area.Right, h = area.Bottom;
        if (target == main)
        {
            w = current.Right - current.Left;
            h = current.Bottom - current.Top;
            origin.X += Math.Max(0, (area.Right - w)/2);
            origin.Y += Math.Max(0, (area.Bottom - h)/2);
        }
        if (current.Left != origin.X || current.Top != origin.Y || current.Right != origin.X+w || current.Bottom != origin.Y+h)
            SetWindowPos(helper.Handle, 0, origin.X, origin.Y, w, h, 0x14);
    }

    public void Dispose() => timer.Stop();
}