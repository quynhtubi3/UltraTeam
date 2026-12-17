using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using ThreeTView.TurnCheck;

const string host="turn.cloudflare.com";
if(args is not ["--check-cloudflare"]){
    Console.WriteLine("Use --check-cloudflare to test TURN TLS on ports 443 and 5349. No credentials required.");
    return 2;
}
var any=false;
foreach(int port in new[]{443,5349}){
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var token=timeout.Token;
    var clock=Stopwatch.StartNew();
    string stage="tcp";
    try{
        using var client=new TcpClient {NoDelay=true};
        await client.ConnectAsync(host,port,token);
        stage="tls";
        using var tls=new SslStream(client.GetStream(),false);
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
            TargetHost=host,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,
            CertificateRevocationCheckMode=X509RevocationMode.Online
        },token);
        stage="turn";
        var request=TurnStream.ChallengeRequest();
        await TurnStream.WriteAsync(tls,request,token);
        var response=await TurnStream.ReadAsync(tls,token);
        if(!TurnStream.ChallengeReceived(request,response))throw new InvalidDataException();
        Console.WriteLine($"TURN_CHALLENGE_OK port={port} tls={tls.SslProtocol} elapsed_ms={clock.ElapsedMilliseconds}");
        any=true;
    }catch(Exception e) when(e is IOException or SocketException or AuthenticationException or OperationCanceledException or InvalidDataException){
        Console.WriteLine($"TURN_CHECK_FAILED port={port} stage={stage} reason={e.GetType().Name} elapsed_ms={clock.ElapsedMilliseconds}");
    }
}
Console.WriteLine("No authenticated allocation, relay traffic or video tested.");
return any?0:1;
