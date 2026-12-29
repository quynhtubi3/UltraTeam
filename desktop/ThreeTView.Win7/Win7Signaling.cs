using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using ThreeTView.Desktop.Services;

namespace ThreeTView.Win7;

// One owner and one validated child per pipe name. No TCP listener, no
// credentials in command lines, and no session data on the desktop UI pipe.
internal static class Win7Signaling
{
    const int Limit=65536, Slots=3;
    internal static Task Start(string name,int pid,JsonObject config,CancellationToken stop)
    {
        if(config.ContainsKey("trustedRootFile"))throw new InvalidDataException("Private root not supported");
        var profile=new ServiceProfile(config["url"]!.GetValue<string>(),config["certificateSha256"]!.GetValue<string>(),
            CertificatePins:config["certificatePins"]?.AsArray().Select(pin=>pin!.GetValue<string>()).ToArray());
        profile.Validate();
        return Listen(name,pid,async token=>{
            using var client=new EnrollmentClient(profile);
            return await client.OpenSignalingAsync(token).ConfigureAwait(false);
        },stop);
    }

    internal static Task Listen(string name,int pid,Func<CancellationToken,Task<WebSocket>> connect,CancellationToken stop)
    {
        var tasks=new Task[Slots];
        for(int i=0;i<Slots;i++)tasks[i]=Slot();
        return Task.WhenAll(tasks);

        async Task Slot()
        {
            while(!stop.IsCancellationRequested)
            {
                try
                {
                    using var pipe=Win7Platform.CreateLocalPipe(name+"-wss",Limit+4,Slots);
                    using var teardown=stop.Register(pipe.Dispose);
                    await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    PipeProtocol.VerifyClient(pipe,pid);
                    using var socket=await connect(stop).ConfigureAwait(false);
                    await Forward(pipe,socket,stop).ConfigureAwait(false);
                }
                catch(Exception) when(stop.IsCancellationRequested){return;}
                catch(Exception ex) when(ex is not OutOfMemoryException)
                {
                    // Closing only this stream lets the native recovery loop
                    // classify the loss and reauthenticate within its lease.
                    await Task.Delay(60).ConfigureAwait(false);
                }
            }
        }
    }

    internal static async Task Forward(Stream pipe,WebSocket socket,CancellationToken stop)
    {
        if(socket.State!=WebSocketState.Open)throw new IOException("WSS is not ready");
        using var life=CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var abort=life.Token.Register(socket.Abort);
        using var cancelReads=life.Token.Register(pipe.Dispose);
        // The child cannot register until TLS, pin and WebSocket upgrade all succeeded.
        var marker=BitConverter.GetBytes(0x374B534F);
        await pipe.WriteAsync(marker,0,4,life.Token).ConfigureAwait(false);
        var send=ToSocket(pipe,socket,life.Token);
        var receive=ToChild(pipe,socket,life.Token);
        await Task.WhenAny(send,receive).ConfigureAwait(false);
        life.Cancel();
        await Task.WhenAll(send,receive).ConfigureAwait(false);
    }

    static async Task Read(Stream pipe,byte[] data,int count,CancellationToken token)
    {
        for(int at=0;at<count;)
        {
            int n=await pipe.ReadAsync(data,at,count-at,token).ConfigureAwait(false);
            if(n==0)throw new EndOfStreamException();
            at+=n;
        }
    }

    static async Task ToSocket(Stream pipe,WebSocket socket,CancellationToken token)
    {
        var data=new byte[Limit];
        try{
            while(!token.IsCancellationRequested){
                await Read(pipe,data,4,token).ConfigureAwait(false);
                int size=BinaryPrimitives.ReadInt32LittleEndian(data);
                if(size is <=0 or >Limit)throw new InvalidDataException("WSS length");
                await Read(pipe,data,size,token).ConfigureAwait(false);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(5000);
                using var timed=deadline.Token.Register(socket.Abort);
                await socket.SendAsync(new ArraySegment<byte>(data,0,size),WebSocketMessageType.Text,true,deadline.Token).ConfigureAwait(false);
            }
        }finally{Array.Clear(data,0,data.Length);}
    }
    static async Task ToChild(Stream pipe,WebSocket socket,CancellationToken token)
    {
        var data=new byte[Limit+4];
        try{
            while(!token.IsCancellationRequested){
                int used=0,parts=0;
                while(true){
                    if(used>=Limit || ++parts>128)throw new InvalidDataException("WSS fragment limit");
                    var part=await socket.ReceiveAsync(new ArraySegment<byte>(data,4+used,Limit-used),token).ConfigureAwait(false);
                    if(part.MessageType==WebSocketMessageType.Close)return;
                    if(part.MessageType!=WebSocketMessageType.Text)throw new InvalidDataException("WSS type");
                    used+=part.Count;
                    if(part.EndOfMessage)break;
                }
                if(used==0)throw new InvalidDataException("Empty WSS frame");
                BinaryPrimitives.WriteInt32LittleEndian(data,used);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(5000);
                using var timed=deadline.Token.Register(pipe.Dispose);
                await pipe.WriteAsync(data,0,4+used,deadline.Token).ConfigureAwait(false);
            }
        }finally{Array.Clear(data,0,data.Length);}
    }
}
