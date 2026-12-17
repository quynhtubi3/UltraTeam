using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using ThreeTView.Signaling;
using ThreeTView.TurnCheck;

if (args is not ["--check-tls-allocation" or "--check-tls-media",var config]) {
    Console.WriteLine("Use --check-tls-allocation or --check-tls-media followed by the private server config path on the signaling machine only.");
    return 2;
}
string stage="config";
try {
    var settings=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(config),Json.Options)
        ?? throw new InvalidDataException();
    ServerConfiguration.Validate(settings);
    var external=settings.CloudflareTurn ?? throw new InvalidDataException();
    using var issuer=new CloudflareTurnIssuer(external.KeyId,
        CloudflareTurnIssuer.ReadProtectedToken(external.ApiTokenFile),includeTls:true);
    if(args[0]=="--check-tls-media") {
        stage="media";
        return await MediaCheck.RunAsync(issuer);
    }
    stage="issuance";
    using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(40));
    var grant=await issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),limit.Token);
    if (grant.TlsServers.Length==0) {
        Console.WriteLine("TURN_TLS_NOT_OFFERED");
        return 1;
    }
    int passed=0;
    foreach (var entry in grant.TlsServers) {
        var server=JsonSerializer.SerializeToElement(entry);
        int port=server.GetProperty("url").GetString() switch {
            "turns:turn.cloudflare.com:443?transport=tcp"=>443,
            "turns:turn.cloudflare.com:5349?transport=tcp"=>5349,
            _=>throw new InvalidDataException()
        };
        const string host="turn.cloudflare.com";
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var token=timeout.Token;
        var probe=new RelayProbe();
        stage="tcp";
        try {
            using var client=new TcpClient { NoDelay=true };
            await client.ConnectAsync(host,port,token);
            stage="tls";
            using var tls=new SslStream(client.GetStream(),false);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
                TargetHost=host, EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,
                CertificateRevocationCheckMode=X509RevocationMode.Online
            },token);
            stage="turn";
            await probe.RunAsync(tls,server.GetProperty("username").GetString()!,
                server.GetProperty("password").GetString()!,token);
            Console.WriteLine($"TURN_TLS_ALLOCATION_OK port={port} refresh=ok release=ok");
            passed++;
        } catch (Exception e) {
            Console.WriteLine($"TURN_TLS_FAILED port={port} stage={(stage=="turn"?probe.Stage:stage)} timeout={e is OperationCanceledException}");
        }
    }
    Console.WriteLine($"Passed {passed}/{grant.TlsServers.Length}. No peer data or video tested.");
    return passed==grant.TlsServers.Length?0:1;
} catch (Exception) {
    Console.WriteLine($"TURN_TLS_FAILED stage={stage} details=omitted");
    return 1;
}
