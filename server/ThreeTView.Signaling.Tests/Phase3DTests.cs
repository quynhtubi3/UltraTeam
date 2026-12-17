using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Endpoint;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class Phase3DTests {
    private static JsonElement Message(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static DesktopEnrollmentRequest Proof(ECDsa key,DesktopChallengeReply challenge)=>new(challenge.ChallengeId,Convert.ToBase64String(key.SignData(Convert.FromBase64String(challenge.Challenge),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
    private static DesktopEnrollmentReply Enroll(DesktopDirectory directory,ECDsa key){var challenge=directory.Begin(new(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));return directory.Activate(directory.Verify(Proof(key,challenge)));}
    private static JsonElement Read(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var text));return JsonDocument.Parse(text!).RootElement.Clone();}
    private static string Hash(string token)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private sealed class TempDirectory:IDisposable {
        public string Path {get;}=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ThreeTViewPhase3D-"+Guid.NewGuid().ToString("N"));
        public TempDirectory()=>Directory.CreateDirectory(Path);
        public void Dispose(){if(Directory.Exists(Path))Directory.Delete(Path,true);}
    }
    private sealed class Socket:WebSocket {
        public override WebSocketCloseStatus? CloseStatus=>null;public override string? CloseStatusDescription=>null;public override WebSocketState State=>WebSocketState.Open;public override string? SubProtocol=>null;
        public override void Abort(){}public override void Dispose(){}
        public override Task CloseAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> b,CancellationToken c)=>throw new NotSupportedException();
        public override Task SendAsync(ArraySegment<byte> b,WebSocketMessageType t,bool e,CancellationToken c)=>Task.CompletedTask;
    }
    [Fact] public void DeviceGrantsSurviveRestartWithoutPersistingSecrets() {
        using var root=new TempDirectory();var state=System.IO.Path.Combine(root.Path,"desktop-devices.json");
        using var hostKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var viewerKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        DesktopEnrollmentReply host,viewer;
        {var directory=new DesktopDirectory(statePath:state);host=Enroll(directory,hostKey);viewer=Enroll(directory,viewerKey);Assert.Null(directory.PersistenceError);}
        Assert.True(File.Exists(state));
        var reloaded=new DesktopDirectory(statePath:state);
        Assert.Null(reloaded.PersistenceError);
        Assert.Equal("host",reloaded.Credential(host.HostDeviceId)!.Role);
        Assert.Equal(Hash(host.HostToken),reloaded.Credential(host.HostDeviceId)!.TokenSha256);
        Assert.Equal(Hash(viewer.ViewerToken),reloaded.Credential(viewer.ViewerDeviceId)!.TokenSha256);
        Assert.True(reloaded.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password=host.TemporaryPassword})));
        // Only hashes and a PBKDF2 digest may reach disk.
        var raw=File.ReadAllText(state);
        Assert.DoesNotContain("\""+host.TemporaryPassword+"\"",raw); // Whole JSON value; a four-digit substring can occur in a hash.
        Assert.DoesNotContain(host.HostToken,raw);
        Assert.DoesNotContain(viewer.ViewerToken,raw);
    }
    [Fact] public void CorruptStateIsQuarantinedAndReadinessDegrades() {
        using var root=new TempDirectory();var state=System.IO.Path.Combine(root.Path,"desktop-devices.json");
        File.WriteAllText(state,"{not-json");
        var directory=new DesktopDirectory(statePath:state);
        Assert.Equal("device-state-unreadable",directory.PersistenceError);
        Assert.NotEmpty(Directory.GetFiles(root.Path,"desktop-devices.json.corrupt-*"));
    }
    [Fact] public void FailedPairAttemptsPersistAcrossRestart() {
        using var root=new TempDirectory();var state=System.IO.Path.Combine(root.Path,"desktop-devices.json");
        using var hostKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var viewerKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        DesktopEnrollmentReply host,viewer;
        {var directory=new DesktopDirectory(statePath:state);host=Enroll(directory,hostKey);viewer=Enroll(directory,viewerKey);for(int i=0;i<5;i++)Assert.False(directory.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password="WRONGPASSWORD"})));}
        var reloaded=new DesktopDirectory(statePath:state);
        Assert.False(reloaded.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password=host.TemporaryPassword})));
    }
    [Fact] public void TurnCredentialIsShortLivedAndMatchesCoturnRestHmac() {
        var ice=new IceSettings(["stun:stun.example.com:3478"],["turn:turn.example.com:3478?transport=udp"],new string('s',48),"nova.example.com",600);
        var issued=TurnCredentials.Issue(ice,"host-a.0123456789abcdef",DateTimeOffset.UtcNow.AddHours(1));
        Assert.EndsWith(":host-a.0123456789abcdef",issued.Username);
        var expiry=long.Parse(issued.Username[..issued.Username.IndexOf(':')]);
        Assert.Equal(issued.Expires.ToUnixTimeSeconds(),expiry);
        var expected=Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(ice.TurnSecret),Encoding.UTF8.GetBytes(issued.Username)));
        Assert.Equal(expected,issued.Password);
        Assert.InRange((issued.Expires-DateTimeOffset.UtcNow).TotalSeconds,0,610);
        var capped=TurnCredentials.Issue(ice,"viewer-a.0123456789abcdef",DateTimeOffset.UtcNow.AddSeconds(30));
        Assert.True(capped.Expires<=DateTimeOffset.UtcNow.AddSeconds(31));
    }
    [Fact] public void ApprovalDeliversPerSessionIceButNeverTheSharedSecret() {
        var ice=new IceSettings(["stun:stun.example.com:3478"],["turn:turn.example.com:3478?transport=udp"],"TOPSECRET-"+new string('x',40),"nova.example.com",600);
        var settings=new ServerSettings(8443,"unused","unused",[new("host-a","host",Hash("host-token")),new("viewer-a","viewer",Hash("viewer-token"))],Ice:ice);
        var hub=new SessionHub(settings);
        var host=hub.Register(Message(new{type="register",deviceId="host-a",token="host-token"}),new Socket());Read(host);
        var viewer=hub.Register(Message(new{type="register",deviceId="viewer-a",token="viewer-token"}),new Socket());Read(viewer);
        hub.Handle(viewer,Message(new{type="request",hostId="host-a"}));var request=Read(host);Read(viewer);
        hub.Handle(host,Message(new{type="approve",sessionId=request.GetProperty("sessionId").GetString()}));
        Assert.True(host.Outbound.Reader.TryRead(out var hostText));Assert.True(viewer.Outbound.Reader.TryRead(out var viewerText));
        foreach(var text in new[]{hostText!,viewerText!}) {
            Assert.DoesNotContain(ice.TurnSecret,text);
            using var document=JsonDocument.Parse(text);var servers=document.RootElement.GetProperty("iceServers");
            Assert.Equal(2,servers.GetArrayLength());
            Assert.Equal("stun:stun.example.com:3478",servers[0].GetProperty("url").GetString());
            Assert.Equal("turn:turn.example.com:3478?transport=udp",servers[1].GetProperty("url").GetString());
            Assert.False(string.IsNullOrEmpty(servers[1].GetProperty("username").GetString()));
            Assert.Equal(20,Convert.FromBase64String(servers[1].GetProperty("password").GetString()!).Length);
        }
    }
    [Fact] public void StunOnlyApprovalRequiresHostConsentAndHasNoTurnCredentials() {
        var settings=new ServerSettings(8443,"unused","unused",[new("host-a","host",Hash("host-token")),new("viewer-a","viewer",Hash("viewer-token"))],
            Ice:new IceSettings(["stun:stun.example.com:3478"],[],""));
        ServerConfiguration.Validate(settings);
        var hub=new SessionHub(settings);
        var host=hub.Register(Message(new{type="register",deviceId="host-a",token="host-token"}),new Socket());Read(host);
        var viewer=hub.Register(Message(new{type="register",deviceId="viewer-a",token="viewer-token"}),new Socket());Read(viewer);
        hub.Handle(viewer,Message(new{type="request",hostId="host-a"}));var request=Read(host);var pending=Read(viewer);
        Assert.False(request.TryGetProperty("iceServers",out _));Assert.False(pending.TryGetProperty("iceServers",out _));
        Assert.False(viewer.Outbound.Reader.TryRead(out _));
        hub.Handle(host,Message(new{type="approve",sessionId=request.GetProperty("sessionId").GetString()}));
        foreach(var peer in new[]{host,viewer}) {
            var approval=Read(peer);Assert.Equal("view-only",approval.GetProperty("permission").GetString());
            var servers=approval.GetProperty("iceServers");Assert.Equal(1,servers.GetArrayLength());
            Assert.Equal("stun:stun.example.com:3478",servers[0].GetProperty("url").GetString());
            Assert.False(servers[0].TryGetProperty("username",out _));Assert.False(servers[0].TryGetProperty("password",out _));
        }
    }
    [Theory]
    [InlineData("stun:stun.example.com:3478", "", true)]
    [InlineData("stun:stun.example.com:3478", "unused-secret", false)]
    [InlineData("stun:stun.example.com:0", "", false)]
    [InlineData("stun:stun.example.com:65536", "", false)]
    [InlineData("stun:stun.example.com:3478?transport=tcp", "", false)]
    [InlineData("stuns:stun.example.com:5349", "", false)]
    public void StunOnlyValidationRejectsUnsupportedOrAmbiguousConfiguration(string url,string secret,bool valid) {
        var settings=new ServerSettings(8443,"unused","unused",[],Ice:new IceSettings([url],[],secret));
        if(valid)ServerConfiguration.Validate(settings);else Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(settings));
    }
    [Fact] public void EmptyIceEndpointsAreRejected() {
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],Ice:new IceSettings([],[],""))));
    }
    private static ServerSettings IceSettingsForLongSession(int sessionSeconds,int credentialSeconds)=>
        new(8443,"unused","unused",[new("host-a","host",Hash("host-token")),new("viewer-a","viewer",Hash("viewer-token"))],SessionSeconds:sessionSeconds,
            Ice:new IceSettings([],["turn:turn.example.com:3478?transport=udp"],"TOPSECRET-"+new string('x',40),"nova.example.com",credentialSeconds));
    private static (SessionHub Hub,Peer Host,Peer Viewer,string SessionId) ApprovedPair(ServerSettings settings) {
        var hub=new SessionHub(settings);
        var host=hub.Register(Message(new{type="register",deviceId="host-a",token="host-token"}),new Socket());Read(host);
        var viewer=hub.Register(Message(new{type="register",deviceId="viewer-a",token="viewer-token"}),new Socket());Read(viewer);
        hub.Handle(viewer,Message(new{type="request",hostId="host-a"}));var request=Read(host);Read(viewer);
        var sessionId=request.GetProperty("sessionId").GetString()!;
        hub.Handle(host,Message(new{type="approve",sessionId}));
        return (hub,host,viewer,sessionId);
    }
    [Fact] public void TurnCredentialsCoverTheWholeAuthorizedLongSession() {
        var now=DateTimeOffset.UtcNow;
        var ice=new IceSettings([],["turn:turn.example.com:3478?transport=udp"],new string('s',48),"nova.example.com",3600);
        // The allocation refresh issued by libjuice minutes into the session must
        // still authenticate: the credential expires with the session, not at 600 s.
        var issued=TurnCredentials.Issue(ice,"host-a.0123456789abcdef",now.AddSeconds(3600));
        Assert.True(issued.Expires>=now.AddSeconds(3595),"credential must remain valid for the whole authorized session");
        Assert.True(issued.Expires<=now.AddSeconds(3601),"credential must not outlive the authorized session");
        Assert.InRange((issued.Expires-now).TotalSeconds,3595,3601);
        var shortSession=TurnCredentials.Issue(ice,"viewer-a.0123456789abcdef",now.AddSeconds(60));
        Assert.InRange((shortSession.Expires-now).TotalSeconds,0,61);
    }
    [Fact] public void LongSessionApprovalBindsTurnCredentialsToSessionExpiry() {
        var settings=IceSettingsForLongSession(3600,3600);
        ServerConfiguration.Validate(settings);
        var (_,host,viewer,sessionId)=ApprovedPair(settings);
        foreach(var peer in new[]{host,viewer}) {
            var approved=Read(peer);
            var sessionExpiry=approved.GetProperty("expires").GetDateTimeOffset().ToUnixTimeSeconds();
            foreach(var server in approved.GetProperty("iceServers").EnumerateArray()) {
                if(!server.TryGetProperty("username",out var user))continue;
                var username=user.GetString()!;
                var credentialExpiry=long.Parse(username[..username.IndexOf(':')]);
                Assert.Equal(sessionExpiry,credentialExpiry);
                Assert.EndsWith("."+sessionId[..16],username);
            }
        }
    }
    [Fact] public void TurnCredentialLifetimeMustCoverTheConfiguredSession() {
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(IceSettingsForLongSession(3600,600)));
        ServerConfiguration.Validate(IceSettingsForLongSession(3600,3600));
        ServerConfiguration.Validate(IceSettingsForLongSession(300,600));
    }
    [Fact] public void ResumeReissuesTurnCredentialsForIceReconnection() {
        var settings=IceSettingsForLongSession(3600,3600);
        var (hub,host,viewer,sessionId)=ApprovedPair(settings);
        var firstHost=Read(host);var firstViewer=Read(viewer);
        var firstNonce=firstHost.GetProperty("nonce").GetString()!;
        var sessionExpiry=firstHost.GetProperty("expires").GetDateTimeOffset();
        Assert.Equal(firstNonce,firstViewer.GetProperty("nonce").GetString());
        hub.Disconnect(host,allowResume:true);
        var suspended=Read(viewer);
        Assert.Equal("suspended",suspended.GetProperty("type").GetString());
        var reconnected=hub.Register(Message(new{type="register",deviceId="host-a",token="host-token"}),new Socket());Read(reconnected);
        hub.Handle(viewer,Message(new{type="resume",sessionId,nonce=firstNonce}));
        hub.Handle(reconnected,Message(new{type="resume",sessionId,nonce=firstNonce}));
        var resumedHost=Read(reconnected);var resumedViewer=Read(viewer);
        foreach(var resumed in new[]{resumedHost,resumedViewer}) {
            Assert.True(resumed.GetProperty("resumed").GetBoolean());
            Assert.NotEqual(firstNonce,resumed.GetProperty("nonce").GetString());
            // Re-ICE receives credentials for the same authorized session, not an extension.
            Assert.Equal(sessionExpiry,resumed.GetProperty("expires").GetDateTimeOffset());
            var turn=resumed.GetProperty("iceServers").EnumerateArray().Single(server=>server.TryGetProperty("username",out _));
            var username=turn.GetProperty("username").GetString()!;
            Assert.Equal(sessionExpiry.ToUnixTimeSeconds(),long.Parse(username[..username.IndexOf(':')]));
        }
    }
    [Fact] public void TurnCredentialsAreIssuedOnlyByApprovalToParticipants() {
        var settings=IceSettingsForLongSession(3600,3600) with {Devices=[new DeviceCredential("host-a","host",Hash("host-token")),new DeviceCredential("viewer-a","viewer",Hash("viewer-token")),new DeviceCredential("viewer-b","viewer",Hash("viewer-b-token"))]};
        var hub=new SessionHub(settings);
        var host=hub.Register(Message(new{type="register",deviceId="host-a",token="host-token"}),new Socket());Read(host);
        var viewer=hub.Register(Message(new{type="register",deviceId="viewer-a",token="viewer-token"}),new Socket());Read(viewer);
        var stranger=hub.Register(Message(new{type="register",deviceId="viewer-b",token="viewer-b-token"}),new Socket());Read(stranger);
        hub.Handle(viewer,Message(new{type="request",hostId="host-a"}));var request=Read(host);var pending=Read(viewer);
        var sessionId=request.GetProperty("sessionId").GetString()!;
        var secret=settings.Ice!.TurnSecret;
        Assert.DoesNotContain("iceServers",request.GetRawText());
        Assert.DoesNotContain("iceServers",pending.GetRawText());
        Assert.DoesNotContain(secret,request.GetRawText());
        Assert.DoesNotContain(secret,pending.GetRawText());
        hub.Handle(host,Message(new{type="approve",sessionId}));
        var approvedHost=Read(host);Read(viewer);
        var nonce=approvedHost.GetProperty("nonce").GetString()!;
        Assert.DoesNotContain(secret,approvedHost.GetRawText());
        // A device outside the session cannot consume or extend its credentials.
        Assert.Throws<ProtocolException>(()=>hub.Handle(stranger,Message(new{type="resume",sessionId,nonce})));
        hub.Handle(viewer,Message(new{type="disconnect",sessionId,nonce}));
        Assert.Equal("ended",Read(host).GetProperty("type").GetString());
        Assert.Equal("ended",Read(viewer).GetProperty("type").GetString());
        Assert.Throws<ProtocolException>(()=>hub.Handle(viewer,Message(new{type="resume",sessionId,nonce})));
    }
    [Fact] public void PresenceTracksOnlyRegisteredHosts() {        var directory=new DesktopDirectory();
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);var host=Enroll(directory,key);
        var hub=new SessionHub(new ServerSettings(8443,"unused","unused",[],EnableDesktopEnrollment:true,AllowLegacyCredentials:false),directory);
        Assert.False(hub.HostOnline(host.DeviceId));
        var peer=hub.Register(Message(new{type="register",deviceId=host.HostDeviceId,token=host.HostToken}),new Socket());Read(peer);
        Assert.True(hub.HostOnline(host.DeviceId));
        hub.Disconnect(peer);
        Assert.False(hub.HostOnline(host.DeviceId));
    }
    [Fact] public void RevokingViewerDeviceClosesEveryTabConnection() {
        var directory=new DesktopDirectory();
        using var hostKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var viewerKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var host=Enroll(directory,hostKey);var viewer=Enroll(directory,viewerKey);
        var hub=new SessionHub(new ServerSettings(8443,"unused","unused",[],EnableDesktopEnrollment:true,AllowLegacyCredentials:false,MaxSessionsPerViewer:2),directory);
        var hostPeer=hub.Register(Message(new{type="register",deviceId=host.HostDeviceId,token=host.HostToken}),new Socket());Read(hostPeer);
        var tabs=Enumerable.Range(0,2).Select(_=>{var tab=hub.Register(Message(new{type="register",deviceId=viewer.ViewerDeviceId,token=viewer.ViewerToken}),new Socket());Read(tab);return tab;}).ToArray();
        hub.Handle(tabs[0],Message(new{type="request",hostId=host.HostDeviceId,password=host.TemporaryPassword}));Read(hostPeer);Read(tabs[0]);
        hub.RevokeDevice(viewer.DeviceId);
        Assert.Equal("credentials-rotated",Read(hostPeer).GetProperty("reason").GetString());
        Assert.Equal(1,hub.PeerCount);Assert.Equal(0,hub.SessionCount);
        Assert.Throws<ProtocolException>(()=>hub.Handle(tabs[1],Message(new{type="request",hostId=host.HostDeviceId,password=host.TemporaryPassword})));
    }
    [Fact] public void UnsafeServerSettingsAreRejected() {
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"","",[],BehindProxy:true)));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"","",[],BehindProxy:true,TrustedProxies:["127.0.0.1"],ListenAddress:"0.0.0.0")));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"","",[],EnableDesktopEnrollment:true,AllowLegacyCredentials:true)));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],Ice:new IceSettings([],["turn:turn.example.com:3478?transport=tcp"],new string('s',48)))));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],Ice:new IceSettings([],["turn:turn.example.com:3478"],"short"))));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],StateDirectory:"relative/path")));
    }
    [Fact] public void UnsafeServerSettingsThatAreValidPass() {
        ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],BehindProxy:true,TrustedProxies:["127.0.0.1"],ListenAddress:"127.0.0.1",StateDirectory:System.IO.Path.Combine(System.IO.Path.GetTempPath(),"3tview-state"),SignedEndpointFile:System.IO.Path.Combine(System.IO.Path.GetTempPath(),"endpoint.json"),Ice:new IceSettings(["stun:stun.example.com:3478"],["turn:turn.example.com:3478?transport=udp"],new string('s',48))));
    }
    [Fact] public void SignedEndpointRoundTripsAndRejectsTampering() {
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now=DateTimeOffset.UtcNow;
        var payload=new EndpointPayload("wss://signal.example.com/ws",[new string('a',64),new string('b',64)],"production",now.AddDays(-1),now.AddDays(300),7);
        var document=EndpointBootstrap.Sign(payload,key);
        var publicKey=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        Assert.True(EndpointBootstrap.TryVerify(document,publicKey,now,out var verified,out _));
        Assert.Equal(7,verified!.Serial);
        // Mutate a pin inside a still-valid JSON payload: the signature must fail.
        var signed=JsonSerializer.Deserialize<SignedEndpoint>(document,EndpointBootstrap.Json)!;
        var json=Encoding.UTF8.GetString(Convert.FromBase64String(signed.Payload)).Replace(new string('a',64),new string('c',64));
        var tampered=JsonSerializer.Serialize(new SignedEndpoint(Convert.ToBase64String(Encoding.UTF8.GetBytes(json)),signed.Signature),EndpointBootstrap.Json);
        Assert.False(EndpointBootstrap.TryVerify(tampered,publicKey,now,out _,out _));
        using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.False(EndpointBootstrap.TryVerify(document,Convert.ToBase64String(other.ExportSubjectPublicKeyInfo()),now,out _,out _));
        Assert.False(EndpointBootstrap.TryValidate(payload with{NotAfter=now.AddDays(-1)},now,out _));
        Assert.False(EndpointBootstrap.TryValidate(payload with{Url="wss://127.0.0.1:8443/ws"},now,out _));
        Assert.False(EndpointBootstrap.TryValidate(payload with{Url="ws://signal.example.com/ws"},now,out _));
        Assert.False(EndpointBootstrap.TryValidate(payload with{Pins=new[]{new string('a',64),new string('a',64)}},now,out _));
        Assert.False(EndpointBootstrap.TryValidate(payload with{Pins=Enumerable.Range(0,5).Select(i=>new string((char)('a'+i),64)).ToArray()},now,out _));
        Assert.True(EndpointBootstrap.TryValidate(payload with{Environment="staging"},now,out _));
    }
}
