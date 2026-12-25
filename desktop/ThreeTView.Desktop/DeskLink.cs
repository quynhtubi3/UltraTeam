using System.IO;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using ThreeTView.Support;

namespace ThreeTView.Desktop;

internal sealed class DeskLink : IDisposable
{
    private ClientWebSocket? socket;
    private string proof="";
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    internal const string Pin="A88042B414292E8A88AC6C222458F97E7E8867FDD405B654EFA6125DA51F76A0";
    public string? Leaf {get;private set;}
    public void SetProof(string value)
    {
        if(value==proof)return;
        Dispose();
        proof=value;
    }
    public async Task<DeskView> Call(DeskCommand request,CancellationToken stop)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(12000);
        var ct=timeout.Token;
        try
        {
            if(socket?.State!=WebSocketState.Open)
            {
                socket?.Dispose();
                var next=new ClientWebSocket();
                socket=next;
                next.Options.RemoteCertificateValidationCallback=(_,cert,_,errors)=>{
                    if(errors!=SslPolicyErrors.None || cert==null ||
                        Convert.ToHexString(SHA256.HashData(cert.GetPublicKey()))!=Pin)return false;
                    Leaf=Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));
                    return true;
                };
                await next.ConnectAsync(new Uri("wss://3tview.ezsoft.vn/ws"),ct);
                await Write(next,new {type="support-v1",mode="desk"},ct);
                await Write(next,new {proof},ct);
            }
            await Write(socket,request,ct);
            using var data=new MemoryStream();
            var bytes=new byte[8192];
            while(true)
            {
                var result=await socket.ReceiveAsync(bytes.AsMemory(),ct);
                if(result.MessageType!=WebSocketMessageType.Text || data.Length+result.Count>8*1024*1024)throw new IOException();
                data.Write(bytes,0,result.Count);
                if(result.EndOfMessage)break;
            }
            return JsonSerializer.Deserialize<DeskView>(data.ToArray(),Json)??throw new InvalidDataException();
        }
        catch { Dispose(); throw; }
    }
    internal static ValueTask Write(ClientWebSocket ws,object data,CancellationToken token)=>
        ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(data,Json).AsMemory(),WebSocketMessageType.Text,true,token);
    public void Dispose(){socket?.Dispose();socket=null;}
}
