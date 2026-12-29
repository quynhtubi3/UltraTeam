using System.IO;
using System.Net.WebSockets;
using System.Threading.Channels;

namespace ThreeTView.Desktop;

internal sealed class CallWire(ClientWebSocket socket,Action? pulse=null,Action? paired=null)
{
    long audioGeneration;
    internal void FlushAudio()=>Interlocked.Increment(ref audioGeneration);
    readonly Channel<(byte[] Data,long Generation,long Deadline)> outbound=
        Channel.CreateBounded<(byte[],long,long)>(24);
    public void Send(byte kind,byte op,Guid id,ReadOnlySpan<byte> content=default){
        // Reserve room for stop, pairing and heartbeat traffic during a media burst.
        if(op==4&&outbound.Reader.Count>=18)return;
        byte[] data=[kind,op,..id.ToByteArray(),..content];
        var deadline=kind==1&&op==4?Environment.TickCount64+80:long.MaxValue;
        if(!outbound.Writer.TryWrite((data,Interlocked.Read(ref audioGeneration),deadline))&&op!=4)socket.Abort();
    }
    public async Task Run(Func<byte,byte,Guid,byte[],Task> receive,CancellationToken token){
        using var life=CancellationTokenSource.CreateLinkedTokenSource(token);
        var ct=life.Token;
        async Task Write(){
            await foreach(var (packet,generation,deadline) in outbound.Reader.ReadAllAsync(ct).ConfigureAwait(false)){
                if(packet[0]==1&&packet[1]==4&&
                   (generation!=Interlocked.Read(ref audioGeneration)||Environment.TickCount64>=deadline))continue;
                await socket.SendAsync(packet.AsMemory(),WebSocketMessageType.Binary,true,ct).ConfigureAwait(false);
            }
        }
        async Task Read(){
            var b=new byte[10018];
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            while(true){
                timeout.CancelAfter(10000);
                int n=0;
                while(true){
                    var r=await socket.ReceiveAsync(b.AsMemory(n),timeout.Token);
                    if(r.MessageType!=WebSocketMessageType.Binary)return;
                    n+=r.Count;
                    if(r.EndOfMessage)break;
                    if(n>=b.Length)return;
                }
                if(n==2&&b[0]==0){
                    if(b[1]==2)return;
                    if(b[1]==1){paired?.Invoke();continue;}
                    pulse?.Invoke();outbound.Writer.TryWrite(([0,0],0,long.MaxValue));continue;}
                if(n is >18 and <=2066&&b[0]==3&&b[1] is 5 or 6){
                    await receive(3,b[1],new Guid(b.AsSpan(2,16)),b[18..n]);continue;
                }
                if(n<18||b[0] is <1 or >2||b[1]==4&&b[0]==1&&n!=658)throw new InvalidDataException();
                await receive(b[0],b[1],new Guid(b.AsSpan(2,16)),b[18..n]);
            }
        }
        var tasks=new[]{Read(),Write()};
        await Task.WhenAny(tasks);
        life.Cancel();
        try{await Task.WhenAll(tasks);}
        catch(OperationCanceledException)when(tasks[0].IsCompletedSuccessfully&&!token.IsCancellationRequested){ }
    }
}

