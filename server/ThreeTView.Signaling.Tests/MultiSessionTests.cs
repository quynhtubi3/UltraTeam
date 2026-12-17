using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class MultiSessionTests {
    [Fact] public void ExistingConfigurationKeepsSingleSessionLimitsUntilOperatorOptsIn(){
        var old=JsonSerializer.Deserialize<ServerSettings>("{\"port\":8443,\"certificateFile\":\"unused\",\"certificatePassword\":\"unused\",\"devices\":[]}",Json.Options)!;
        Assert.Equal(1,old.MaxSessionsPerViewer);Assert.Equal(1,old.MaxViewersPerHost);
        var f=new Fixture(viewers:old.MaxSessionsPerViewer,hostViewers:old.MaxViewersPerHost);
        f.Register("viewer-a");Assert.Throws<ProtocolException>(()=>f.Register("viewer-a"));
    }
    private const string Token="test-only-multi-session-fixture";
    private static readonly string Hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token)));
    private static JsonElement Message(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static JsonElement Read(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var value));return JsonDocument.Parse(value!).RootElement.Clone();}
    private static void Silent(Peer peer)=>Assert.False(peer.Outbound.Reader.TryRead(out _));
    private sealed class Fixture(int viewers=4,int hostViewers=3) {
        public SessionHub Hub {get;}=new(new(8443,"unused","unused",
            [new("host-a","host",Hash),new("host-b","host",Hash),new("host-c","host",Hash),new("viewer-a","viewer",Hash),new("viewer-b","viewer",Hash),new("viewer-c","viewer",Hash),new("viewer-d","viewer",Hash),..Enumerable.Range(0,13).Select(i=>new DeviceCredential($"host-extra-{i}","host",Hash))],
            MaxSessionsPerViewer:viewers,MaxViewersPerHost:hostViewers));
        public Peer Register(string id,int? maxViewers=null){
            var peer=Hub.Register(maxViewers is { } capacity?Message(new{type="register",deviceId=id,token=Token,chatProtocol=1,maxViewers=capacity}):Message(new{type="register",deviceId=id,token=Token,chatProtocol=1}),new Socket());
            Read(peer);return peer;
        }
        public string Request(Peer viewer,Peer host,string hostId){Hub.Handle(viewer,Message(new{type="request",hostId}));var request=Read(host);Read(viewer);return request.GetProperty("sessionId").GetString()!;}
        public (string Id,string Nonce) Approve(Peer viewer,Peer host,string hostId,string permission="view-only"){
            var id=Request(viewer,host,hostId);Hub.Handle(host,Message(new{type="approve",sessionId=id,permission}));
            var grant=Read(host);Assert.Equal(grant.GetProperty("nonce").GetString(),Read(viewer).GetProperty("nonce").GetString());
            return(id,grant.GetProperty("nonce").GetString()!);
        }
    }
    [Fact] public void TwelveOutgoingSessionsArePerViewerAndIndependent(){
        Assert.Equal(12,SessionHub.ViewerConnectionCeiling);
        Assert.Equal(128,SessionHub.GlobalSessionLimit);
        var f=new Fixture(viewers:12,hostViewers:4);
        var tabs=Enumerable.Range(0,12).Select(i=>{
            var id=$"host-extra-{i}";
            var viewer=f.Register("viewer-a");
            var host=f.Register(id);
            var grant=f.Approve(viewer,host,id,"view-control");
            return (viewer,host,grant);
        }).ToArray();
        Assert.Throws<ProtocolException>(()=>f.Register("viewer-a"));
        f.Approve(f.Register("viewer-b"),f.Register("host-extra-12"),"host-extra-12");
        Assert.Equal(13,f.Hub.SessionCount);
        f.Hub.Disconnect(tabs[5].viewer);
        Assert.Equal(12,f.Hub.SessionCount);
        foreach(var tab in tabs.Where((_,index)=>index!=5)){
            f.Hub.Handle(tab.host,Message(new{type="format",sessionId=tab.grant.Id,nonce=tab.grant.Nonce,width=1280,height=720,fps=30,profile="42e01f"}));
            Assert.Equal("format",Read(tab.viewer).GetProperty("type").GetString());
        }
        f.Approve(f.Register("viewer-a"),f.Register("host-a"),"host-a");
        Assert.Equal(13,f.Hub.SessionCount);
    }
    [Fact] public void ViewerDeviceMayOpenOnlyConfiguredConnections(){
        var f=new Fixture(viewers:2);f.Register("viewer-a");f.Register("viewer-a");
        Assert.Throws<ProtocolException>(()=>f.Register("viewer-a"));
        f.Register("host-a");Assert.Throws<ProtocolException>(()=>f.Register("host-a"));
    }
    [Fact] public void RegistrationReportsEffectiveCapacity(){
        var f=new Fixture(viewers:4,hostViewers:3);
        var host=f.Hub.Register(Message(new{type="register",deviceId="host-a",token=Token,maxViewers=8}),new Socket());
        Assert.Equal(3,Read(host).GetProperty("maxViewers").GetInt32());
        var viewer=f.Hub.Register(Message(new{type="register",deviceId="viewer-a",token=Token}),new Socket());
        Assert.Equal(4,Read(viewer).GetProperty("maxSessions").GetInt32());
        var legacy=f.Hub.Register(Message(new{type="register",deviceId="host-b",token=Token}),new Socket());
        Assert.Equal(1,Read(legacy).GetProperty("maxViewers").GetInt32());
    }
    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void InvalidViewerCapacityRejected(int capacity){var f=new Fixture();Assert.Throws<ProtocolException>(()=>f.Register("host-a",capacity));Assert.Equal(0,f.Hub.PeerCount);}
    [Fact] public void NonNumericViewerCapacityRejected(){var f=new Fixture();Assert.Throws<ProtocolException>(()=>f.Hub.Register(Message(new{type="register",deviceId="host-a",token=Token,maxViewers="3"}),new Socket()));Assert.Equal(0,f.Hub.PeerCount);}
    [Fact] public void OneViewerControlsSeveralHostsIndependently(){
        var f=new Fixture();var hostA=f.Register("host-a");var hostB=f.Register("host-b");var tabA=f.Register("viewer-a");var tabB=f.Register("viewer-a");
        var (a,nonceA)=f.Approve(tabA,hostA,"host-a","view-control");var (b,nonceB)=f.Approve(tabB,hostB,"host-b");
        Assert.NotEqual(a,b);Assert.Equal(2,f.Hub.SessionCount);
        f.Hub.Handle(hostA,Message(new{type="format",sessionId=a,nonce=nonceA,width=1280,height=720,fps=30,profile="42e01f"}));
        Assert.Equal(a,Read(tabA).GetProperty("sessionId").GetString());Silent(tabB);Silent(hostB);
        f.Hub.Handle(tabB,Message(new{type="disconnect",sessionId=b,nonce=nonceB}));
        Assert.Equal("ended",Read(hostB).GetProperty("type").GetString());Read(tabB);Silent(tabA);Silent(hostA);
        f.Hub.Handle(hostA,Message(new{type="ice",sessionId=a,nonce=nonceA,candidate="candidate:fixture",mid="video"}));
        Assert.Equal("ice",Read(tabA).GetProperty("type").GetString());
    }
    [Fact] public void SiblingConnectionCannotActOnAnotherTabsSession(){
        var f=new Fixture();var host=f.Register("host-a");var tabA=f.Register("viewer-a");var tabB=f.Register("viewer-a");
        var (id,nonce)=f.Approve(tabA,host,"host-a");
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(tabB,Message(new{type="disconnect",sessionId=id,nonce})));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(tabB,Message(new{type="ice",sessionId=id,nonce,candidate="candidate:fixture",mid="video"})));
        // A bound session cannot be claimed by a sibling even with the correct nonce.
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(tabB,Message(new{type="resume",sessionId=id,nonce})));
        Silent(host);Silent(tabA);Assert.Equal(1,f.Hub.SessionCount);
    }
    [Fact] public void ForgedSessionIdDoesNotTouchUnrelatedSession(){
        var f=new Fixture();var host=f.Register("host-a",3);var first=f.Register("viewer-a");var second=f.Register("viewer-b");
        var (id,_)=f.Approve(first,host,"host-a");var (other,otherNonce)=f.Approve(second,host,"host-a");
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(second,Message(new{type="disconnect",sessionId=id,nonce=otherNonce})));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(second,Message(new{type="disconnect",sessionId=new string('0',32),nonce=otherNonce})));
        Assert.Equal(2,f.Hub.SessionCount);Silent(first);Silent(host);
        f.Hub.Handle(second,Message(new{type="disconnect",sessionId=other,nonce=otherNonce}));Read(host);Read(second);Silent(first);
    }
    [Fact] public void ConnectionHoldsAtMostOneSession(){
        var f=new Fixture();var hostA=f.Register("host-a");f.Register("host-b");var viewer=f.Register("viewer-a");
        f.Request(viewer,hostA,"host-a");
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(viewer,Message(new{type="request",hostId="host-b"})));
    }
    [Fact] public void DuplicateViewerToSameHostRejected(){
        var f=new Fixture();var host=f.Register("host-a",3);var tabA=f.Register("viewer-a");var tabB=f.Register("viewer-a");
        f.Request(tabA,host,"host-a");
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(tabB,Message(new{type="request",hostId="host-a"})));
    }
    [Fact] public void LegacyHostStillServesOneViewer(){
        var f=new Fixture();var host=f.Register("host-a");var first=f.Register("viewer-a");var second=f.Register("viewer-b");
        f.Request(first,host,"host-a");
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(second,Message(new{type="request",hostId="host-a"})));
    }
    [Fact] public void CapableHostServesUpToConfiguredLimitWithSeparateApprovals(){
        var f=new Fixture(hostViewers:3);var host=f.Register("host-a",8);
        var viewers=new[]{f.Register("viewer-a"),f.Register("viewer-b"),f.Register("viewer-c")};
        var ids=viewers.Select(v=>f.Request(v,host,"host-a")).ToArray();
        Assert.Equal(3,ids.Distinct().Count());
        var late=f.Register("viewer-d");
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(late,Message(new{type="request",hostId="host-a"})));
        // Each viewer needs its own decision; approving one never admits another.
        f.Hub.Handle(host,Message(new{type="approve",sessionId=ids[1],permission="view-control"}));
        Assert.Equal("view-control",Read(host).GetProperty("permission").GetString());
        Assert.Equal(ids[1],Read(viewers[1]).GetProperty("sessionId").GetString());Silent(viewers[0]);Silent(viewers[2]);
        f.Hub.Handle(host,Message(new{type="deny",sessionId=ids[0]}));
        Assert.Equal("denied",Read(viewers[0]).GetProperty("reason").GetString());Read(host);Silent(viewers[1]);Silent(viewers[2]);
        Assert.Equal(2,f.Hub.SessionCount);
        // Freed slot admits the late viewer.
        f.Request(late,host,"host-a");Assert.Equal(3,f.Hub.SessionCount);
    }
    [Fact] public void ViewerTabDropSuspendsOnlyItsSessionAndRebindsByResume(){
        var f=new Fixture();var hostA=f.Register("host-a");var hostB=f.Register("host-b");var tabA=f.Register("viewer-a");var tabB=f.Register("viewer-a");
        var (a,nonceA)=f.Approve(tabA,hostA,"host-a");f.Approve(tabB,hostB,"host-b");
        f.Hub.Disconnect(tabA,allowResume:true);
        Assert.Equal("suspended",Read(hostA).GetProperty("type").GetString());Silent(hostB);Silent(tabB);
        // The surviving sibling cannot claim the dropped tab's slot: it already owns a session.
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(tabB,Message(new{type="resume",sessionId=a,nonce=nonceA})));
        var reconnected=f.Register("viewer-a");
        f.Hub.Handle(reconnected,Message(new{type="resume",sessionId=a,nonce=nonceA}));Silent(reconnected);
        f.Hub.Handle(hostA,Message(new{type="resume",sessionId=a,nonce=nonceA}));
        var grant=Read(reconnected);Read(hostA);
        Assert.True(grant.GetProperty("resumed").GetBoolean());Assert.NotEqual(nonceA,grant.GetProperty("nonce").GetString());
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(tabA,Message(new{type="resume",sessionId=a,nonce=nonceA})));
    }
    [Fact] public void HostDropSuspendsEveryViewerOfThatHostOnly(){
        var f=new Fixture();var hostA=f.Register("host-a",3);var hostB=f.Register("host-b");
        var v1=f.Register("viewer-a");var v2=f.Register("viewer-b");var v3=f.Register("viewer-a");
        f.Approve(v1,hostA,"host-a");f.Approve(v2,hostA,"host-a");f.Approve(v3,hostB,"host-b");
        f.Hub.Disconnect(hostA,allowResume:true);
        Assert.Equal("suspended",Read(v1).GetProperty("type").GetString());Assert.Equal("suspended",Read(v2).GetProperty("type").GetString());Silent(v3);Silent(hostB);
        Assert.Equal(4,f.Hub.PeerCount);Assert.Equal(3,f.Hub.SessionCount);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void RevocationIsTerminalInEitherResumeReceiveOrder(bool resumeFirst){
        var f=new Fixture();var host=f.Register("host-a");var viewer=f.Register("viewer-a");
        var (id,nonce)=f.Approve(viewer,host,"host-a");f.Hub.Disconnect(host,allowResume:true);Read(viewer);
        var replacement=f.Register("host-a");
        if(resumeFirst)f.Hub.Handle(replacement,Message(new{type="resume",sessionId=id,nonce}));
        f.Hub.Handle(viewer,Message(new{type="disconnect",sessionId=id,nonce}));
        Assert.Equal("ended",Read(viewer).GetProperty("type").GetString());
        if(resumeFirst)Assert.Equal("ended",Read(replacement).GetProperty("type").GetString());else Silent(replacement);
        Assert.Equal(0,f.Hub.SessionCount);
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(replacement,Message(new{type="resume",sessionId=id,nonce})));
    }
    [Fact] public void ClosingViewerConnectionsEndsOnlyTheirSessions(){
        var f=new Fixture();var hostA=f.Register("host-a");var hostB=f.Register("host-b");var tabA=f.Register("viewer-a");var tabB=f.Register("viewer-a");
        f.Approve(tabA,hostA,"host-a");f.Approve(tabB,hostB,"host-b");
        f.Hub.Disconnect(tabA);
        Assert.Equal("signaling-disconnected",Read(hostA).GetProperty("reason").GetString());Silent(hostB);Silent(tabB);Assert.Equal(1,f.Hub.SessionCount);
        f.Hub.Disconnect(tabB);
        Assert.Equal("signaling-disconnected",Read(hostB).GetProperty("reason").GetString());Assert.Equal(0,f.Hub.SessionCount);
        Assert.Equal(2,f.Hub.PeerCount);
    }
    [Fact] public void LimitsAreValidated(){
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],MaxSessionsPerViewer:0)));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],MaxViewersPerHost:9)));
        ServerConfiguration.Validate(new ServerSettings(8443,"unused","unused",[],MaxSessionsPerViewer:1,MaxViewersPerHost:1));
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
