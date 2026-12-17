using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;

namespace ThreeTView.Signaling.Tests;

// Real HTTPS Kestrel process and real TLS WebSockets. These are authorization tests,
// independent of the separate native real-desktop video acceptance harness.
public sealed class LiveSignalingTests {
    [Fact] public async Task RevocationDuringReconnectionPreventsResumeOverTls() {
        using var service=new Service();using var host=await service.Connect("host");using var viewer=await service.Connect("viewer");
        var approval=await Approve(host,viewer);var id=approval.GetProperty("sessionId").GetString();var nonce=approval.GetProperty("nonce").GetString();
        host.Abort();Assert.Equal("suspended",(await Receive(viewer)).GetProperty("type").GetString());
        using var replacement=await service.Connect("host");
        await Send(replacement,new{type="resume",sessionId=id,nonce});
        await Send(viewer,new{type="disconnect",sessionId=id,nonce});
        // Sends on two sockets have no shared receive order. Revocation can win
        // before replacement's resume is handled: then it must be rejected/closed,
        // rather than receive an ended event for a session it never bound to.
        bool replacementEnded=false;
        try{Assert.Equal("ended",(await Receive(replacement)).GetProperty("type").GetString());replacementEnded=true;}
        catch(WebSocketException){}
        Assert.Equal("ended",(await Receive(viewer)).GetProperty("type").GetString());
        if(replacementEnded){await Send(replacement,new{type="resume",sessionId=id,nonce});await AssertClosed(replacement);}
    }
    [Fact] public async Task ExplicitlyTerminatedSessionCannotResumeOverTls() {
        using var service=new Service();using var host=await service.Connect("host");using var viewer=await service.Connect("viewer");
        var approval=await Approve(host,viewer);var id=approval.GetProperty("sessionId").GetString();var nonce=approval.GetProperty("nonce").GetString();
        await Send(host,new{type="disconnect",sessionId=id,nonce});Assert.Equal("ended",(await Receive(host)).GetProperty("type").GetString());await Receive(viewer);
        await Send(viewer,new{type="resume",sessionId=id,nonce});await AssertClosed(viewer);
    }
    [Fact] public async Task PreApprovalFormatIsRejectedOverTls() {
        using var service=new Service();using var host=await service.Connect("host");using var viewer=await service.Connect("viewer");
        var request=await Request(host,viewer);
        await Send(host,new{type="format",sessionId=request.GetProperty("sessionId").GetString(),nonce="unapproved",width=1280,height=720,fps=30,profile="42c01f"});
        await AssertClosed(host);
    }
    [Fact] public async Task WrongSessionNonceIsRejectedOverTls() {
        using var service=new Service();using var host=await service.Connect("host");using var viewer=await service.Connect("viewer");
        var approval=await Approve(host,viewer);
        await Send(viewer,new{type="ice",sessionId=approval.GetProperty("sessionId").GetString(),nonce="wrong",candidate="candidate:test",mid="video"});
        await AssertClosed(viewer);
    }
    [Fact] public async Task ExpiredSessionCredentialsAreRejectedOverTls() {
        using var service=new Service(sessionSeconds:1);using var host=await service.Connect("host");using var viewer=await service.Connect("viewer");
        var approval=await Approve(host,viewer);
        var ended=await Receive(host);Assert.Equal("expired",ended.GetProperty("reason").GetString());
        await Send(host,new{type="ice",sessionId=approval.GetProperty("sessionId").GetString(),nonce=approval.GetProperty("nonce").GetString(),candidate="candidate:test",mid="video"});
        await AssertClosed(host);
    }
    private static async Task<JsonElement> Request(ClientWebSocket host,ClientWebSocket viewer) {
        await Send(viewer,new{type="request",hostId="host-a"});var request=await Receive(host);Assert.Equal("request",request.GetProperty("type").GetString());
        Assert.Equal("pending",(await Receive(viewer)).GetProperty("type").GetString());return request;
    }
    private static async Task<JsonElement> Approve(ClientWebSocket host,ClientWebSocket viewer) {
        var request=await Request(host,viewer);await Send(host,new{type="approve",sessionId=request.GetProperty("sessionId").GetString()});
        var approval=await Receive(host);Assert.Equal("approved",approval.GetProperty("type").GetString());
        Assert.Equal("approved",(await Receive(viewer)).GetProperty("type").GetString());return approval;
    }
    private static async Task Send(ClientWebSocket socket,object message) {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message,Json.Options)),WebSocketMessageType.Text,true,timeout.Token);
    }
    private static async Task<JsonElement> Receive(ClientWebSocket socket) {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while(true){var value=await Json.Receive(socket,timeout.Token);if(value.GetProperty("type").GetString()!="heartbeat")return value;}
    }
    private static async Task AssertClosed(ClientWebSocket socket) {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try {while(true){var bytes=new byte[4096];var result=await socket.ReceiveAsync(bytes.AsMemory(),timeout.Token);if(result.MessageType==WebSocketMessageType.Close)break;using var d=JsonDocument.Parse(bytes.AsMemory(0,result.Count));Assert.Equal("heartbeat",d.RootElement.GetProperty("type").GetString());}}
        catch(WebSocketException) { } // Server aborts unauthorized connections without sending sensitive detail.
    }
    private sealed class Service:IDisposable {
        private readonly string directory=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"ThreeTViewSignalingTests-"+Guid.NewGuid().ToString("N")));
        private readonly Process process;
        private readonly int port;
        private readonly X509Certificate2 root;
        public Service(int sessionSeconds=300) {
            Provision.Create(directory);
            using(var listener=new TcpListener(IPAddress.Loopback,0)){listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;}
            var path=Path.Combine(directory,"server.json");var settings=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(path),Json.Options)!;
            File.WriteAllText(path,JsonSerializer.Serialize(settings with{Port=port,SessionSeconds=sessionSeconds},Json.Options));
            root=X509CertificateLoader.LoadCertificateFromFile(Path.Combine(directory,"root.cer"));
            var workspace=new DirectoryInfo(AppContext.BaseDirectory);while(workspace is not null && !File.Exists(Path.Combine(workspace.FullName,"AGENTS.md")))workspace=workspace.Parent;
            if(workspace is null)throw new InvalidOperationException("Cannot locate ThreeTView workspace for live tests");
            var dotnet=Path.Combine(workspace.FullName,".tools","dotnet10","dotnet.exe");if(!File.Exists(dotnet))dotnet="dotnet";
            var start=new ProcessStartInfo(dotnet){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            start.ArgumentList.Add(Path.Combine(workspace.FullName,"server","ThreeTView.Signaling","bin","Release","net10.0","ThreeTView.Signaling.dll"));
            start.Environment["NOVA_SIGNAL_CONFIG"]=path;
            process=Process.Start(start) ?? throw new InvalidOperationException("Cannot start actual signaling server");
            process.OutputDataReceived+=(_,_)=>{};process.ErrorDataReceived+=(_,_)=>{};process.BeginOutputReadLine();process.BeginErrorReadLine();
        }
        public async Task<ClientWebSocket> Connect(string role) {
            using var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(directory,role+".json")));var config=document.RootElement;
            var pin=Convert.FromHexString(config.GetProperty("certificateSha256").GetString()!);
            ClientWebSocket? socket=null;
            for(int attempt=0;attempt<50;++attempt) {
                socket=new ClientWebSocket();
                socket.Options.RemoteCertificateValidationCallback=(_,certificate,_,errors)=> {
                    if(certificate is null || (errors&(SslPolicyErrors.RemoteCertificateNameMismatch|SslPolicyErrors.RemoteCertificateNotAvailable))!=0)return false;
                    using var leaf=X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());using var chain=new X509Chain();
                    chain.ChainPolicy.TrustMode=X509ChainTrustMode.CustomRootTrust;chain.ChainPolicy.CustomTrustStore.Add(root);
                    chain.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck; // Private ephemeral test CA has no CRL service.
                    chain.ChainPolicy.ApplicationPolicy.Add(new("1.3.6.1.5.5.7.3.1"));
                    return chain.Build(leaf) && CryptographicOperations.FixedTimeEquals(pin,SHA256.HashData(leaf.RawData));
                };
                try {using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));await socket.ConnectAsync(new Uri($"wss://localhost:{port}/ws"),timeout.Token);break;}
                catch(Exception error) when((error is WebSocketException or OperationCanceledException) && attempt<49 && !process.HasExited){socket.Dispose();socket=null;await Task.Delay(100);}
            }
            if(socket is null)throw new InvalidOperationException("TLS signaling did not start");
            await Send(socket,new{type="register",deviceId=config.GetProperty("deviceId").GetString(),token=config.GetProperty("token").GetString()});
            Assert.Equal("registered",(await Receive(socket)).GetProperty("type").GetString());return socket;
        }
        public void Dispose() {
            if(!process.HasExited){process.Kill(entireProcessTree:true);process.WaitForExit(5000);}process.Dispose();root.Dispose();
            // Only this explicitly created, absolute, random test directory is removed.
            if(directory.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase) && Path.GetFileName(directory).StartsWith("ThreeTViewSignalingTests-",StringComparison.Ordinal))Directory.Delete(directory,true);
        }
    }
}
