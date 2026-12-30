using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ThreeTViewer.Sdk;

public sealed class ViewerClient : IAsyncDisposable
{
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);

    private readonly NamedPipeServerStream pipe;
    private readonly Process runtime;
    private readonly SemaphoreSlim gate = new(1,1);
    private int disposed;

    private ViewerClient(NamedPipeServerStream pipe, Process runtime)
        => (this.pipe, this.runtime) = (pipe, runtime);

    public static async Task<ViewerClient> OpenAsync(string executable, CancellationToken cancellation = default)
    {
        var path = Path.GetFullPath(executable);
        var id = Guid.NewGuid().ToString("N");
        var pipe = new NamedPipeServerStream(Wire.Prefix + id, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        Process? runtime = null;
        try
        {
            runtime = Process.Start(new ProcessStartInfo(path) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)!,
                ArgumentList = { "--sdk-v1", id, Environment.ProcessId.ToString() }
            }) ?? throw new IOException("Cannot launch 3TViewer.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var ready = pipe.WaitForConnectionAsync(timeout.Token);
            if (await Task.WhenAny(ready, runtime.WaitForExitAsync(timeout.Token)).ConfigureAwait(false) != ready)
            {
                timeout.Token.ThrowIfCancellationRequested();
                throw new IOException("Runtime exited before handshake. Check version and profile lock.");
            }
            await ready.ConfigureAwait(false);
            timeout.Cancel();
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid) || pid != runtime.Id)
                throw new UnauthorizedAccessException();
            var client = new ViewerClient(pipe, runtime);
            await client.GetStateAsync().WaitAsync(cancellation).ConfigureAwait(false);
            return client;
        }
        catch { pipe.Dispose(); runtime?.Dispose(); throw; }
    }

    public Task<ViewerState> StartAsync(ViewerMode mode, nint panel = 0)
        => Call(new() { Action = "start", Mode = mode, Handle = panel });
    public Task<ViewerState> GetStateAsync() => Call(new() { Action = "state" });
    public Task<ViewerState> SetViewAsync(ViewerMode mode, nint panel = 0)
        => Call(new() { Action = "view", Mode = mode, Handle = panel });
    public Task<ViewerState> ShowConnectionAsync() => Call(new() { Action = "main" });
    public Task<ViewerState> ShowSettingsAsync() => Call(new() { Action = "settings" });
    public Task<ViewerState> ConnectAsync(string partnerId, string pin)
        => Call(new() { Action = "connect", Id = partnerId, Pin = pin });
    public Task<ViewerState> SelectAsync(string sessionId) => Call(new() { Action = "select", Id = sessionId });
    public Task<ViewerState> ToggleFullscreenAsync(string sessionId) => Call(new() { Action = "fullscreen", Id = sessionId });
    public Task<ViewerState> CaptureAsync(string sessionId) => Call(new() { Action = "capture", Id = sessionId });
    public Task<ViewerState> ShowChatAsync(string sessionId) => Call(new() { Action = "chat", Id = sessionId });
    public Task<ViewerState> DisconnectAsync(string sessionId) => Call(new() { Action = "disconnect", Id = sessionId });
    public Task<ViewerState> DisconnectAllAsync() => Call(new() { Action = "stop" });

    private async Task<ViewerState> Call(Request request)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed != 0) throw new ObjectDisposedException(nameof(ViewerClient));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            Response reply;
            try
            {
                await Wire.Send(pipe, request, timeout.Token).ConfigureAwait(false);
                reply = await Wire.Receive<Response>(pipe, timeout.Token).ConfigureAwait(false);
            }
            catch { pipe.Dispose(); throw; } // Never retry a partially delivered command.
            return reply.State ?? throw new InvalidOperationException(reply.Error);
        }
        finally { gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        pipe.Dispose(); // EOF invokes the ordinary desktop shutdown path.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await runtime.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        finally { runtime.Dispose(); }
    }
}