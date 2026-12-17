using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;

// A test-only TLS endpoint, not SessionHub or media acceptance. Validates the
// generated registration token then either answers close or withholds reads.
[CollectionDefinition("Windows native signaling timing",DisableParallelization=true)]
public sealed class NativeSignalingTimingCollection {}
[Collection("Windows native signaling timing")]
[Trait("Category","WindowsNative")]
public sealed class NativeSignalingStopTests {
    [Fact]
    public async Task IdleHostRetriesSlowRegistrationAndKeepsSocketAcrossHeartbeatGap(){
        var root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root!=null&&!File.Exists(Path.Combine(root.FullName,"AGENTS.md")))root=root.Parent;
        Assert.NotNull(root);
        var binary=Path.Combine(root!.FullName,"build","network","bin","Release","3TViewer.Network.exe");
        var directory=Directory.CreateTempSubdirectory("3tview-listener-");
        try{
            Provision.Create(directory.FullName);
            var configPath=Path.Combine(directory.FullName,"host.json");
            var config=JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
            var expectedToken=config["token"]!.GetValue<string>();
            var settings=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(Path.Combine(directory.FullName,"server.json")),Json.Options)!;
            var builder=WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k=>k.Listen(IPAddress.Loopback,0,o=>o.UseHttps(settings.CertificateFile,settings.CertificatePassword)));
            await using var app=builder.Build();
            app.UseWebSockets();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(55));
            int attempts=0;
            var complete=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gapCompleted=false;
            app.Map("/ws",async context=>{
                using var socket=await context.WebSockets.AcceptWebSocketAsync();
                try{
                    var message=await Json.Receive(socket,timeout.Token);
                    if(Json.Text(message,"type")!="register" || Json.Text(message,"token")!=expectedToken){complete.TrySetException(new InvalidOperationException("Registration mismatch"));return;}
                    var n=Interlocked.Increment(ref attempts);
                    if(n==1){await Task.Delay(Timeout.Infinite,timeout.Token);return;}
                    await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new{type="registered",deviceId=config["deviceId"]!.GetValue<string>(),role="host"}),WebSocketMessageType.Text,true,timeout.Token);
                    if(n==2){
                        await Task.Delay(7000,timeout.Token);
                        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new{type="heartbeat"}),WebSocketMessageType.Text,true,timeout.Token);
                        await Task.Delay(1000,timeout.Token);
                        Volatile.Write(ref gapCompleted,true);
                        context.Abort();
                    }else if(n==3 && Volatile.Read(ref gapCompleted))complete.TrySetResult();
                    else complete.TrySetException(new InvalidOperationException("Unexpected registration during idle heartbeat gap"));
                }catch(Exception e) when(e is OperationCanceledException or WebSocketException or PeerTransportClosedException){}
            });
            await app.StartAsync(timeout.Token);
            var port=new Uri(app.Urls.Single()).Port;
            config["url"]=$"wss://127.0.0.1:{port}/ws";config["stayOnline"]=true;
            File.WriteAllText(configPath,config.ToJsonString());
            var start=new ProcessStartInfo(binary){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"--config",configPath,"--allow-software","--csv",Path.Combine(directory.FullName,"media.csv")})start.ArgumentList.Add(arg);
            using var child=Process.Start(start)!;
            child.BeginOutputReadLine();child.BeginErrorReadLine();
            try{
                var exited=child.WaitForExitAsync(timeout.Token);
                Assert.Same(complete.Task,await Task.WhenAny(complete.Task,exited).WaitAsync(timeout.Token));
                await complete.Task;
            }finally{
                if(!child.HasExited){child.Kill();await child.WaitForExitAsync();}
                timeout.Cancel();
                using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await app.StopAsync(stop.Token);
            }
        }finally{directory.Delete(true);}
    }
    [Theory][InlineData(false,null)][InlineData(true,null)][InlineData(false,"wrong-pin")][InlineData(false,"wrong-root")][InlineData(false,"invalid-token")][InlineData(false,"local-stop")][InlineData(false,"late-local-stop")]
    public async Task MeasureRealWinHttpTeardownWithResponsiveAndUnresponsivePeer(bool withholdClose,string? fault){
        var workspace=new DirectoryInfo(AppContext.BaseDirectory);while(workspace is not null&&!File.Exists(Path.Combine(workspace.FullName,"AGENTS.md")))workspace=workspace.Parent;
        Assert.NotNull(workspace);string root=workspace!.FullName;
        string exe=Path.Combine(root,"build","network","bin","Release","3TView.SignalingStopProbe.exe");Assert.True(File.Exists(exe),"Build ThreeTView.SignalingStopProbe before this native integration suite.");
        string run=Guid.NewGuid().ToString("N"),directory=Path.Combine(root,".tools","signaling-stop-"+run);
        Provision.Create(directory);
        var settings=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(Path.Combine(directory,"server.json")),Json.Options)!;
        var config=JsonNode.Parse(File.ReadAllText(Path.Combine(directory,"host.json")))!.AsObject();
        var expectedDevice=config["deviceId"]!.GetValue<string>();var expectedToken=SHA256.HashData(Encoding.UTF8.GetBytes(config["token"]!.GetValue<string>()));
        if(fault=="wrong-pin")config["certificateSha256"]=new string('0',64);
        if(fault=="invalid-token")config["token"]=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        if(fault=="wrong-root"){var other=Path.Combine(directory,"other");Provision.Create(other);config["trustedRootFile"]=Path.Combine(other,"root.cer");}
        bool localStop=fault is "local-stop" or "late-local-stop";
        if(localStop)config["testLocalStopNotice"]=true;
        bool positive=fault is null or "local-stop" or "late-local-stop";
        var builder=WebApplication.CreateBuilder();builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k=>k.Listen(IPAddress.Loopback,0,o=>o.UseHttps(settings.CertificateFile,settings.CertificatePassword)));
        await using var app=builder.Build();app.UseWebSockets();using var lifetime=new CancellationTokenSource();
        var authenticated=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string fixtureStage="waiting";int disconnectsObserved=0;
        app.Map("/ws",async context=>{
            if(!context.Request.IsHttps||!context.WebSockets.IsWebSocketRequest){context.Response.StatusCode=400;return;}
            using var socket=await context.WebSockets.AcceptWebSocketAsync();
            fixtureStage="upgraded";
            try{
                var registration=await Json.Receive(socket,lifetime.Token);
                fixtureStage="registration-read";
                if(Json.Text(registration,"deviceId")!=expectedDevice || Json.Text(registration,"type")!="register" ||
                   !CryptographicOperations.FixedTimeEquals(expectedToken,SHA256.HashData(Encoding.UTF8.GetBytes(Json.Text(registration,"token"))))){fixtureStage="credential-mismatch";context.Abort();return;}
                await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new{type="registered",deviceId=expectedDevice,role="host"}),WebSocketMessageType.Text,true,lifetime.Token);
                authenticated.TrySetResult();
                if(localStop){
                    var disconnect=await Json.Receive(socket,lifetime.Token);
                    if(Json.Text(disconnect,"type")!="disconnect" || Json.Text(disconnect,"sessionId")!=new string('A',32) || Json.Text(disconnect,"nonce")!=new string('B',64)){context.Abort();return;}
                    Interlocked.Increment(ref disconnectsObserved);
                    if(fault=="late-local-stop")await Task.Delay(400,lifetime.Token);
                    await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new{type="ended",sessionId=new string('A',32),reason="peer-disconnected"}),WebSocketMessageType.Text,true,lifetime.Token);
                }
                if(withholdClose){await Task.Delay(8000,lifetime.Token);context.Abort();return;}
                var buffer=new byte[4096];var received=await socket.ReceiveAsync(buffer.AsMemory(),lifetime.Token);
                if(received.MessageType==WebSocketMessageType.Close)await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"",lifetime.Token);
            }catch(Exception e) when(e is OperationCanceledException or WebSocketException or PeerTransportClosedException){fixtureStage=e.GetType().Name;context.Abort();}
        });
        Process? child=null;
        try{
            await app.StartAsync();var address=new Uri(app.Urls.Single());
            using(var tcp=new System.Net.Sockets.TcpClient())await tcp.ConnectAsync(IPAddress.Loopback,address.Port);
            using(var handler=new SocketsHttpHandler{UseProxy=false}){
                using var rootCertificate=X509CertificateLoader.LoadCertificateFromFile(Path.Combine(directory,"root.cer"));
                handler.SslOptions.CertificateChainPolicy=new X509ChainPolicy{TrustMode=X509ChainTrustMode.CustomRootTrust,RevocationMode=X509RevocationMode.NoCheck};
                handler.SslOptions.CertificateChainPolicy.CustomTrustStore.Add(rootCertificate);
                using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(5)};
                using var response=await client.GetAsync($"https://127.0.0.1:{address.Port}/ws");Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);
            }
            config["url"]=$"wss://127.0.0.1:{address.Port}/ws"; // Same explicit interface and certificate IP SAN.
            string configPath=Path.Combine(directory,"probe.json"),output=Path.Combine(directory,"timing.json");File.WriteAllText(configPath,config.ToJsonString());
            var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};start.ArgumentList.Add(configPath);start.ArgumentList.Add(output);
            if(positive)start.ArgumentList.Add("3");
            child=Process.Start(start)!;var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));await stdout;var error=await stderr;
            if(positive){Assert.True(authenticated.Task.IsCompletedSuccessfully,"Fixture stage="+fixtureStage+"; "+error);Assert.Equal(0,child.ExitCode);}
            else{Assert.False(authenticated.Task.IsCompletedSuccessfully);Assert.Equal(1,child.ExitCode);}
            using var measured=JsonDocument.Parse(File.ReadAllText(output));var value=measured.RootElement;
            // Retain sanitized evidence even when an assertion fails. Never
            // export the generated config, tokens or private certificates.
            var evidence=Path.Combine(root,"artifacts","network","signaling-stop-"+run);Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence,"result.json"),JsonSerializer.Serialize(new{scenario=fault??(withholdClose?"synthetic-close-withheld-8s":"responsive-close"),measured=value.Clone(),disconnectsObserved=Volatile.Read(ref disconnectsObserved),capture=false,media=false,input=false}));
            Assert.Equal(value.GetProperty("httpOpened").GetInt32(),value.GetProperty("httpClosed").GetInt32());Assert.Equal(0,value.GetProperty("httpCloseFailures").GetInt32());
            Assert.Equal(0,value.GetProperty("callbackContextsLive").GetInt32());
            if(positive){
                Assert.InRange(value.GetProperty("stopTotalMs").GetDouble(),0,1500);
                Assert.Equal(3,value.GetProperty("runs").GetArrayLength());
                foreach(var iteration in value.GetProperty("runs").EnumerateArray()){
                    Assert.Equal(0,iteration.GetProperty("callbackContextsLive").GetInt32());
                    if(localStop){
                        Assert.True(iteration.GetProperty("localStopSent").GetBoolean());
                        bool confirmed=iteration.GetProperty("localStopConfirmed").GetBoolean();
                        bool expired=iteration.GetProperty("confirmationTimedOut").GetBoolean();
                        // A 250-ms best-effort confirmation is not a guaranteed
                        // network response SLA. Timeout must be explicit, never
                        // converted to confirmation or OS key-up evidence.
                        Assert.NotEqual(confirmed,expired);
                        Assert.False(iteration.GetProperty("connectionClosed").GetBoolean());
                        if(fault=="late-local-stop")Assert.False(confirmed);
                    }
                }
                if(localStop)Assert.Equal(3,Volatile.Read(ref disconnectsObserved));
            }else Assert.True(value.GetProperty("failed").GetBoolean());
        }finally{
            if(child is not null){if(!child.HasExited){child.Kill();await child.WaitForExitAsync();}child.Dispose();}
            lifetime.Cancel();using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(5));await app.StopAsync(stop.Token);
            CryptographicOperations.ZeroMemory(expectedToken);
        }
    }
}
