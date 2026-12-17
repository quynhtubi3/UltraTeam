using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class AuthorizationTests {
    private const string Token="test-only-domain-fixture-not-a-deployed-credential";
    private static JsonElement Message(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private sealed class Fixture {
        public SessionHub Hub {get;}
        public Peer Host {get;}
        public Peer Viewer {get;}
        public Fixture(int pending=30,int session=300) {
            var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token)));
            Hub=new(new(8443,"unused","unused",[new("host","host",hash),new("viewer","viewer",hash),new("other","viewer",hash)],pending,session));
            Host=Register("host");Viewer=Register("viewer");Read(Host);Read(Viewer);
        }
        public Peer Register(string id)=>Hub.Register(Message(new{type="register",deviceId=id,token=Token,chatProtocol=1}),new Socket());
        public string Request(){Hub.Handle(Viewer,Message(new{type="request",hostId="host"}));var request=Read(Host);Read(Viewer);return request.GetProperty("sessionId").GetString()!;}
        public (string Id,string Nonce) Approve(){var id=Request();Hub.Handle(Host,Message(new{type="approve",sessionId=id}));var approval=Read(Host);Read(Viewer);return(id,approval.GetProperty("nonce").GetString()!);}
    }
    private static JsonElement Read(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var value));return JsonDocument.Parse(value!).RootElement.Clone();}
    [Theory]
    [InlineData("view-only")]
    [InlineData("view-control")]
    public void ChatIsDeniedUnlessHostExplicitlyEnablesIt(string permission){var f=new Fixture();var id=f.Request();f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,permission}));Assert.False(Read(f.Host).GetProperty("chatAllowed").GetBoolean());Assert.False(Read(f.Viewer).GetProperty("chatAllowed").GetBoolean());}
    [Fact] public void ViewerCannotGrantChat(){var f=new Fixture();var id=f.Request();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="approve",sessionId=id,chatAllowed=true})));}
    [Fact] public void MalformedChatPermissionDoesNotPartiallyApprove(){var f=new Fixture();var id=f.Request();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,chatAllowed="yes"})));f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,chatAllowed=true}));Assert.True(Read(f.Host).GetProperty("chatAllowed").GetBoolean());Read(f.Viewer);}
    [Fact] public void ChatGrantResumesOnlyWithFreshNonceAndCannotResumeAfterRevocation(){
        var f=new Fixture();var id=f.Request();f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,chatAllowed=true}));var grant=Read(f.Host);Read(f.Viewer);var nonce=grant.GetProperty("nonce").GetString();
        f.Hub.Disconnect(f.Host,true);Read(f.Viewer);var host=f.Register("host");Read(host);
        f.Hub.Handle(host,Message(new{type="resume",sessionId=id,nonce}));f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce}));var resumed=Read(host);Read(f.Viewer);
        Assert.True(resumed.GetProperty("chatAllowed").GetBoolean());Assert.Equal(grant.GetProperty("expires").GetString(),resumed.GetProperty("expires").GetString());Assert.NotEqual(nonce,resumed.GetProperty("nonce").GetString());var fresh=resumed.GetProperty("nonce").GetString();
        f.Hub.Handle(host,Message(new{type="disconnect",sessionId=id,nonce=fresh}));Read(host);Read(f.Viewer);
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce=fresh})));
    }
    [Fact] public void ChatContentIsNotSupportedOnSignaling(){var f=new Fixture();var(id,nonce)=f.Approve();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="chat",sessionId=id,nonce,text="fixture"})));}
    [Fact] public void ExpiredChatGrantCannotResume(){var f=new Fixture(session:-1);var id=f.Request();f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,chatAllowed=true}));var grant=Read(f.Host);Read(f.Viewer);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce=grant.GetProperty("nonce").GetString()})));f.Hub.Expire();Assert.Equal("expired",Read(f.Viewer).GetProperty("reason").GetString());}
    [Fact] public void ReconnectedLegacyPeerDoesNotReceiveChatEvenWithRetainedConsent(){
        var f=new Fixture();var id=f.Request();f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,chatAllowed=true}));var grant=Read(f.Host);Read(f.Viewer);var nonce=grant.GetProperty("nonce").GetString();
        f.Hub.Disconnect(f.Host,true);Read(f.Viewer);var legacy=f.Hub.Register(Message(new{type="register",deviceId="host",token=Token}),new Socket());Read(legacy);
        f.Hub.Handle(legacy,Message(new{type="resume",sessionId=id,nonce}));f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce}));Assert.False(Read(legacy).GetProperty("chatAllowed").GetBoolean());Assert.False(Read(f.Viewer).GetProperty("chatAllowed").GetBoolean());
    }
    [Fact] public void WrongCredentialRejected(){var f=new Fixture();Assert.Throws<ProtocolException>(()=>f.Hub.Register(Message(new{type="register",deviceId="other",token="incorrect"}),new Socket()));}
    [Fact] public void DuplicateDeviceRejected(){var f=new Fixture();Assert.Throws<ProtocolException>(()=>f.Register("host"));}
    [Fact] public void ViewerCannotApprove(){var f=new Fixture();var id=f.Request();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="approve",sessionId=id})));}
    [Fact] public void ApprovalDefaultsToViewOnlyPermission(){var f=new Fixture();var id=f.Request();f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id}));Assert.Equal("view-only",Read(f.Host).GetProperty("permission").GetString());Assert.Equal("view-only",Read(f.Viewer).GetProperty("permission").GetString());}
    [Fact] public void InvalidPermissionRejected(){var f=new Fixture();var id=f.Request();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,permission="everything"})));}
    [Fact] public void ViewControlPermissionSurvivesResumeGenerations(){
        var f=new Fixture();var id=f.Request();f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id,permission="view-control"}));
        var grant=Read(f.Host);Read(f.Viewer);Assert.Equal("view-control",grant.GetProperty("permission").GetString());
        f.Hub.Disconnect(f.Host,true);Read(f.Viewer);
        var host=f.Register("host");Read(host);var nonce=grant.GetProperty("nonce").GetString();
        f.Hub.Handle(host,Message(new{type="resume",sessionId=id,nonce}));f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce}));
        Assert.Equal("view-control",Read(host).GetProperty("permission").GetString());Read(f.Viewer);
    }
    [Fact] public void MediaNegotiationBeforeApprovalRejected(){var f=new Fixture();var id=f.Request();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="format",sessionId=id,nonce="unknown",width=1280,height=720,fps=30})));}
    [Fact] public void DenialNotifiesBothPeers(){var f=new Fixture();var id=f.Request();f.Hub.Handle(f.Host,Message(new{type="deny",sessionId=id}));Assert.Equal("denied",Read(f.Host).GetProperty("reason").GetString());Assert.Equal("ended",Read(f.Viewer).GetProperty("type").GetString());}
    [Fact] public void SessionNonceRequired(){var f=new Fixture();var(id,_)=f.Approve();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="disconnect",sessionId=id,nonce="wrong"})));}
    [Fact] public void UnrelatedDeviceCannotJoin(){var f=new Fixture();var(id,nonce)=f.Approve();var other=f.Register("other");Read(other);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(other,Message(new{type="disconnect",sessionId=id,nonce})));}
    [Fact] public void ExpiredPendingCannotApprove(){var f=new Fixture(-1);var id=f.Request();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="approve",sessionId=id})));f.Hub.Expire();Assert.Equal("expired",Read(f.Host).GetProperty("reason").GetString());}
    [Fact] public void ActiveExpirationRevokesBoth(){var f=new Fixture(session:-1);f.Approve();f.Hub.Expire();Assert.Equal("expired",Read(f.Viewer).GetProperty("reason").GetString());}
    [Fact] public void DisconnectRevokesSession(){var f=new Fixture();var(id,nonce)=f.Approve();f.Hub.Handle(f.Viewer,Message(new{type="disconnect",sessionId=id,nonce}));Read(f.Host);Read(f.Viewer);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="ice",sessionId=id,nonce,candidate="candidate:test",mid="video"})));}
    [Fact] public void SignalingLossRevokesSession(){var f=new Fixture();f.Approve();f.Hub.Disconnect(f.Host);Assert.Equal("signaling-disconnected",Read(f.Viewer).GetProperty("reason").GetString());}
    [Fact] public void FingerprintCannotChangeWithinApprovedSession(){var f=new Fixture();var(id,nonce)=f.Approve();f.Hub.Handle(f.Host,Message(new{type="format",sessionId=id,nonce,width=1280,height=720,fps=30,profile="42c01f"}));Read(f.Viewer);string sdp="v=0\r\nm=video 9 UDP/TLS/RTP/SAVPF 96\r\na=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat("AB",32))+"\r\n";f.Hub.Handle(f.Host,Message(new{type="sdp",kind="offer",sessionId=id,nonce,sdp}));Read(f.Viewer);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="sdp",kind="offer",sessionId=id,nonce,sdp})));}
    [Fact] public void VideoFormatIsBounded(){var f=new Fixture();var(id,nonce)=f.Approve();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="format",sessionId=id,nonce,width=999999,height=720,fps=30})));}
    [Fact] public void InvalidCodecProfileRejected(){var f=new Fixture();var(id,nonce)=f.Approve();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="format",sessionId=id,nonce,width=1280,height=720,fps=30,profile="broken"})));}
    [Fact] public void ExpirationSurvivesBackloggedParticipant(){var f=new Fixture(session:-1);f.Approve();for(int i=0;i<64;++i)f.Host.Send(new{type="test-only-fill"});f.Hub.Expire();Assert.Equal("expired",Read(f.Viewer).GetProperty("reason").GetString());}
    [Fact] public void ResumeRequiresBothParticipantsAndRotatesNonce(){
        var f=new Fixture();var(id,nonce)=f.Approve();f.Hub.Disconnect(f.Host,true);Assert.Equal("suspended",Read(f.Viewer).GetProperty("type").GetString());
        var host=f.Register("host");Read(host);f.Hub.Handle(host,Message(new{type="resume",sessionId=id,nonce}));Assert.False(host.Outbound.Reader.TryRead(out _));
        f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce}));var grant=Read(host);Read(f.Viewer);Assert.NotEqual(nonce,grant.GetProperty("nonce").GetString());
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(host,Message(new{type="ice",sessionId=id,nonce,candidate="stale",mid="video"})));
    }
    [Fact] public void ExplicitlyTerminatedSessionCannotResume(){var f=new Fixture();var(id,nonce)=f.Approve();f.Hub.Handle(f.Host,Message(new{type="disconnect",sessionId=id,nonce}));Read(f.Host);Read(f.Viewer);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce})));}
    [Fact] public void RevocationWhileOneParticipantIsReadyPreventsResumption(){
        var f=new Fixture();var(id,nonce)=f.Approve();f.Hub.Disconnect(f.Host,true);Read(f.Viewer);
        var host=f.Register("host");Read(host);f.Hub.Handle(host,Message(new{type="resume",sessionId=id,nonce}));
        Assert.False(host.Outbound.Reader.TryRead(out _));
        f.Hub.Handle(f.Viewer,Message(new{type="disconnect",sessionId=id,nonce}));
        Assert.Equal("ended",Read(host).GetProperty("type").GetString());Read(f.Viewer);
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(host,Message(new{type="resume",sessionId=id,nonce})));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce})));
    }
    [Fact] public void ExpiredAuthorizationCannotResume(){var f=new Fixture(session:-1);var(id,nonce)=f.Approve();Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="resume",sessionId=id,nonce})));}
    [Fact] public void SuspendedSessionCannotNegotiateMedia(){var f=new Fixture();var(id,nonce)=f.Approve();f.Hub.Disconnect(f.Host,true);Read(f.Viewer);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Viewer,Message(new{type="ice",sessionId=id,nonce,candidate="candidate:test",mid="video"})));}
    [Fact] public void ReplacedConnectionCannotResume(){var f=new Fixture();var(id,nonce)=f.Approve();f.Hub.Disconnect(f.Host,true);Read(f.Viewer);var replacement=f.Register("host");Read(replacement);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.Host,Message(new{type="resume",sessionId=id,nonce})));}
    private sealed class Socket:WebSocket {
        public override WebSocketCloseStatus? CloseStatus=>null;public override string? CloseStatusDescription=>null;public override WebSocketState State=>WebSocketState.Open;public override string? SubProtocol=>null;
        public override void Abort(){}public override void Dispose(){}
        public override Task CloseAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> b,CancellationToken c)=>throw new NotSupportedException();
        public override Task SendAsync(ArraySegment<byte> b,WebSocketMessageType t,bool e,CancellationToken c)=>Task.CompletedTask;
    }
}
