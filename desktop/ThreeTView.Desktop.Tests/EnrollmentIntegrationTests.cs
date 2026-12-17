using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class EnrollmentIntegrationTests {
    [Fact] public async Task RealDesktopClientEnrollsAndPasswordRotationRevokesApprovedSession(){
        using var service=new Service();await service.Ready();
        using var identity=new DeviceIdentity(new LocalStore(Path.Combine(service.Directory,"device-host")));
        using var other=new DeviceIdentity(new LocalStore(Path.Combine(service.Directory,"device-viewer")));
        using var client=new EnrollmentClient(service.Profile);
        var host=await client.ActivateAsync(identity,CancellationToken.None);var viewer=await client.ActivateAsync(other,CancellationToken.None);
        Assert.Matches("^[1-9][0-9]{7}$",host.PublicId!);Assert.Matches("^[1-9][0-9]{3}$",host.TemporaryPassword);Assert.True(host.ApplicationPassword);
        Assert.False(await client.HostOnlineAsync(viewer.ViewerDeviceId,viewer.ViewerToken,host.DeviceId,CancellationToken.None));
        using var h=await service.Connect(host.HostDeviceId,host.HostToken);Assert.True(await client.HostOnlineAsync(viewer.ViewerDeviceId,viewer.ViewerToken,host.DeviceId,CancellationToken.None));using var v=await service.Connect(viewer.ViewerDeviceId,viewer.ViewerToken);
        var resolved=await client.ResolveHostAsync(viewer.ViewerDeviceId,viewer.ViewerToken,host.PublicId!,CancellationToken.None);
        Assert.True(resolved.Online);Assert.Equal(host.DeviceId,resolved.DeviceId);
        var hostConfig=client.NativeConfig(host,true);
        Assert.True(hostConfig["stayOnline"]!.GetValue<bool>());
        Assert.True(hostConfig["shareSystemAudio"]!.GetValue<bool>());
        var viewerConfig=client.NativeConfig(viewer,false,resolved.DeviceId!,host.TemporaryPassword);
        Assert.Equal(host.HostDeviceId,viewerConfig["hostId"]!.GetValue<string>());
        Assert.False(viewerConfig.ContainsKey("shareSystemAudio"));
        Assert.False(viewerConfig.ContainsKey("stayOnline"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>client.ResolveHostAsync(viewer.ViewerDeviceId,new string('0',64),host.PublicId!,CancellationToken.None));
        await Send(v,new{type="request",hostId=host.HostDeviceId,password=host.TemporaryPassword});
        var request=await Receive(h);Assert.Equal("request",request.GetProperty("type").GetString());Assert.Equal(viewer.PublicId,request.GetProperty("viewerPublicId").GetString());Assert.Equal("pending",(await Receive(v)).GetProperty("type").GetString());
        await Send(h,new{type="approve",sessionId=request.GetProperty("sessionId").GetString()});
        var approved=await Receive(v);await Receive(h);Assert.Equal("view-only",approved.GetProperty("permission").GetString());
        var rotated=await client.ActivateAsync(identity,CancellationToken.None);Assert.Equal(host.DeviceId,rotated.DeviceId);Assert.Equal(host.PublicId,rotated.PublicId);Assert.NotEqual(host.TemporaryPassword,rotated.TemporaryPassword);
        Assert.Equal("ended",(await Receive(v)).GetProperty("type").GetString());
        await Send(v,new{type="resume",sessionId=approved.GetProperty("sessionId").GetString(),nonce=approved.GetProperty("nonce").GetString()});
        await AssertClosed(v);
    }
    [Fact] public async Task DesktopEnrollmentRejectsWrongTlsPin(){using var service=new Service();await service.Ready();using var identity=new DeviceIdentity(new LocalStore(Path.Combine(service.Directory,"wrong-pin")));using var client=new EnrollmentClient(service.Profile with{CertificateSha256=new string('0',64)});await Assert.ThrowsAsync<HttpRequestException>(()=>client.ActivateAsync(identity,CancellationToken.None));Assert.Equal("tls-pin",client.CertificateFailure);}
    [Fact] public async Task ApplicationRenewalKeepsPinAndExplicitEndRevokesApprovedSession(){
        using var service=new Service();await service.Ready();using var identity=new DeviceIdentity(new LocalStore(Path.Combine(service.Directory,"application-host")));
        using var other=new DeviceIdentity(new LocalStore(Path.Combine(service.Directory,"application-viewer")));using var client=new EnrollmentClient(service.Profile);
        var host=await client.ActivateAsync(identity,CancellationToken.None);var viewer=await client.ActivateAsync(other,CancellationToken.None);
        using var h=await service.Connect(host.HostDeviceId,host.HostToken);using var v=await service.Connect(viewer.ViewerDeviceId,viewer.ViewerToken);
        await Send(v,new{type="request",hostId=host.HostDeviceId,password=host.TemporaryPassword});var request=await Receive(h);await Receive(v);
        await Send(h,new{type="approve",sessionId=request.GetProperty("sessionId").GetString()});var grant=await Receive(v);await Receive(h);
        var renewed=await client.RenewApplicationAsync(host,CancellationToken.None);
        Assert.Equal(host.TemporaryPassword,renewed.TemporaryPassword);Assert.Equal(host.HostToken,renewed.HostToken);Assert.Equal(host.PublicId,renewed.PublicId);
        await client.EndApplicationAsync(renewed,CancellationToken.None);Assert.Equal("ended",(await Receive(v)).GetProperty("type").GetString());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>client.RenewApplicationAsync(host,CancellationToken.None));
        await Send(v,new{type="resume",sessionId=grant.GetProperty("sessionId").GetString(),nonce=grant.GetProperty("nonce").GetString()});await AssertClosed(v);
    }
    [Fact] public async Task DesktopEnrollmentAcceptsPreRotatedPinSet(){using var service=new Service();await service.Ready();using var identity=new DeviceIdentity(new LocalStore(Path.Combine(service.Directory,"rotated-pin")));using var client=new EnrollmentClient(service.Profile with{CertificatePins=[new string('0',64),service.Profile.CertificateSha256]});var value=await client.ActivateAsync(identity,CancellationToken.None);Assert.Equal(identity.DeviceId,value.DeviceId);}
    private static async Task Send(ClientWebSocket socket,object value){using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));await socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value,ThreeTView.Signaling.Json.Options)),WebSocketMessageType.Text,true,deadline.Token);}
    private static async Task<JsonElement> Receive(ClientWebSocket socket){using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(8));while(true){var value=await ThreeTView.Signaling.Json.Receive(socket,deadline.Token);if(value.GetProperty("type").GetString()!="heartbeat")return value;}}
    private static async Task AssertClosed(ClientWebSocket socket){using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));try{while(true){var buffer=new byte[4096];var result=await socket.ReceiveAsync(buffer.AsMemory(),deadline.Token);if(result.MessageType==WebSocketMessageType.Close)return;}}catch(WebSocketException){}}
    private sealed class Service:IDisposable {
        public string Directory {get;}=Path.Combine(Path.GetTempPath(),"ThreeTViewDesktopLive-"+Guid.NewGuid().ToString("N"));
        public ServiceProfile Profile {get;}
        private readonly Process process;private readonly X509Certificate2 root;private readonly int port;
        public Service(){
            Provision.Create(Directory);using(var listener=new TcpListener(IPAddress.Loopback,0)){listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;}
            var config=Path.Combine(Directory,"server.json");var settings=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(config),ThreeTView.Signaling.Json.Options)!;
            File.WriteAllText(config,JsonSerializer.Serialize(settings with{Port=port,EnableDesktopEnrollment=true,AllowLegacyCredentials=false},ThreeTView.Signaling.Json.Options));
            using var host=JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory,"host.json")));
            Profile=new($"wss://localhost:{port}/ws",host.RootElement.GetProperty("certificateSha256").GetString()!,Path.Combine(Directory,"root.cer"),true);
            root=X509CertificateLoader.LoadCertificateFromFile(Profile.TrustedRootFile!);
            var workspace=new DirectoryInfo(AppContext.BaseDirectory);while(workspace is not null && !File.Exists(Path.Combine(workspace.FullName,"AGENTS.md")))workspace=workspace.Parent;
            if(workspace is null)throw new InvalidOperationException("Workspace unavailable");
            var dotnet=Path.Combine(workspace.FullName,".tools","dotnet10","dotnet.exe");if(!File.Exists(dotnet))dotnet="dotnet";
            var start=new ProcessStartInfo(dotnet){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            start.ArgumentList.Add(Path.Combine(workspace.FullName,"server","ThreeTView.Signaling","bin","Release","net10.0","ThreeTView.Signaling.dll"));start.Environment["NOVA_SIGNAL_CONFIG"]=config;
            process=Process.Start(start)??throw new InvalidOperationException("Cannot start signaling fixture");process.OutputDataReceived+=(_,_)=>{};process.ErrorDataReceived+=(_,_)=>{};process.BeginOutputReadLine();process.BeginErrorReadLine();
        }
        private bool Certificate(X509Certificate? certificate,SslPolicyErrors errors){if(certificate is null || (errors&(SslPolicyErrors.RemoteCertificateNameMismatch|SslPolicyErrors.RemoteCertificateNotAvailable))!=0)return false;using var leaf=X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());using var chain=new X509Chain();chain.ChainPolicy.TrustMode=X509ChainTrustMode.CustomRootTrust;chain.ChainPolicy.CustomTrustStore.Add(root);chain.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;chain.ChainPolicy.ApplicationPolicy.Add(new("1.3.6.1.5.5.7.3.1"));return chain.Build(leaf) && Convert.ToHexString(SHA256.HashData(leaf.RawData))==Profile.CertificateSha256;}
        public async Task Ready(){using var http=new HttpClient(new HttpClientHandler{ServerCertificateCustomValidationCallback=(_,cert,_,errors)=>Certificate(cert,errors)}){Timeout=TimeSpan.FromSeconds(1)};var clock=Stopwatch.StartNew();while(clock.Elapsed<TimeSpan.FromSeconds(20) && !process.HasExited){try{using var response=await http.GetAsync($"https://localhost:{port}/health");if(response.IsSuccessStatusCode)return;}catch(Exception e) when(e is HttpRequestException or TaskCanceledException){}await Task.Delay(100);}throw new InvalidOperationException("Signaling fixture readiness timeout");}
        public async Task<ClientWebSocket> Connect(string id,string token){var socket=new ClientWebSocket();socket.Options.RemoteCertificateValidationCallback=(_,cert,_,errors)=>Certificate(cert,errors);using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));await socket.ConnectAsync(new Uri(Profile.Url),timeout.Token);await Send(socket,new{type="register",deviceId=id,token});Assert.Equal("registered",(await Receive(socket)).GetProperty("type").GetString());return socket;}
        public void Dispose(){if(!process.HasExited){process.Kill();process.WaitForExit(5000);}process.Dispose();root.Dispose();if(Directory.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(Directory).StartsWith("ThreeTViewDesktopLive-",StringComparison.Ordinal))System.IO.Directory.Delete(Directory,true);}
    }
}
