using System;
using System.Threading.Tasks;
using System.Windows.Forms.Integration;
using ThreeTViewer.Sdk;

namespace ThreeTViewer.Wpf;

public sealed class ViewerPanel : WindowsFormsHost, IAsyncDisposable
{
    private readonly System.Windows.Forms.Panel panel = new();
    private readonly System.Threading.SemaphoreSlim gate = new(1,1);
    private ViewerMode mode;
    private bool disposed;
    public ViewerClient? Client { get; private set; }
    public event EventHandler<Exception>? ViewFailed;

    public ViewerPanel()
    {
        Child = panel;
        Loaded += Restore;
        panel.HandleCreated += Restore;
    }

    private async void Restore(object? sender, EventArgs args)
    {
        if (disposed || !IsLoaded || Client == null || mode == ViewerMode.Separate) return;
        await gate.WaitAsync();
        try
        {
            if (!disposed && IsLoaded && panel.IsHandleCreated && Client != null && mode != ViewerMode.Separate)
                await Client.SetViewAsync(mode, panel.Handle);
        }
        catch (Exception ex) { ViewFailed?.Invoke(this, ex); }
        finally { gate.Release(); }
    }

    public async Task StartAsync(string executable, ViewerMode initialMode = ViewerMode.Workspace)
    {
        VerifyAccess();
        await gate.WaitAsync();
        try
        {
            if (disposed) throw new ObjectDisposedException(nameof(ViewerPanel));
            if (!IsLoaded || Client != null) throw new InvalidOperationException("Load the panel once before starting.");
            var client = await ViewerClient.OpenAsync(executable);
            try
            {
                await client.StartAsync(initialMode, panel.Handle);
                Client = client;
                mode = initialMode;
            }
            catch { await client.DisposeAsync(); throw; }
        }
        finally { gate.Release(); }
    }

    public async Task SetModeAsync(ViewerMode next)
    {
        VerifyAccess();
        await gate.WaitAsync();
        try
        {
            if (disposed) throw new ObjectDisposedException(nameof(ViewerPanel));
            if (Client == null || !IsLoaded) throw new InvalidOperationException("Panel not ready.");
            await Client.SetViewAsync(next, panel.Handle);
            mode = next;
        }
        finally { gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        VerifyAccess();
        await gate.WaitAsync();
        try
        {
            if (disposed) return;
            disposed = true;
            Loaded -= Restore;
            panel.HandleCreated -= Restore;
            if (Client != null) await Client.DisposeAsync();
        }
        finally { Client = null; Dispose(); gate.Release(); }
    }
}