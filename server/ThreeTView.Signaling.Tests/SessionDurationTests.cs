using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;

// Protocol fixtures only: no real Host approval, capture, media or SendInput.
// Advancing this clock is NOT a long-duration video/resource benchmark.
public sealed class SessionDurationTests {
    private const string Token="duration-contract-fixture-only";
    private const string HostId="duration-host_h",ViewerId="duration-viewer_v";
    private static JsonElement M(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static JsonElement Read(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var text));return JsonDocument.Parse(text!).RootElement.Clone();}
    private static ServerSettings Settings(int seconds=600)=>new(8443,"unused","unused",new[]{
        new DeviceCredential(HostId,"host",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token)))),
        new DeviceCredential(ViewerId,"viewer",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token))))},SessionSeconds:seconds);
    private sealed class Clock:TimeProvider {
        private DateTimeOffset now=new(2026,11,12,0,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>now;
        public void Advance(int seconds)=>now=now.AddSeconds(seconds);
    }
    private static (SessionHub Hub,Clock Clock,Peer Host,Peer Viewer) Fixture(){
        var clock=new Clock();var hub=new SessionHub(Settings(),timeProvider:clock);
        var host=hub.Register(M(new{type="register",deviceId=HostId,token=Token}),new Socket());Read(host);
        var viewer=hub.Register(M(new{type="register",deviceId=ViewerId,token=Token}),new Socket());Read(viewer);
        return (hub,clock,host,viewer);
    }
    private static string Request(SessionHub hub,Peer host,Peer viewer){
        hub.Handle(viewer,M(new{type="request",hostId=HostId}));var id=Read(host).GetProperty("sessionId").GetString()!;
        Assert.Equal("pending",Read(viewer).GetProperty("type").GetString());return id;
    }
    private static JsonElement Grant(SessionHub hub,Peer host,Peer viewer){
        var id=Request(hub,host,viewer);hub.Handle(host,M(new{type="approve",sessionId=id,permission="view-only"}));
        var grant=Read(host);Read(viewer);return grant;
    }
    private static void Ended(Peer peer,string reason){var value=Read(peer);Assert.Equal("ended",value.GetProperty("type").GetString());Assert.Equal(reason,value.GetProperty("reason").GetString());}

    [Fact] public void RepeatedResumeRotatesNonceButNeverExtendsOriginalAuthorization(){
        var (hub,clock,host,viewer)=Fixture();try{
            var grant=Grant(hub,host,viewer);var expiry=grant.GetProperty("expires").GetDateTimeOffset();
            Assert.Equal(clock.GetUtcNow().AddSeconds(600),expiry);
            for(int i=0;i<4;i++){
                clock.Advance(120);var nonce=grant.GetProperty("nonce").GetString();var id=grant.GetProperty("sessionId").GetString();
                hub.Handle(host,M(new{type="suspend",sessionId=id,nonce}));Read(host);Read(viewer);
                hub.Handle(host,M(new{type="resume",sessionId=id,nonce}));hub.Handle(viewer,M(new{type="resume",sessionId=id,nonce}));
                grant=Read(host);Read(viewer);
                Assert.NotEqual(nonce,grant.GetProperty("nonce").GetString());Assert.Equal(expiry,grant.GetProperty("expires").GetDateTimeOffset());
                Assert.Equal(600000-(i+1)*120000,grant.GetProperty("validForMs").GetInt64());
            }
            clock.Advance(120);hub.Expire();Ended(host,"expired");Ended(viewer,"expired");Assert.Equal(0,hub.SessionCount);
            Assert.Throws<ProtocolException>(()=>hub.Handle(viewer,M(new{type="resume",sessionId=grant.GetProperty("sessionId").GetString(),nonce=grant.GetProperty("nonce").GetString()})));
        }finally{hub.Close();}
    }
    [Theory][InlineData(5)][InlineData(15)][InlineData(25)][InlineData(60)][InlineData(89)][InlineData(90)]
    public void NetworkInterruptionUsesBoundedTwoPeerResume(int seconds){
        var (hub,clock,host,viewer)=Fixture();try{
            var grant=Grant(hub,host,viewer);
            var id=grant.GetProperty("sessionId").GetString();
            var nonce=grant.GetProperty("nonce").GetString();
            hub.Disconnect(viewer,allowResume:true);Read(host);
            hub.Handle(host,M(new{type="resume",sessionId=id,nonce}));
            clock.Advance(seconds);hub.Expire();
            viewer=hub.Register(M(new{type="register",deviceId=ViewerId,token=Token}),new Socket());Read(viewer);
            var resume=M(new{type="resume",sessionId=id,nonce});
            if(seconds==90){
                Ended(host,"reconnect-timeout");Assert.Throws<ProtocolException>(()=>hub.Handle(viewer,resume));return;
            }
            Assert.Equal("heartbeat",Read(host).GetProperty("type").GetString());
            hub.Handle(viewer,resume);
            foreach(var peer in new[]{host,viewer}){
                var next=Read(peer);
                Assert.Equal(id,next.GetProperty("sessionId").GetString());
                Assert.NotEqual(nonce,next.GetProperty("nonce").GetString());
                Assert.Equal(grant.GetProperty("expires").GetDateTimeOffset(),next.GetProperty("expires").GetDateTimeOffset());
            }
        }finally{hub.Close();}
    }
    [Fact] public void AuthorizationExpiryWinsOverLongerReconnectGrace(){
        var (hub,clock,host,viewer)=Fixture();try{
            var grant=Grant(hub,host,viewer);clock.Advance(590);
            hub.Handle(host,M(new{type="suspend",sessionId=grant.GetProperty("sessionId").GetString(),nonce=grant.GetProperty("nonce").GetString()}));Read(host);Read(viewer);
            clock.Advance(10);hub.Expire();Ended(host,"expired");Ended(viewer,"expired");Assert.Equal(0,hub.SessionCount);
        }finally{hub.Close();}
    }
    [Fact] public void ExplicitDisconnectCannotResumeEvenAfterEightHoursAndNewRequestNeedsConsent(){
        var (hub,clock,host,viewer)=Fixture();try{
            var grant=Grant(hub,host,viewer);var id=grant.GetProperty("sessionId").GetString();var nonce=grant.GetProperty("nonce").GetString();
            hub.Handle(viewer,M(new{type="disconnect",sessionId=id,nonce}));Ended(host,"peer-disconnected");Ended(viewer,"peer-disconnected");
            clock.Advance(8*3600);hub.Expire();Read(host);Read(viewer);Assert.Equal(0,hub.SessionCount);
            Assert.Throws<ProtocolException>(()=>hub.Handle(host,M(new{type="resume",sessionId=id,nonce})));
            var next=Request(hub,host,viewer);Assert.NotEqual(id,next);Assert.False(host.Outbound.Reader.TryRead(out _));Assert.False(viewer.Outbound.Reader.TryRead(out _));
        }finally{hub.Close();}
    }
    [Fact] public void RevocationIsTerminalAndPendingRequestsExpireWithoutGrant(){
        var (hub,clock,host,viewer)=Fixture();try{
            var pending=Request(hub,host,viewer);clock.Advance(30);hub.Expire();Ended(host,"expired");Ended(viewer,"expired");Read(host);Read(viewer);
            Assert.Throws<ProtocolException>(()=>hub.Handle(host,M(new{type="approve",sessionId=pending})));
            var grant=Grant(hub,host,viewer);hub.RevokeDevice("duration-host");Ended(host,"credentials-rotated");Ended(viewer,"credentials-rotated");
            clock.Advance(8*3600);Assert.Equal(0,hub.SessionCount);
            Assert.Throws<ProtocolException>(()=>hub.Handle(viewer,M(new{type="resume",sessionId=grant.GetProperty("sessionId").GetString(),nonce=grant.GetProperty("nonce").GetString()})));
        }finally{hub.Close();}
    }
    [Fact] public void ExistingTenMinuteConfigurationRemainsValid()=>ServerConfiguration.Validate(Settings());
    [Fact] public void FiveHourConfigurationIsValid()=>ServerConfiguration.Validate(Settings(18000));
    [Theory][InlineData(0)][InlineData(-1)][InlineData(18001)]
    public void UnsupportedLifetimeCannotSilentlyBecomeUnlimited(int seconds){
        var error=Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Settings(seconds)));
        Assert.Contains("lifetime",error.Message,StringComparison.OrdinalIgnoreCase);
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
