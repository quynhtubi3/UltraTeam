using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class PasswordAccessTests {
    private static JsonElement M(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static JsonElement Take(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var wire));return JsonDocument.Parse(wire!).RootElement.Clone();}
    private sealed class Fixture:IDisposable {
        private readonly string root=Path.Combine(Path.GetTempPath(),"3tview-password-access-"+Guid.NewGuid().ToString("N"));
        public DesktopDirectory Directory;public SessionHub Hub;public DesktopEnrollmentReply Host,Viewer;
        public Fixture(bool server=true,bool persistent=true){Directory=new(statePath:persistent?Path.Combine(root,"devices.json"):null);Host=Enroll();Viewer=Enroll();Hub=new(new(8443,"unused","unused",[],EnableDesktopEnrollment:true,AllowLegacyCredentials:false,StateDirectory:root,MaxViewersPerHost:4,MaxSessionsPerViewer:4,ConcurrentControl:true,PasswordAccess:server),Directory);}
        public DesktopEnrollmentReply Enroll(){using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);var challenge=Directory.Begin(new(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));var signature=Convert.ToBase64String(key.SignData(Convert.FromBase64String(challenge.Challenge),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));return Directory.Activate(Directory.Verify(new(challenge.ChallengeId,signature)),true);}
        public Peer RegisterHost(int slot,bool enabled=true,int capability=1){var peer=Hub.Register(M(new{type="register",deviceId=Host.HostDeviceId,token=Host.HostToken,hostPoolProtocol=1,hostSlot=slot,concurrentInputProtocol=1,passwordAccessProtocol=capability,passwordAccessEnabled=enabled,chatProtocol=1,sessionLeaseProtocol=1}),new Socket());Take(peer);return peer;}
        public Peer RegisterViewer(DesktopEnrollmentReply? enrollment=null){var value=enrollment??Viewer;var peer=Hub.Register(M(new{type="register",deviceId=value.ViewerDeviceId,token=value.ViewerToken,concurrentInputProtocol=1,chatProtocol=1,sessionLeaseProtocol=1}),new Socket());Take(peer);return peer;}
        public JsonElement Request(Peer viewer,Peer host,string? password=null){Hub.Handle(viewer,M(new{type="request",hostId=Host.HostDeviceId,password=password??Host.TemporaryPassword}));Take(viewer);return Take(host);}
        public void Dispose(){Hub.Close();if(System.IO.Directory.Exists(root))System.IO.Directory.Delete(root,true);}
    }
    [Theory][InlineData(true,true,true,true)][InlineData(false,true,true,false)][InlineData(true,false,true,false)][InlineData(true,true,false,false)]
    public void ProofNeedsOperatorPolicyHostOptInAndPersistentState(bool server,bool hostEnabled,bool persistent,bool expected){using var f=new Fixture(server,persistent);var host=f.RegisterHost(0,hostEnabled);var viewer=f.RegisterViewer();var request=f.Request(viewer,host);Assert.Equal(expected,request.GetProperty("passwordAccessAuthorized").GetBoolean());Assert.False(host.Outbound.Reader.TryRead(out _));Assert.False(viewer.Outbound.Reader.TryRead(out _));}
    [Fact] public void RejectionForCapableViewerDoesNotReachHostOrPermitSecondGuess(){
        using var f=new Fixture();var host=f.RegisterHost(0);var viewer=f.RegisterViewer();
        f.Hub.Handle(viewer,M(new{type="request",hostId=f.Host.HostDeviceId,password="0000",pairResultProtocol=1}));
        var reply=Take(viewer);
        Assert.Equal("pair-rejected",reply.GetProperty("type").GetString());
        Assert.Single(reply.EnumerateObject());
        Assert.Throws<ProtocolException>(()=>f.Request(viewer,host));
        Assert.False(host.Outbound.Reader.TryRead(out _));
    }
    [Fact] public void RejectionDetailSeparatesWrongPasswordAndCooldown(){
        using var f=new Fixture();var host=f.RegisterHost(0);
        for(int i=0;i<6;i++){
            var viewer=f.RegisterViewer(f.Enroll());
            f.Hub.Handle(viewer,M(new{type="request",hostId=f.Host.HostDeviceId,password=i==5?f.Host.TemporaryPassword:(f.Host.TemporaryPassword=="2345"?"3456":"2345"),pairResultProtocol=1,pairReason=true}));
            var reply=Take(viewer);
            Assert.Equal(i==5?"cooldown":"incorrect",reply.GetProperty("reason").GetString());
            Assert.Equal(2,reply.EnumerateObject().Count());
            Assert.False(host.Outbound.Reader.TryRead(out _));
        }
    }
    [Fact] public void WrongPasswordNeverReachesHostAndLockoutIsHostWide(){using var f=new Fixture();var host=f.RegisterHost(0);for(int i=0;i<5;i++){var viewer=f.RegisterViewer(f.Enroll());Assert.Throws<ProtocolException>(()=>f.Request(viewer,host,"0000"));Assert.False(host.Outbound.Reader.TryRead(out _));}var valid=f.RegisterViewer();Assert.Throws<ProtocolException>(()=>f.Request(valid,host));Assert.False(host.Outbound.Reader.TryRead(out _));}
    [Fact] public void CapabilityCannotBeEnabledWithoutVersionOrForViewer(){using var f=new Fixture();Assert.Throws<ProtocolException>(()=>f.RegisterHost(0,true,0));Assert.Throws<ProtocolException>(()=>f.Hub.Register(M(new{type="register",deviceId=f.Viewer.ViewerDeviceId,token=f.Viewer.ViewerToken,passwordAccessProtocol=1,passwordAccessEnabled=true}),new Socket()));}
    [Fact] public void FourPasswordAuthenticatedGrantsKeepIdentityAndRevocationIsTerminal(){
        using var f=new Fixture();var hosts=Enumerable.Range(0,4).Select(i=>f.RegisterHost(i)).ToArray();var viewers=new List<Peer>();var grants=new List<JsonElement>();
        for(int i=0;i<4;i++){var viewer=f.RegisterViewer(i==0?null:f.Enroll());viewers.Add(viewer);var request=f.Request(viewer,hosts[i]);Assert.True(request.GetProperty("passwordAccessAuthorized").GetBoolean());f.Hub.Handle(hosts[i],M(new{type="approve",sessionId=request.GetProperty("sessionId").GetString(),permission="view-control",chatAllowed=true}));var grant=Take(hosts[i]);Take(viewer);Assert.True(grant.GetProperty("concurrentControl").GetBoolean());Assert.Equal("view-control",grant.GetProperty("permission").GetString());Assert.Equal(viewer.Id,grant.GetProperty("viewerId").GetString());grants.Add(grant);}
        f.Hub.Handle(hosts[1],M(new{type="disconnect",sessionId=grants[1].GetProperty("sessionId").GetString(),nonce=grants[1].GetProperty("nonce").GetString()}));Take(hosts[1]);Take(viewers[1]);Assert.Equal(3,f.Hub.SessionCount);
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(viewers[1],M(new{type="resume",sessionId=grants[1].GetProperty("sessionId").GetString(),nonce=grants[1].GetProperty("nonce").GetString()})));
    }
    private sealed class Socket:WebSocket {
        public override WebSocketCloseStatus? CloseStatus=>null;public override string? CloseStatusDescription=>null;public override WebSocketState State=>WebSocketState.Open;public override string? SubProtocol=>null;public override void Abort(){}public override void Dispose(){}
        public override Task CloseAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;public override Task CloseOutputAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte>b,CancellationToken c)=>throw new NotSupportedException();public override Task SendAsync(ArraySegment<byte>b,WebSocketMessageType t,bool e,CancellationToken c)=>Task.CompletedTask;
    }
}
