#if NETFRAMEWORK
using System;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ThreeTView.Win7;

internal static class WorkerTests
{
    // Never contact a peer or enroll. Only the test executable can attach
    // to the three PID-checked local streams during this run.
    sealed class Socket : WebSocket
    {
        readonly Channel<string> replies=Channel.CreateBounded<string>(4);
        string? remaining;
        public override WebSocketState State=>WebSocketState.Open;
        public override string? SubProtocol=>null;
        public override WebSocketCloseStatus? CloseStatus=>null;
        public override string? CloseStatusDescription=>null;
        public override void Abort()=>replies.Writer.TryComplete();
        public override void Dispose()=>Abort();
        public override Task CloseAsync(WebSocketCloseStatus status,string description,CancellationToken token)=>throw new NotSupportedException();
        public override Task CloseOutputAsync(WebSocketCloseStatus status,string description,CancellationToken token)=>throw new NotSupportedException();
        public override Task SendAsync(ArraySegment<byte> data,WebSocketMessageType type,bool end,CancellationToken token)
        {
            if(!end || type!=WebSocketMessageType.Text)throw new InvalidDataException();
            using var request=JsonDocument.Parse(Encoding.UTF8.GetString(data.Array!,data.Offset,data.Count));
            var obj=request.RootElement;
            var kind=obj.GetProperty("type").GetString();
            if(kind!="again" && (obj.GetProperty("token").GetString()!="fixture" || obj.GetProperty("deviceId").GetString()!="dummy"))
                throw new InvalidDataException();
            string result=kind switch{
                "register" when obj.GetProperty("streamRenewal").GetBoolean() && !obj.TryGetProperty("turnTlsProtocol",out _)=>"registered",
                "lease-proof" when obj.GetProperty("nonce").GetString()=="local-only"=>"reply",
                "again"=>"still-open",
                _=>throw new InvalidDataException()
            };
            if(!replies.Writer.TryWrite("{\"type\":\"heartbeat\"}") || !replies.Writer.TryWrite("{\"type\":\""+result+"\"}"))
                throw new InvalidDataException();
            return Task.CompletedTask;
        }
        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> data,CancellationToken token)
        {
            var payload=remaining ?? await replies.Reader.ReadAsync(token);
            int count=Math.Min(5,payload.Length);
            remaining=payload.Length==count ? null : payload.Substring(count);
            Encoding.UTF8.GetBytes(payload,0,count,data.Array!,data.Offset);
            return new WebSocketReceiveResult(count,WebSocketMessageType.Text,remaining==null);
        }
    }
    internal static async Task<int> Run(string binary)
    {
        var name="ThreeTView-"+Guid.NewGuid().ToString("N");
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var self=Process.GetCurrentProcess();
        var info=new ProcessStartInfo(binary,name+" "+self.Id){UseShellExecute=false,CreateNoWindow=true};
        using var child=Process.Start(info);
        var relay=Win7Signaling.Listen(name,child.Id,_=>Task.FromResult<WebSocket>(new Socket()),stop.Token);
        if(!child.WaitForExit(19000))return 90;
        stop.Cancel();
        if(await Task.WhenAny(relay,Task.Delay(3000))!=relay)return 91;
        await relay;
        if(child.ExitCode==0)Console.WriteLine("WIN7_IPC_OK REGISTER PROOF FRAGMENTS HEARTBEAT ISOLATION LIMIT STOP");
        else Console.WriteLine("WIN7_IPC_FAILED "+child.ExitCode);
        return child.ExitCode;
    }
}
#endif
