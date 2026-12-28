using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class CloudflareTurnTests {
    private const string KeyId="11111111111111111111111111111111";
    private static readonly string FixtureToken=new('a',64); // offline fixture, not a credential
    private sealed class Handler(Func<HttpRequestMessage,Task<HttpResponseMessage>> send):HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)=>send(request);
    }
    private static object Body(params string[] urls)=>new{iceServers=new[]{new{urls,username="fixture-user",credential="fixture-password"}}};
    [Theory][InlineData(0,2)][InlineData(60,1)]
    public async Task RetryAfterNeverRetriesEarlyOutsideIssuanceBudget(int seconds,int expectedCalls){
        int calls=0;
        using var http=new HttpClient(new Handler(_=>{
            ++calls;
            var response=new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            return Task.FromResult(response);
        }));
        using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http);
        await Assert.ThrowsAsync<TurnIssuanceException>(()=>issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(2),default));
        Assert.Equal(expectedCalls,calls);
    }
    [Theory][InlineData(429)][InlineData(502)][InlineData(503)][InlineData(504)]
    public async Task TransientGatewayFailureCanRecoverWithinOneApproval(int status){
        int calls=0;
        using var http=new HttpClient(new Handler(_=>Task.FromResult(++calls==1
            ?new HttpResponseMessage((HttpStatusCode)status)
            :new HttpResponseMessage(HttpStatusCode.Created){Content=JsonContent.Create(Body("turn:turn.cloudflare.com:3478?transport=udp"))})));
        using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http);
        var grant=await issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),default);
        Assert.Equal(2,calls);Assert.Equal(2,grant.Servers.Length);
    }
    [Theory][InlineData(60)][InlineData(18000)][InlineData(21600)] public async Task IssuerUsesFixedTlsEndpointBoundedTtlAndOnlySupportedUdpUrls(int seconds) {
        using var handler=new Handler(async request=>{
            Assert.Equal("https://rtc.live.cloudflare.com/v1/turn/keys/"+KeyId+"/credentials/generate-ice-servers",request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer",request.Headers.Authorization!.Scheme);Assert.Equal(FixtureToken,request.Headers.Authorization.Parameter);
            using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.InRange(json.RootElement.GetProperty("ttl").GetInt32(),Math.Min(21600,seconds+14),Math.Min(21600,seconds+16));
            return new(HttpStatusCode.Created){Content=JsonContent.Create(Body("turn:turn.cloudflare.com:3478?transport=udp","turn:turn.cloudflare.com:443?transport=udp","turns:turn.cloudflare.com:443?transport=tcp","turn:turn.cloudflare.com:3478?transport=tcp"))};
        });
        using var http=new HttpClient(handler);using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http,includeTls:true);
        var expires=DateTimeOffset.UtcNow.AddSeconds(seconds);var grant=await issuer.IssueAsync(expires,default);
        Assert.True(grant.ValidUntil>=expires);var text=JsonSerializer.Serialize(grant.Servers);
        Assert.Equal(3,grant.Servers.Length);Assert.DoesNotContain(FixtureToken,text);Assert.DoesNotContain("turns:",text);Assert.DoesNotContain("transport=tcp",text);
        var secure=JsonSerializer.Serialize(Assert.Single(grant.TlsServers));
        Assert.Contains("turns:turn.cloudflare.com:443?transport=tcp",secure);
        Assert.DoesNotContain("turns:",JsonSerializer.Serialize(grant));
        Assert.Contains("fixture-user",text);Assert.Contains("\"password\":\"fixture-password\"",text);
    }
    [Theory]
    [InlineData("turns:turn.cloudflare.com:443?transport=tcp")]
    [InlineData("turn:turn.cloudflare.com:3478?transport=tcp")]
    [InlineData("turn:attacker.example.invalid:3478?transport=udp")]
    public async Task UnsupportedOrUnexpectedRelayIsNeverDowngraded(string url) {
        using var http=new HttpClient(new Handler(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created){Content=JsonContent.Create(Body(url))})));
        using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http);
        await Assert.ThrowsAsync<TurnIssuanceException>(()=>issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),default));
    }
    [Theory][InlineData(HttpStatusCode.Unauthorized)][InlineData(HttpStatusCode.TooManyRequests)][InlineData(HttpStatusCode.Redirect)]
    public async Task ApiFailureNeverReturnsBodyOrLongTermToken(HttpStatusCode status) {
        using var http=new HttpClient(new Handler(_=>Task.FromResult(new HttpResponseMessage(status){Content=new StringContent("SECRET-RESPONSE-"+FixtureToken)})));
        using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http);
        var error=await Assert.ThrowsAsync<TurnIssuanceException>(()=>issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),default));
        Assert.DoesNotContain(FixtureToken,error.ToString());Assert.DoesNotContain("SECRET-RESPONSE",error.ToString());
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"iceServers\":{}}")]
    [InlineData("{\"iceServers\":[{\"urls\":[\"turn:turn.cloudflare.com:3478?transport=udp\"],\"username\":7,\"credential\":\"test\"}]}")]
    public async Task MalformedResponseFailsClosed(string body) {
        using var http=new HttpClient(new Handler(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)})));
        using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http);
        await Assert.ThrowsAsync<TurnIssuanceException>(()=>issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),default));
    }
    [Fact] public async Task OversizedResponseFailsClosed() {
        using var http=new HttpClient(new Handler(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(new string('x',16385))})));
        using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http);
        await Assert.ThrowsAsync<TurnIssuanceException>(()=>issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),default));
    }
    [Fact] public async Task CallerCancellationIsRespected() {
        using var http=new HttpClient(new Handler(_=>throw new InvalidOperationException("must not reach HTTP")));
        using var issuer=new CloudflareTurnIssuer(KeyId,FixtureToken,http);using var cancel=new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),cancel.Token));
    }
    [Fact] public void ConfigurationRejectsAmbiguousProvidersAndRelativeTokenFile() {
        var baseline=new ServerSettings(8443,"fixture","fixture",[],CloudflareTurn:new(KeyId,Path.Combine(Path.GetTempPath(),"private.token")));
        ServerConfiguration.Validate(baseline);
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(baseline with{CloudflareTurn=new(KeyId,"relative.token")}));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(baseline with{Ice=new(["stun:stun.example.com:3478"],[],"")}));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(baseline with{CloudflareTurn=new("invalid",baseline.CloudflareTurn!.ApiTokenFile)}));
    }
    private static JsonElement Message(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static JsonElement Read(Peer peer){Assert.True(peer.Outbound.Reader.TryRead(out var text));return JsonDocument.Parse(text!).RootElement.Clone();}
    private sealed class Socket:WebSocket {
        public override WebSocketCloseStatus? CloseStatus=>null;public override string? CloseStatusDescription=>null;public override WebSocketState State=>WebSocketState.Open;public override string? SubProtocol=>null;
        public override void Abort(){}public override void Dispose(){}
        public override Task CloseAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> b,CancellationToken c)=>throw new NotSupportedException();
        public override Task SendAsync(ArraySegment<byte> b,WebSocketMessageType t,bool e,CancellationToken c)=>Task.CompletedTask;
    }
    private sealed class Issuer:IExternalIceIssuer {
        public int Calls;
        public TaskCompletionSource<bool> Gate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Fail;
        public int TransientFailureCall,SecondTimeoutCall;
        public async Task<ExternalIceGrant> IssueAsync(DateTimeOffset expires,CancellationToken cancellation) {
            int index=Interlocked.Increment(ref Calls);await Gate.Task.WaitAsync(cancellation);
            if(index==TransientFailureCall || index==SecondTimeoutCall)throw new TurnIssuanceException(TurnFailure.Timeout);
            if(Fail)throw new TurnIssuanceException();
            return new([new{url="turn:turn.cloudflare.com:3478?transport=udp",username="fixture-user-"+index,password="fixture-password"}],expires.AddSeconds(15)){
                TlsServers=[new{url="turns:turn.cloudflare.com:443?transport=tcp",username="fixture-user-"+index,password="fixture-password"}]
            };
        }
    }
    private sealed class Pair {
        public Issuer Issuer=new();public SessionHub Hub;public Peer Host,Viewer;public string SessionId;
        public string? ProductId;
        public Pair(int seconds=300,bool product=false,bool tls=false,int viewerTls=0) {
            static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            var desktop=product?new DesktopDirectory():null;
            DesktopEnrollmentReply? enrolledHost=null,enrolledViewer=null;
            static DesktopEnrollmentReply Enroll(DesktopDirectory directory) {
                using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);var challenge=directory.Begin(new(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
                var signature=Convert.ToBase64String(key.SignData(Convert.FromBase64String(challenge.Challenge),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
                return directory.Activate(directory.Verify(new(challenge.ChallengeId,signature)));
            }
            if(desktop is not null){enrolledHost=Enroll(desktop);enrolledViewer=Enroll(desktop);ProductId=enrolledHost.DeviceId;}
            var settings=new ServerSettings(8443,"fixture","fixture",[new("host-a","host",Hash("fixture-host")),new("viewer-a","viewer",Hash("fixture-viewer")),new("host-c","host",Hash("fixture-c"))],MaxSessionsPerViewer:2,SessionSeconds:seconds,CloudflareTurn:new(KeyId,Path.Combine(Path.GetTempPath(),"unused.token"),true,EnableTlsFallback:tls));
            Hub=new(settings,desktop,Issuer);
            Host=Hub.Register(Message(new{type="register",deviceId=enrolledHost?.HostDeviceId??"host-a",token=enrolledHost?.HostToken??"fixture-host"}),new Socket());Read(Host);
            Viewer=Hub.Register(Message(new{type="register",deviceId=enrolledViewer?.ViewerDeviceId??"viewer-a",token=enrolledViewer?.ViewerToken??"fixture-viewer",turnTlsProtocol=viewerTls}),new Socket());Read(Viewer);
            Hub.HandleAsync(Viewer,Message(new{type="request",hostId=enrolledHost?.HostDeviceId??"host-a",password=enrolledHost?.TemporaryPassword})).GetAwaiter().GetResult();SessionId=Read(Host).GetProperty("sessionId").GetString()!;Read(Viewer);
        }
        public Task Approve(CancellationToken cancellation=default)=>Hub.HandleAsync(Host,Message(new{type="approve",sessionId=SessionId}),cancellation);
        public static void AssertNoApproval(Peer peer){while(peer.Outbound.Reader.TryRead(out var text))Assert.NotEqual("approved",JsonDocument.Parse(text).RootElement.GetProperty("type").GetString());}
    }
    [Theory][InlineData(false,1)][InlineData(true,0)][InlineData(true,1)]
    public async Task TlsAlternatesRequireServerAndIndividualPeerOptIn(bool enabled,int viewerTls){
        var p=new Pair(tls:enabled,viewerTls:viewerTls);
        try{
            p.Issuer.Gate.SetResult(true);await p.Approve();
            var host=Read(p.Host);var viewer=Read(p.Viewer);
            Assert.False(host.TryGetProperty("turnTlsServers",out _));
            Assert.DoesNotContain("turns:",viewer.GetProperty("iceServers").GetRawText());
            Assert.Equal(enabled && viewerTls==1,viewer.TryGetProperty("turnTlsServers",out var list));
            if(enabled && viewerTls==1){
                Assert.Equal(viewer.GetProperty("iceServers")[0].GetProperty("username").GetString(),list[0].GetProperty("username").GetString());
                Assert.NotEqual(host.GetProperty("iceServers")[0].GetProperty("username").GetString(),list[0].GetProperty("username").GetString());
            }
        }finally{p.Hub.Close();}
    }
    [Fact] public async Task ConsentPrecedesApiAndCredentialsDifferBetweenParticipants() {
        var pair=new Pair();Assert.Equal(0,pair.Issuer.Calls);
        var pending=pair.Approve();Assert.False(pending.IsCompleted);Assert.Equal(2,pair.Issuer.Calls);
        Assert.False(pair.Host.Outbound.Reader.TryRead(out _));Assert.False(pair.Viewer.Outbound.Reader.TryRead(out _));
        pair.Issuer.Gate.SetResult(true);await pending;
        var host=Read(pair.Host);var viewer=Read(pair.Viewer);
        foreach(var reply in new[]{host,viewer}){
            long margin=reply.GetProperty("turnEstimateMs").GetInt64()-reply.GetProperty("validForMs").GetInt64();
            Assert.InRange(margin,14000,15000);
        }
        Assert.True(host.GetProperty("relayOnly").GetBoolean());Assert.Equal("view-only",host.GetProperty("permission").GetString());
        Assert.NotEqual(host.GetProperty("iceServers")[0].GetProperty("username").GetString(),viewer.GetProperty("iceServers")[0].GetProperty("username").GetString());
    }
    [Fact] public async Task DisconnectWhileHttpPendingDoesNotBlockMutexOrAuthorizeStalePeer() {
        var pair=new Pair();var pending=pair.Approve();
        pair.Hub.Disconnect(pair.Host);pair.Issuer.Gate.SetResult(true);await pending;
        Pair.AssertNoApproval(pair.Viewer);Pair.AssertNoApproval(pair.Host);
    }
    [Fact] public async Task CloseRevokesPendingIssuance() {
        var pair=new Pair();var pending=pair.Approve();pair.Hub.Close();pair.Issuer.Gate.SetResult(true);await pending;
        Pair.AssertNoApproval(pair.Host);Pair.AssertNoApproval(pair.Viewer);
    }
    [Fact] public async Task ExplicitProductRevocationWinsRaceWithPendingHttp() {
        var pair=new Pair(product:true);var pending=pair.Approve();pair.Hub.RevokeDevice(pair.ProductId!);pair.Issuer.Gate.SetResult(true);await pending;
        Pair.AssertNoApproval(pair.Host);Pair.AssertNoApproval(pair.Viewer);
    }
    [Theory][InlineData(0)][InlineData(1)]
    public async Task ResumeUsesFreshTlsRoutesOnlyForCapablePeers(int hostTls) {
        var p=new Pair(tls:true,viewerTls:1);
        try {
            p.Issuer.Gate.SetResult(true);
            await p.Approve();
            var initial=Read(p.Host);
            var prior=Read(p.Viewer).GetProperty("turnTlsServers")[0].GetProperty("username").GetString();
            var resume=Message(new{type="resume",sessionId=p.SessionId,nonce=initial.GetProperty("nonce")});
            p.Hub.Disconnect(p.Host,true);
            Assert.Equal("suspended",Read(p.Viewer).GetProperty("type").GetString());
            p.Host=p.Hub.Register(Message(new{type="register",deviceId="host-a",token="fixture-host",turnTlsProtocol=hostTls}),new Socket());
            Read(p.Host);
            await p.Hub.HandleAsync(p.Host,resume);
            Assert.Equal(2,p.Issuer.Calls);
            await p.Hub.HandleAsync(p.Viewer,resume);
            var host=Read(p.Host);
            var viewer=Read(p.Viewer);
            Assert.Equal(initial.GetProperty("expires").GetDateTimeOffset(),viewer.GetProperty("expires").GetDateTimeOffset());
            Assert.NotEqual(initial.GetProperty("nonce").GetString(),viewer.GetProperty("nonce").GetString());
            var current=viewer.GetProperty("turnTlsServers")[0].GetProperty("username").GetString();
            Assert.NotEqual(prior,current);
            Assert.Equal(hostTls==1,host.TryGetProperty("turnTlsServers",out var routes));
            if(hostTls==1)Assert.NotEqual(current,routes[0].GetProperty("username").GetString());
            Assert.DoesNotContain("turns:",host.GetProperty("iceServers").GetRawText());
        } finally {p.Hub.Close();}
    }
    [Fact] public async Task ResumeReissuesWithoutExtendingAuthorizationAndRejectsOldNonce() {
        var pair=new Pair();pair.Issuer.Gate.SetResult(true);await pair.Approve();var first=Read(pair.Host);Read(pair.Viewer);
        var nonce=first.GetProperty("nonce").GetString();var expires=first.GetProperty("expires").GetDateTimeOffset();
        pair.Hub.Disconnect(pair.Host,true);Assert.Equal("suspended",Read(pair.Viewer).GetProperty("type").GetString());
        pair.Host=pair.Hub.Register(Message(new{type="register",deviceId="host-a",token="fixture-host"}),new Socket());Read(pair.Host);
        await pair.Hub.HandleAsync(pair.Host,Message(new{type="resume",sessionId=pair.SessionId,nonce}));Assert.Equal(2,pair.Issuer.Calls);
        await pair.Hub.HandleAsync(pair.Viewer,Message(new{type="resume",sessionId=pair.SessionId,nonce}));Assert.Equal(4,pair.Issuer.Calls);
        var resumed=Read(pair.Host);Read(pair.Viewer);Assert.Equal(expires,resumed.GetProperty("expires").GetDateTimeOffset());Assert.NotEqual(nonce,resumed.GetProperty("nonce").GetString());
        await Assert.ThrowsAsync<ProtocolException>(()=>pair.Hub.HandleAsync(pair.Host,Message(new{type="ice",sessionId=pair.SessionId,nonce,candidate="fixture",mid="video"})));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoverOneOfTwoTargetsWithoutInterruptingSibling(bool twice){
        var pair=new Pair();pair.Issuer.Gate.SetResult(true);await pair.Approve();
        var original=Read(pair.Host);Read(pair.Viewer);
        Peer Register(string device,string token){
            var peer=pair.Hub.Register(Message(new{type="register",deviceId=device,token}),new Socket());Read(peer);return peer;
        }
        var siblingHost=Register("host-c","fixture-c");
        var siblingViewer=Register("viewer-a","fixture-viewer");
        await pair.Hub.HandleAsync(siblingViewer,Message(new{type="request",hostId="host-c"}));
        var siblingId=Read(siblingHost).GetProperty("sessionId").GetString();Read(siblingViewer);
        await pair.Hub.HandleAsync(siblingHost,Message(new{type="approve",sessionId=siblingId}));
        var sibling=Read(siblingHost);Read(siblingViewer);
        var resume=Message(new{type="resume",sessionId=pair.SessionId,nonce=original.GetProperty("nonce")});
        pair.Hub.Disconnect(pair.Host,true);Read(pair.Viewer);
        pair.Host=Register("host-a","fixture-host");
        await pair.Hub.HandleAsync(pair.Host,resume);
        pair.Issuer.TransientFailureCall=pair.Issuer.Calls+1;
        if(twice)pair.Issuer.SecondTimeoutCall=pair.Issuer.Calls+3;
        var recovery=pair.Hub.HandleAsync(pair.Viewer,resume);
        Assert.False(recovery.IsCompleted);
        await pair.Hub.HandleAsync(siblingViewer,Message(new{type="ice",sessionId=siblingId,nonce=sibling.GetProperty("nonce"),candidate="fixture",mid="video"}));
        Assert.Equal("ice",Read(siblingHost).GetProperty("type").GetString());
        await recovery;
        foreach(var peer in new[]{pair.Host,pair.Viewer}){
            var approval=Read(peer);
            Assert.Equal("approved",approval.GetProperty("type").GetString());
            Assert.NotEqual(original.GetProperty("nonce").GetString(),approval.GetProperty("nonce").GetString());
            Assert.Equal(original.GetProperty("expires").GetDateTimeOffset(),approval.GetProperty("expires").GetDateTimeOffset());
        }
        Assert.Equal(twice?8:7,pair.Issuer.Calls);
    }
    [Fact] public async Task CancelledRelayRecoveryCanResumeWithLastDeliveredNonce(){
        var pair=new Pair();pair.Issuer.Gate.SetResult(true);await pair.Approve();
        var original=Read(pair.Host);Read(pair.Viewer);
        var nonce=original.GetProperty("nonce").GetString();
        var resume=Message(new{type="resume",sessionId=pair.SessionId,nonce});
        pair.Hub.Disconnect(pair.Host,true);Read(pair.Viewer);
        pair.Host=pair.Hub.Register(Message(new{type="register",deviceId="host-a",token="fixture-host"}),new Socket());Read(pair.Host);
        await pair.Hub.HandleAsync(pair.Host,resume);
        using var cancel=new CancellationTokenSource();
        pair.Issuer.Gate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending=pair.Hub.HandleAsync(pair.Viewer,resume,cancel.Token);
        cancel.Cancel();await pending;
        foreach(var peer in new[]{pair.Host,pair.Viewer}){
            var held=Read(peer);Assert.Equal("suspended",held.GetProperty("type").GetString());
            Assert.Equal("relay-cancelled",held.GetProperty("suspendCause").GetString());
            Assert.Equal(nonce,held.GetProperty("nonce").GetString());
        }
        pair.Issuer.Gate.SetResult(true);
        await pair.Hub.HandleAsync(pair.Host,resume);await pair.Hub.HandleAsync(pair.Viewer,resume);
        Assert.Equal("approved",Read(pair.Host).GetProperty("type").GetString());
        Assert.NotEqual(nonce,Read(pair.Viewer).GetProperty("nonce").GetString());
    }
    [Fact] public async Task ExpiredAuthorizationCannotBeRevivedByLateHttpResult() {
        var pair=new Pair(1);var pending=pair.Approve();await Task.Delay(1200);pair.Hub.Expire();pair.Issuer.Gate.SetResult(true);await pending;
        Pair.AssertNoApproval(pair.Host);Pair.AssertNoApproval(pair.Viewer);
    }
    [Fact] public async Task IssuerFailureEndsSessionWithoutAnyGrant() {
        var pair=new Pair();pair.Issuer.Fail=true;pair.Issuer.Gate.SetResult(true);await pair.Approve();
        foreach(var peer in new[]{pair.Host,pair.Viewer}){var ended=Read(peer);Assert.Equal("ended",ended.GetProperty("type").GetString());Assert.Equal("relay-unavailable",ended.GetProperty("reason").GetString());Pair.AssertNoApproval(peer);}
    }
    [Fact] public async Task CancellationDuringIssuanceCannotSendApproved() {
        var pair=new Pair();using var cancel=new CancellationTokenSource();var pending=pair.Approve(cancel.Token);cancel.Cancel();await pending;
        Pair.AssertNoApproval(pair.Host);Pair.AssertNoApproval(pair.Viewer);
    }
    [Fact] public async Task ViewerCannotTriggerPaidIssuanceBySendingApproval() {
        var pair=new Pair();await Assert.ThrowsAsync<ProtocolException>(()=>pair.Hub.HandleAsync(pair.Viewer,Message(new{type="approve",sessionId=pair.SessionId})));
        Assert.Equal(0,pair.Issuer.Calls);
    }
}
