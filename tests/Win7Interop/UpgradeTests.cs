#if NETFRAMEWORK
using System;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ThreeTView.Win7;

internal static class UpgradeTests
{
    private sealed class Exchange(int scenario):MemoryStream
    {
        public override Task WriteAsync(byte[] request,int offset,int count,CancellationToken cancellation)
        {
            var lines=Encoding.ASCII.GetString(request,offset,count).Split(new[]{"\r\n"},StringSplitOptions.None);
            var key=lines.Single(s=>s.StartsWith("Sec-WebSocket-Key: ")).Substring(19);
            using var sha=SHA1.Create();
            var accept=Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key+"258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            var headers="HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: keep-alive, Upgrade\r\nSec-WebSocket-Accept: "+accept+"\r\n";
            headers=scenario switch {
                1=>headers.Replace(accept,"bad"),
                2=>headers.Replace("101","302"),
                3=>headers+"Sec-WebSocket-Accept: "+accept+"\r\n",
                4=>headers+"Sec-WebSocket-Extensions: permessage-deflate\r\n",
                5=>headers.Replace("Upgrade: websocket","Upgrade: other"),
                6=>new string('a',8200),
                7=>headers.Replace("Connection:","Other:"),
                _=>headers
            };
            var reply=Encoding.ASCII.GetBytes(headers+"\r\n").Concat(new byte[]{129,2,111,107}).ToArray();
            Write(reply,0,reply.Length);
            Position=0;
            return Task.CompletedTask;
        }
    }
    internal static async Task Run()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        for(int scenario=0;scenario<=7;scenario++)
        {
            using var stream=new Exchange(scenario);
            WebSocket upgraded;
            try{upgraded=await Win7WebSocket.UpgradeAsync(stream,"test.invalid",timeout.Token);}
            catch(InvalidDataException) when(scenario!=0){continue;}
            using(upgraded)
            {
                if(scenario!=0)throw new InvalidOperationException("Bad upgrade accepted");
                var bytes=new byte[16];
                var received=await upgraded.ReceiveAsync(new ArraySegment<byte>(bytes),timeout.Token);
                if(!received.EndOfMessage || received.MessageType!=WebSocketMessageType.Text ||
                    Encoding.ASCII.GetString(bytes,0,received.Count)!="ok")throw new InvalidDataException();
            }
        }
        Console.WriteLine("WSS_UPGRADE_OK FIRST_FRAME_OK INVALID_REJECTED=7");
    }
}
#endif
