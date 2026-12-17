using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class HostPoolTests {
    private const string Token="host-pool-fixture-only";
    private static JsonElement M(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static JsonElement Read(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var wire));return JsonDocument.Parse(wire!).RootElement.Clone();}
    private static SessionHub Hub(int capacity=4)=>new(new(8443,"unused","unused",
        Enumerable.Range(0,5).Select(i=>new DeviceCredential(i==0?"host-a":"viewer-"+i,i==0?"host":"viewer",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token))))).ToArray(),MaxViewersPerHost:capacity));
    private static Peer Host(SessionHub hub,int slot){var p=hub.Register(M(new{type="register",deviceId="host-a",token=Token,hostPoolProtocol=1,hostSlot=slot,chatProtocol=1}),new Socket());Assert.Equal(4,Read(p).GetProperty("hostPoolCapacity").GetInt32());return p;}
    private static Peer Viewer(SessionHub hub,int id){var p=hub.Register(M(new{type="register",deviceId="viewer-"+id,token=Token}),new Socket());Read(p);return p;}
    private static string Request(SessionHub hub,Peer viewer,Peer host){hub.Handle(viewer,M(new{type="request",hostId="host-a"}));var id=Read(host).GetProperty("sessionId").GetString()!;Assert.Equal(id,Read(viewer).GetProperty("sessionId").GetString());return id;}
    [Fact] public void FourIsolatedSlotsRouteOnlyTheirOwnApprovedSession(){
        var hub=Hub();var hosts=Enumerable.Range(0,4).Select(i=>Host(hub,i)).ToArray();var viewers=Enumerable.Range(1,4).Select(i=>Viewer(hub,i)).ToArray();
        for(int i=0;i<4;i++){var id=Request(hub,viewers[i],hosts[i]);hub.Handle(hosts[i],M(new{type="approve",sessionId=id,permission="view-only"}));var grant=Read(hosts[i]);Read(viewers[i]);
            Assert.Throws<ProtocolException>(()=>hub.Handle(hosts[(i+1)%4],M(new{type="disconnect",sessionId=id,nonce=grant.GetProperty("nonce").GetString()})));}
        Assert.Equal(4,hub.SessionCount);Assert.Throws<ProtocolException>(()=>Host(hub,0));
        hub.Disconnect(hosts[1]);Read(viewers[1]);Assert.Equal(3,hub.SessionCount);
        for(int i=0;i<4;i++)if(i!=1)Assert.False(viewers[i].Outbound.Reader.TryRead(out _));hub.Close();
    }
    [Fact] public void OnlyOneControllerAndBusyApprovalCanFallBackToView(){
        var hub=Hub();var a=Host(hub,0);var b=Host(hub,1);var va=Viewer(hub,1);var vb=Viewer(hub,2);
        var one=Request(hub,va,a);hub.Handle(a,M(new{type="approve",sessionId=one,permission="view-control"}));Read(a);Read(va);
        var two=Request(hub,vb,b);hub.Handle(b,M(new{type="approve",sessionId=two,permission="view-control"}));Assert.Equal("control-unavailable",Read(b).GetProperty("type").GetString());Assert.False(vb.Outbound.Reader.TryRead(out _));
        hub.Handle(b,M(new{type="approve",sessionId=two,permission="view-only"}));Assert.Equal("view-only",Read(b).GetProperty("permission").GetString());Read(vb);hub.Close();
    }
    [Fact] public void SuspendedSlotCannotBeReusedOrResumedBySibling(){
        var hub=Hub();var a=Host(hub,0);var b=Host(hub,1);var va=Viewer(hub,1);var id=Request(hub,va,a);
        hub.Handle(a,M(new{type="approve",sessionId=id,permission="view-only"}));var nonce=Read(a).GetProperty("nonce").GetString();Read(va);
        hub.Disconnect(a,true);Read(va);
        Assert.Throws<ProtocolException>(()=>hub.Handle(b,M(new{type="resume",sessionId=id,nonce})));var replacement=Host(hub,0);
        hub.Handle(replacement,M(new{type="resume",sessionId=id,nonce}));hub.Handle(va,M(new{type="resume",sessionId=id,nonce}));
        var fresh=Read(replacement);Assert.NotEqual(nonce,fresh.GetProperty("nonce").GetString());Read(va);hub.Close();
    }
    [Fact] public void LegacyHostCannotJoinPoolAndOperatorMustOptIn(){
        var hub=Hub(1);var first=hub.Register(M(new{type="register",deviceId="host-a",token=Token,hostPoolProtocol=1,hostSlot=0}),new Socket());Read(first);
        Assert.Throws<ProtocolException>(()=>hub.Register(M(new{type="register",deviceId="host-a",token=Token,hostPoolProtocol=1,hostSlot=1}),new Socket()));
        Assert.Throws<ProtocolException>(()=>hub.Register(M(new{type="register",deviceId="host-a",token=Token}),new Socket()));hub.Close();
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
