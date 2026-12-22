using System;
using System.IO;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

namespace ThreeTView.Desktop
{
    internal sealed class SupportSession : IDisposable
    {
        private const string PublicKeyHash = "A88042B414292E8A88AC6C222458F97E7E8867FDD405B654EFA6125DA51F76A0";
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly System.Diagnostics.Stopwatch age = new System.Diagnostics.Stopwatch();
        private volatile bool active;
        private volatile string? ticket;
        private sealed record Reply(string? Type, int? Version, string? Token, bool? IsAdmin);
        internal bool IsAdmin { get; private set; }
        internal string? DeskProof()
        {
            var current = ticket;
            if (!Active || current == null) return null;
            using var sha = SHA256.Create();
            return "staff:" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("desk:" + current))).Replace("-", "");
        }
        public string Code { get; private set; } = "";
        public bool Active => active && age.Elapsed < TimeSpan.FromHours(4);

        private static async Task Send(ClientWebSocket ws, object value, CancellationToken token)
        {
            var data = JsonSerializer.SerializeToUtf8Bytes(value);
            try { await ws.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, token).ConfigureAwait(false); }
            finally { Array.Clear(data, 0, data.Length); }
        }

        private static async Task<Reply> Receive(ClientWebSocket ws, CancellationToken token)
        {
            var data = new byte[4096];
            int size = 0;
            while (size < data.Length)
            {
                var part = await ws.ReceiveAsync(new ArraySegment<byte>(data,size,data.Length-size),token).ConfigureAwait(false);
                if (part.MessageType != WebSocketMessageType.Text) break;
                size += part.Count;
                if (part.EndOfMessage) return JsonSerializer.Deserialize<Reply>(data.AsSpan(0,size),JsonSerializerOptions.Web) ?? throw new IOException();
            }
            throw new IOException("Support connection closed.");
        }

        private static async Task<ClientWebSocket> Connect(CancellationToken token)
        {
            var ws = new ClientWebSocket();
            try
            {
                ws.Options.RemoteCertificateValidationCallback = (_,cert,chain,errors) =>
                {
                    if (errors != SslPolicyErrors.None || cert == null) return false;
                    using var sha = SHA256.Create();
                    return BitConverter.ToString(sha.ComputeHash(cert.GetPublicKey())).Replace("-","") == PublicKeyHash;
                };
                await ws.ConnectAsync(new Uri("wss://3tview.ezsoft.vn/ws"),token).ConfigureAwait(false);
                await Send(ws,new {type="support-v1",mode="staff"},token).ConfigureAwait(false);
                var ready = await Receive(ws,token).ConfigureAwait(false);
                if (ready.Type != "support-ready" || ready.Version != 1) throw new IOException();
                return ws;
            }
            catch { ws.Dispose(); throw; }
        }

        public async Task<bool> LoginAsync(string code,string password,CancellationToken token)
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token);
            budget.CancelAfter(20000);
            var ws = await Connect(budget.Token).ConfigureAwait(false);
            try
            {
                await Send(ws,new {type="login",user=code,password},budget.Token).ConfigureAwait(false);
                password = "";
                var result = await Receive(ws,budget.Token).ConfigureAwait(false);
                if (result.Type == "denied") return false;
                if (result.Type == "limited") throw new SupportRateException();
                if (result.Type != "online" || (result.Token)?.Length != 64) throw new IOException();
                budget.Token.ThrowIfCancellationRequested();
                ticket = result.Token;
                IsAdmin = result.IsAdmin == true;
                Code = code;
                age.Start();
                active = true;
                Completion = MonitorAsync(ws,lifetime.Token);
                ws = null;
                return true;
            }
            finally { ws?.Dispose(); }
        }

        private async Task MonitorAsync(ClientWebSocket? ws,CancellationToken token)
        {
            var retry = new System.Diagnostics.Stopwatch();
            try
            {
                while (Active && !token.IsCancellationRequested)
                {
                    try
                    {
                        if (ws == null)
                        {
                            if (retry.Elapsed >= TimeSpan.FromSeconds(95)) break;
                            await Task.Delay(3000,token).ConfigureAwait(false);
                            using var connect = CancellationTokenSource.CreateLinkedTokenSource(token);
                            connect.CancelAfter(10000);
                            ws = await Connect(connect.Token).ConfigureAwait(false);
                            await Send(ws,new {type="resume",token=ticket},connect.Token).ConfigureAwait(false);
                            var reply = await Receive(ws,connect.Token).ConfigureAwait(false);
                            if (reply.Type != "online") break;
                            retry.Reset();
                        }
                        await Task.Delay(15000,token).ConfigureAwait(false);
                        if (!Active) break;
                        using var ping = CancellationTokenSource.CreateLinkedTokenSource(token);
                        ping.CancelAfter(8000);
                        await Send(ws,new {type="ping"},ping.Token).ConfigureAwait(false);
                        if ((await Receive(ws,ping.Token).ConfigureAwait(false)).Type != "pong") break;
                    }
                    catch (Exception ex) when (ex is WebSocketException || ex is IOException || ex is OperationCanceledException ||
                        ex is InvalidOperationException || ex is JsonException)
                    {
                        if (token.IsCancellationRequested) break;
                        ws?.Dispose();
                        ws = null;
                        retry.Start();
                    }
                }
            }
            finally
            {
                active = false;
                ticket = null;
                if (ws != null)
                {
                    try
                    {
                        using var stop = new CancellationTokenSource(1500);
                        if (ws.State == WebSocketState.Open)
                            await Send(ws,new {type="logout"},stop.Token).ConfigureAwait(false);
                    }
                    catch (Exception e) when (e is OperationCanceledException || e is WebSocketException || e is InvalidOperationException || e is IOException) { }
                    finally { ws.Dispose(); }
                }
            }
        }

        internal Task Completion {get;private set;}=Task.CompletedTask;
        public void Dispose()
        {
            active = false;
            lifetime.Cancel();
            Code = "";
        }
    }

    internal sealed class SupportRateException : Exception { }
}