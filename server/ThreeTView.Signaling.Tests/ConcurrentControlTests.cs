using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class ConcurrentControlTests {
    private const string Token="concurrent-input-fixture-only";
    private static JsonElement M(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static JsonElement Take(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var wire));return JsonDocument.Parse(wire!).RootElement.Clone();}
    private sealed class Clock:TimeProvider {private DateTimeOffset now=new(2026,11,18,0,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>now;public void Advance(int seconds)=>now=now.AddSeconds(seconds);}
    private sealed class Fixture:IDisposable {
        public SessionHub Hub;public Peer[] Hosts,Viewers;
        public Clock Clock=new();private bool renewable;
        public Fixture(bool enabled=true,int hostCapability=1,int viewerCapability=1,bool renewable=false){
            this.renewable=renewable;
            var devices=Enumerable.Range(0,5).Select(i=>new DeviceCredential(i==0?"concurrent-host":"viewer-"+i,i==0?"host":"viewer",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token))))).ToArray();
            Hub=new(new(8443,"unused","unused",devices,SessionSeconds:60,MaxViewersPerHost:4,ConcurrentControl:enabled,RenewableSessions:renewable),timeProvider:Clock);
            Hosts=Enumerable.Range(0,4).Select(slot=>Register(true,slot,hostCapability)).ToArray();
            Viewers=Enumerable.Range(0,4).Select(slot=>Register(false,slot,viewerCapability)).ToArray();
        }
        public Peer Register(bool host,int slot,int capability=1){var message=host?M(new{type="register",deviceId="concurrent-host",token=Token,hostPoolProtocol=1,hostSlot=slot,concurrentInputProtocol=capability,sessionLeaseProtocol=1}):M(new{type="register",deviceId="viewer-"+(slot+1),token=Token,concurrentInputProtocol=capability,sessionLeaseProtocol=1});var peer=Hub.Register(message,new Socket());Take(peer);return peer;}
        public string Request(int slot){Hub.Handle(Viewers[slot],M(new{type="request",hostId="concurrent-host"}));var id=Take(Hosts[slot]).GetProperty("sessionId").GetString()!;Take(Viewers[slot]);return id;}
        public JsonElement Approve(int slot,string id,string permission="view-control"){Hub.Handle(Hosts[slot],M(new{type="approve",sessionId=id,permission,renewable}));var grant=Take(Hosts[slot]);if(grant.GetProperty("type").GetString()=="approved")Take(Viewers[slot]);return grant;}
        public void Dispose()=>Hub.Close();
    }
    [Fact] public void FourIndependentManualGrantsAndIsolatedRevocation(){
        using var f=new Fixture();var ids=new string[4];var grants=new JsonElement[4];
        for(int i=0;i<4;++i){ids[i]=f.Request(i);Assert.False(f.Viewers[i].Outbound.Reader.TryRead(out _));grants[i]=f.Approve(i,ids[i]);Assert.Equal("view-control",grants[i].GetProperty("permission").GetString());Assert.True(grants[i].GetProperty("concurrentControl").GetBoolean());}
        Assert.Equal(4,f.Hub.SessionCount);
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Hosts[1],M(new{type="disconnect",sessionId=ids[0],nonce=grants[0].GetProperty("nonce").GetString()})));
        f.Hub.Handle(f.Hosts[1],M(new{type="disconnect",sessionId=ids[1],nonce=grants[1].GetProperty("nonce").GetString()}));Take(f.Hosts[1]);Take(f.Viewers[1]);Assert.Equal(3,f.Hub.SessionCount);
        Assert.False(f.Viewers[0].Outbound.Reader.TryRead(out _));Assert.False(f.Viewers[2].Outbound.Reader.TryRead(out _));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewers[1],M(new{type="resume",sessionId=ids[1],nonce=grants[1].GetProperty("nonce").GetString()})));
    }
    [Theory][InlineData(false,1,1)][InlineData(true,0,1)][InlineData(true,1,0)]
    public void MissingOperatorOrPeerSupportRetainsExclusiveControl(bool enabled,int hostCapability,int viewerCapability){
        using var f=new Fixture(enabled,hostCapability,viewerCapability);var first=f.Approve(0,f.Request(0));Assert.False(first.GetProperty("concurrentControl").GetBoolean());
        var second=f.Request(1);Assert.Equal("control-unavailable",f.Approve(1,second).GetProperty("type").GetString());
        var view=f.Approve(1,second,"view-only");Assert.False(view.GetProperty("concurrentControl").GetBoolean());Assert.Equal("view-only",view.GetProperty("permission").GetString());
    }
    [Fact] public void InvalidCapabilitiesAndUnapprovedMessagesAreRejected(){
        using var f=new Fixture();Assert.Throws<ProtocolException>(()=>f.Hub.Register(M(new{type="register",deviceId="viewer-1",token=Token,concurrentInputProtocol=2}),new Socket()));
        var pending=f.Request(0);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewers[0],M(new{type="approve",sessionId=pending,permission="view-control"})));
        Assert.False(f.Viewers[0].Outbound.Reader.TryRead(out _));
    }
    [Fact] public void DeploymentFlagRequiresPersistentEnrollmentAndExcludesHandoff(){
        var insecure=new ServerSettings(8443,"unused","unused",[],ConcurrentControl:true,MaxViewersPerHost:4);
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(insecure));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(insecure with{EnableDesktopEnrollment=true,AllowLegacyCredentials=false,StateDirectory="unused",LiveControlHandoff=true}));
    }
    [Theory][InlineData(1)][InlineData(0)] public void RenewalKeepsConcurrentGrantOnlyWithFreshCapablePeers(int resumedCapability){
        using var f=new Fixture(renewable:true);var grant=f.Approve(0,f.Request(0));f.Approve(1,f.Request(1));
        var id=grant.GetProperty("sessionId").GetString();var nonce=grant.GetProperty("nonce").GetString();
        f.Hub.Handle(f.Hosts[0],M(new{type="format",sessionId=id,nonce,width=1280,height=720,fps=30,profile="42e01f"}));Take(f.Viewers[0]);
        string Sdp(string value)=>"a=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat(value,32))+"\r\n";
        f.Hub.Handle(f.Hosts[0],M(new{type="sdp",sessionId=id,nonce,kind="offer",sdp=Sdp("AA")}));Take(f.Viewers[0]);
        f.Hub.Handle(f.Viewers[0],M(new{type="sdp",sessionId=id,nonce,kind="answer",sdp=Sdp("BB")}));Take(f.Hosts[0]);
        f.Clock.Advance(40);f.Hub.Handle(f.Hosts[0],M(new{type="renew",sessionId=id,nonce}));Take(f.Hosts[0]);Take(f.Viewers[0]);
        f.Hub.Disconnect(f.Hosts[0],true);f.Hub.Disconnect(f.Viewers[0],true);f.Hosts[0]=f.Register(true,0);f.Viewers[0]=f.Register(false,0,resumedCapability);
        f.Hub.Handle(f.Hosts[0],M(new{type="resume",sessionId=id,nonce}));Assert.False(f.Hosts[0].Outbound.Reader.TryRead(out _));
        if(resumedCapability==0){Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewers[0],M(new{type="resume",sessionId=id,nonce})));return;}
        f.Hub.Handle(f.Viewers[0],M(new{type="resume",sessionId=id,nonce}));var renewed=Take(f.Hosts[0]);Take(f.Viewers[0]);
        Assert.True(renewed.GetProperty("concurrentControl").GetBoolean());Assert.Equal("view-control",renewed.GetProperty("permission").GetString());Assert.Equal(1,renewed.GetProperty("leaseGeneration").GetInt64());Assert.NotEqual(nonce,renewed.GetProperty("nonce").GetString());
        Assert.False(f.Viewers[1].Outbound.Reader.TryRead(out _));
        f.Clock.Advance(61);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewers[0],M(new{type="resume",sessionId=id,nonce=renewed.GetProperty("nonce").GetString()})));
    }
    private sealed class Socket:WebSocket {
        public override WebSocketCloseStatus? CloseStatus=>null;public override string? CloseStatusDescription=>null;public override WebSocketState State=>WebSocketState.Open;public override string? SubProtocol=>null;
        public override void Abort(){}public override void Dispose(){}
        public override Task CloseAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> b,CancellationToken c)=>throw new NotSupportedException();
        public override Task SendAsync(ArraySegment<byte> b,WebSocketMessageType t,bool e,CancellationToken c)=>Task.CompletedTask;
    }
}
