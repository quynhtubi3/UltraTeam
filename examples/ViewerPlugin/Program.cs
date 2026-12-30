using ThreeTViewer.Sdk;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var path = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "runtime", "3TViewer.exe");
        Application.Run(new Demo(path, args.Contains("--offline-test")));
    }
}

sealed class Demo : Form
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out BoundsRect rect);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct BoundsRect { public int Left, Top, Right, Bottom; }

    readonly Panel panel = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(233,239,246) };
    readonly FlowLayoutPanel bar = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new(6) };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 30, Text = "Chọn chế độ để bắt đầu." };
    readonly TextBox id = new() { PlaceholderText = "ID đối tác", Width = 120 };
    readonly TextBox pin = new() { PlaceholderText = "PIN", UseSystemPasswordChar = true, MaxLength = 4, Width = 72 };
    readonly ComboBox sessions = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Title", Width = 165 };
    readonly System.Windows.Forms.Timer refresh = new() { Interval = 1000 };
    readonly string path;
    ViewerClient? client;
    bool started, busy, stopping, done;
    string Selected => (sessions.SelectedItem as SessionInfo)?.Id ?? throw new InvalidOperationException("Hãy chọn phiên.");

    public Demo(string exe, bool test)
    {
        path = exe;
        Text = "3TViewer SDK  •  WinForms";
        Size = new(1200,800);
        MinimumSize = new(820,640);
        Controls.AddRange([panel, bar, status]);
        Add("Cửa sổ riêng", () => View(ViewerMode.Separate));
        Add("Toàn bộ", () => View(ViewerMode.Workspace));
        Add("Chỉ Viewer", () => View(ViewerMode.Video));
        bar.Controls.AddRange([id, pin]);
        Add("Kết nối", async () => {
            try { await Client.ConnectAsync(id.Text, pin.Text); }
            finally { pin.Clear(); }
        });
        bar.Controls.Add(sessions);
        Add("Xem", () => Client.SelectAsync(Selected));
        Add("Chat", () => Client.ShowChatAsync(Selected));
        Add("F11", () => Client.ToggleFullscreenAsync(Selected));
        Add("Chụp ảnh", () => Client.CaptureAsync(Selected));
        Add("Ngắt", () => Client.DisconnectAsync(Selected));
        Add("ID của tôi", () => Client.ShowConnectionAsync());
        Add("Cài đặt", () => Client.ShowSettingsAsync());
        refresh.Tick += async (_,_) => {
            if (busy || stopping) return;
            await Run(async () => {
                var state = await Client.GetStateAsync();
                status.Text = $"{state.DeviceId}   •   {state.Status}   •   {state.Sessions.Length} phiên";
                var previous = (sessions.SelectedItem as SessionInfo)?.Id;
                if (!sessions.Items.Cast<SessionInfo>().SequenceEqual(state.Sessions))
                {
                    sessions.DataSource = state.Sessions;
                    if (state.Sessions.FirstOrDefault(s => s.Id == previous) is {} item) sessions.SelectedItem = item;
                }
            });
        };
        FormClosing += async (_,e) => {
            if (done) return;
            e.Cancel = true;
            if (stopping) return;
            stopping = true;
            refresh.Stop();
            bar.Enabled = false;
            while (busy) await Task.Delay(50);
            try { if (client != null) await client.DisposeAsync(); }
            catch (OperationCanceledException) { Environment.ExitCode = 2; }
            done = true;
            BeginInvoke(Close);
        };
        if (test) Shown += async (_,_) => {
            try
            {
                client = await ViewerClient.OpenAsync(path);
                var state = await client.GetStateAsync();
                if (state.Online || state.Sessions.Length != 0) throw new Exception("Unexpected active session.");
                foreach (ViewerMode mode in Enum.GetValues(typeof(ViewerMode)))
                {
                    await client.SetViewAsync(mode, panel.Handle);
                    await Task.Delay(250);
                    await client.GetStateAsync();
                    if (mode == ViewerMode.Workspace)
                    {
                        // GW_HWNDPREV walks higher windows. Only accept our owned desktop.
                        nint window = GetWindow(Handle, 3);
                        while (window != 0 && (GetWindow(window, 4) != Handle || !IsWindowVisible(window))) window = GetWindow(window, 3);
                        if (window == 0 || !IsWindowVisible(window) || !GetWindowRect(window, out var bounds))
                            throw new Exception("Missing owned workspace window.");
                        var expected = panel.PointToScreen(Point.Empty);
                        if (Math.Abs(bounds.Left - expected.X - Math.Max(0,(panel.Width - bounds.Right + bounds.Left)/2)) > 5)
                            throw new Exception("Incorrect workspace position.");
                        panel.Hide();
                        await Task.Delay(250);
                        if (IsWindowVisible(window)) throw new Exception("Workspace exposed with hidden panel.");
                        panel.Show();
                        await Task.Delay(250);
                        if (!IsWindowVisible(window)) throw new Exception("Workspace did not return.");
                    }
                }
                try { await client.SetViewAsync(ViewerMode.Workspace, 0); throw new Exception("Accepted invalid panel."); }
                catch (InvalidOperationException) { }
                try { await client.ConnectAsync("12345678","0000"); throw new Exception("Accepted offline connection."); }
                catch (InvalidOperationException) { }
                await client.DisposeAsync();
                client = null;
                Console.WriteLine("PASS offline plugin lifecycle");
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
            Close();
        };
    }

    ViewerClient Client => client ?? throw new InvalidOperationException("Hãy chọn chế độ.");
    async Task View(ViewerMode mode)
    {
        client ??= await ViewerClient.OpenAsync(path);
        if (started) await client.SetViewAsync(mode, panel.Handle);
        else { await client.StartAsync(mode, panel.Handle); started = true; refresh.Start(); }
    }

    void Add(string text, Func<Task> action)
    {
        var button = new Button { Text = text, AutoSize = true };
        bar.Controls.Add(button);
        button.Click += async (_,_) => await Run(action);
    }

    async Task Run(Func<Task> action)
    {
        if (busy || stopping) return;
        busy = true;
        try { await action(); }
        catch (Exception ex)
        {
            status.Text = ex.Message;
            if (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                refresh.Stop();
                started = false;
                if (client != null) { try { await client.DisposeAsync(); } catch (OperationCanceledException) { } }
                client = null;
                sessions.DataSource = null;
            }
        }
        finally { busy = false; }
    }
}