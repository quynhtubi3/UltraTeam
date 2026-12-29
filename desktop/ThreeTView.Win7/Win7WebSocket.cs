using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;

namespace ThreeTView.Win7;

// WinHTTP's WebSocket entry points require Windows 8. Use Schannel for
// certificate validation and the managed WebSocket protocol for frames.
// A successful upgrade alone does not register a peer or grant a session.
internal static class Win7WebSocket
{
    internal static async Task<WebSocket> ConnectAsync(Uri endpoint,
        RemoteCertificateValidationCallback verify,CancellationToken cancellation)
    {
        if(endpoint.Scheme!="wss" || endpoint.AbsolutePath!="/ws" || endpoint.HostNameType!=UriHostNameType.Dns ||
            endpoint.UserInfo.Length+endpoint.Query.Length+endpoint.Fragment.Length!=0)
            throw new ArgumentException("Invalid signaling endpoint");
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(TimeSpan.FromSeconds(12));
        var tcp=new TcpClient { NoDelay=true };
        using var abort=budget.Token.Register(tcp.Close);
        try
        {
            await tcp.ConnectAsync(endpoint.IdnHost,endpoint.Port).ConfigureAwait(false);
            var tls=new SslStream(tcp.GetStream(),false,verify);
            try
            {
                await tls.AuthenticateAsClientAsync(endpoint.IdnHost,null,SslProtocols.Tls12,true).ConfigureAwait(false);
                budget.Token.ThrowIfCancellationRequested();
                string host=endpoint.IdnHost+(endpoint.IsDefaultPort?"":":"+endpoint.Port);
                var socket=await UpgradeAsync(tls,host,budget.Token).ConfigureAwait(false);
                return socket;
            }
            catch { tls.Dispose();throw; }
        }
        catch
        {
            tcp.Close();
            budget.Token.ThrowIfCancellationRequested();
            throw;
        }
    }

    // Consume exactly the HTTP header, leaving any coalesced WebSocket
    // frame in the stream. No redirects, extensions or negotiated subprotocols.
    internal static async Task<WebSocket> UpgradeAsync(Stream authenticatedStream,string host,CancellationToken token)
    {
        var random=new byte[16];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(random);
        string key=Convert.ToBase64String(random);
        var request=Encoding.ASCII.GetBytes("GET /ws HTTP/1.1\r\nHost: "+host+
            "\r\nConnection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: "+key+"\r\n\r\n");
        await authenticatedStream.WriteAsync(request,0,request.Length,token).ConfigureAwait(false);
        var response=new byte[8192];
        int count=0;
        while(true)
        {
            token.ThrowIfCancellationRequested();
            if(count==response.Length)throw new InvalidDataException("Upgrade headers too large");
            if(await authenticatedStream.ReadAsync(response,count,1,token).ConfigureAwait(false)!=1)throw new EndOfStreamException();
            if(response[count] is 0 or >127)throw new InvalidDataException("Invalid header");
            count++;
            if(count>=4 && response[count-4]==13 && response[count-3]==10 && response[count-2]==13 && response[count-1]==10)break;
        }
        var lines=Encoding.ASCII.GetString(response,0,count-4).Split(["\r\n"],StringSplitOptions.None);
        if(!lines[0].StartsWith("HTTP/1.1 101 ",StringComparison.Ordinal))
            throw new InvalidDataException("Upgrade rejected");
        var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var line in lines.Skip(1))
        {
            int colon=line.IndexOf(':');
            if(colon<=0 || line[0] is ' ' or '\t' || line.Substring(0,colon).Trim().Length!=colon)
                throw new InvalidDataException("Invalid upgrade header");
            string name=line.Substring(0,colon);
            if(name.Equals("Sec-WebSocket-Extensions",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Sec-WebSocket-Protocol",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected negotiation");
            if(name.Equals("Connection",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Upgrade",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Sec-WebSocket-Accept",StringComparison.OrdinalIgnoreCase))
            {
                if(headers.ContainsKey(name))throw new InvalidDataException("Duplicate header");
                headers.Add(name,line.Substring(colon+1).Trim());
            }
        }
        // RFC 6455 section 4.2.2 uses SHA-1 for the handshake nonce only.
        using var sha=SHA1.Create();
        string expected=Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key+"258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        if(!headers.TryGetValue("Sec-WebSocket-Accept",out var accept) || accept!=expected ||
           !headers.TryGetValue("Upgrade",out var upgrade) || !upgrade.Equals("websocket",StringComparison.OrdinalIgnoreCase) ||
           !headers.TryGetValue("Connection",out var connection) ||
           !connection.Split(',').Any(s=>s.Trim().Equals("Upgrade",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Missing upgrade proof");
        return WebSocketProtocol.CreateFromStream(authenticatedStream,false,null,TimeSpan.FromSeconds(20));
    }
}
