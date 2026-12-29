using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;

// Synthetic protocol sockets only. No actual Host approval, capture or SendInput.
public sealed class RenewableSessionTests {
    private const string Token="renewable-fixture-only",Host="lease-host_h",Viewer="lease-viewer_v";
    private static JsonElement M(object x)=>JsonSerializer.SerializeToElement(x,Json.Options);
    private static JsonElement Read(Peer p){Assert.True(p.Outbound.Reader.TryRead(out var wire));return JsonDocument.Parse(wire!).RootElement.Clone();}
    private sealed class Clock:TimeProvider {private DateTimeOffset now=new(2026,11,12,0,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>now;public void Advance(int seconds)=>now=now.AddSeconds(seconds);}
    private static ServerSettings Settings(bool enabled=true)=>new(8443,"unused","unused",new[]{new DeviceCredential(Host,"host",Hash()),new DeviceCredential(Viewer,"viewer",Hash())},SessionSeconds:60,RenewableSessions:enabled);
    private static string Hash()=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token)));
    private static Peer Register(SessionHub hub,bool host,int protocol=1,bool streamRenewal=false){var p=hub.Register(M(new{type="register",deviceId=host?Host:Viewer,token=Token,sessionLeaseProtocol=protocol,streamRenewal}),new Socket());Read(p);return p;}
    private static string Request(SessionHub hub,Peer host,Peer viewer,bool available){hub.Handle(viewer,M(new{type="request",hostId=Host}));var r=Read(host);Assert.Equal(available,r.GetProperty("renewableAvailable").GetBoolean());Read(viewer);return r.GetProperty("sessionId").GetString()!;}
    private static JsonElement Approve(SessionHub hub,Peer host,Peer viewer,string id,bool renewable=true){hub.Handle(host,M(new{type="approve",sessionId=id,renewable,permission="view-only"}));var g=Read(host);Read(viewer);return g;}
    private static object Envelope(string type,JsonElement g)=>new{type,sessionId=g.GetProperty("sessionId").GetString(),nonce=g.GetProperty("nonce").GetString()};
    private static void Bind(SessionHub hub,Peer host,Peer viewer,JsonElement g){
        var id=g.GetProperty("sessionId").GetString();var nonce=g.GetProperty("nonce").GetString();
        hub.Handle(host,M(new{type="format",sessionId=id,nonce,width=1920,height=1080,fps=30,profile="42e01f"}));Read(viewer);
        string Sdp(string hex)=>"a=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat(hex,32))+"\r\n";
        hub.Handle(host,M(new{type="sdp",sessionId=id,nonce,kind="offer",sdp=Sdp("AA")}));Read(viewer);
        hub.Handle(viewer,M(new{type="sdp",sessionId=id,nonce,kind="answer",sdp=Sdp("BB")}));Read(host);
    }
    [Theory][InlineData(false,1,1)][InlineData(true,0,1)][InlineData(true,1,0)]
    public void RenewableConsentNeedsOperatorAndBothPeerCapabilities(bool enabled,int hp,int vp){
        var hub=new SessionHub(Settings(enabled));try{var h=Register(hub,true,hp);var v=Register(hub,false,vp);var id=Request(hub,h,v,false);
            Assert.Throws<ProtocolException>(()=>Approve(hub,h,v,id));var finite=Approve(hub,h,v,id,false);Assert.False(finite.GetProperty("renewable").GetBoolean());
        }finally{hub.Close();}
    }
    private static JsonElement Proof(JsonElement challenge, string deviceId, string token=Token) =>
        M(new {type="lease-proof",deviceId,token,sessionId=challenge.GetProperty("sessionId"),
            nonce=challenge.GetProperty("nonce"),leaseGeneration=challenge.GetProperty("leaseGeneration"),
            challenge=challenge.GetProperty("challenge")});

    private sealed class TimedIce : IExternalIceIssuer {
        public List<DateTimeOffset> Calls {get;}=[];
        public int FailAt {get;set;}
        public TaskCompletionSource<ExternalIceGrant>? BlockThird {get;set;}
        public Task<ExternalIceGrant> IssueAsync(DateTimeOffset until,CancellationToken cancellation){
            Calls.Add(until);
            if(Calls.Count==FailAt)throw new TurnIssuanceException(TurnFailure.Timeout);
            if(Calls.Count==3 && BlockThird is not null)return BlockThird.Task;
            return Task.FromResult(new ExternalIceGrant([],until.AddSeconds(Calls.Count%2==0?0:15)));
        }
    }
    private static ServerSettings WithRelay(int seconds)=>Settings() with {
        SessionSeconds=600,CloudflareTurn=new(new string('a',32),Path.Combine(Path.GetTempPath(),"fixture-only"),true,seconds)
    };
    [Theory][InlineData(-1)][InlineData(659)][InlineData(21601)]
    public void RejectInvalidExtendedRelayLifetime(int duration){
        var valid=WithRelay(21600) with {EnableDesktopEnrollment=true,AllowLegacyCredentials=false,StateDirectory=Path.GetTempPath(),Devices=[]};
        ServerConfiguration.Validate(valid);
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(valid with {CloudflareTurn=WithRelay(duration).CloudflareTurn}));
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(valid with {RenewableSessions=false}));
    }
    [Theory][InlineData(false,true,21600)][InlineData(true,false,21600)][InlineData(true,true,0)][InlineData(true,true,21600)]
    public async Task RelayCannotExtendOrReplaceSessionPermission(bool renewable,bool stream,int seconds){
        var clock=new Clock();var ice=new TimedIce();var hub=new SessionHub(WithRelay(seconds),externalIce:ice,timeProvider:clock);
        try{
            var h=Register(hub,true,1,true);var v=Register(hub,false,1,stream);
            await hub.HandleAsync(v,M(new{type="request",hostId=Host}));
            var sessionId=Read(h).GetProperty("sessionId").GetString();Read(v);
            await hub.HandleAsync(h,M(new{type="approve",sessionId,renewable}));
            var grant=Read(h);Read(v);
            Assert.Equal(600000,grant.GetProperty("validForMs").GetInt64());
            Assert.Equal(2,ice.Calls.Count);
            Assert.All(ice.Calls,t=>Assert.Equal(clock.GetUtcNow().AddSeconds(renewable&&stream&&seconds>0?seconds:600),t));
            clock.Advance(601);hub.Expire();Assert.Equal(0,hub.SessionCount);
        }finally{hub.Close();}
    }
    [Theory]
    [InlineData("cold")][InlineData("prepared")][InlineData("partial")][InlineData("late")][InlineData("revoked")]
    public async Task SixHourRelayRotatesBeforeNextLeaseWouldExceedIt(string mode){
        var clock=new Clock();var ice=new TimedIce();var hub=new SessionHub(WithRelay(21600),externalIce:ice,timeProvider:clock);
        try{
            var h=Register(hub,true,1,true);var v=Register(hub,false,1,true);
            await hub.HandleAsync(v,M(new{type="request",hostId=Host}));
            var sessionId=Read(h).GetProperty("sessionId").GetString();Read(v);
            await hub.HandleAsync(h,M(new{type="approve",sessionId,renewable=true}));
            var g=Read(h);Read(v);var nonce=g.GetProperty("nonce").GetString();
            await hub.HandleAsync(h,M(new{type="format",sessionId,nonce,width=1920,height=1080,fps=30,profile="42e01f"}));Read(v);
            string Sdp(string hex)=>"a=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat(hex,32))+"\r\n";
            await hub.HandleAsync(h,M(new{type="sdp",sessionId,nonce,kind="offer",sdp=Sdp("AA")}));Read(v);
            await hub.HandleAsync(v,M(new{type="sdp",sessionId,nonce,kind="answer",sdp=Sdp("BB")}));Read(h);
            for(int n=1;n<=36;n++){
                clock.Advance(570);
                await hub.HandleAsync(h,M(Envelope("renew",g)));
                hub.ProveRenewal(Proof(Read(h),Host));hub.ProveRenewal(Proof(Read(v),Viewer));
                foreach(var p in new[]{h,v}){
                    Assert.Equal("lease-advanced",Read(p).GetProperty("type").GetString());
                    await hub.HandleAsync(p,M(Envelope("lease-confirm",g)));
                    var lease=Read(p);Assert.Equal(n,lease.GetProperty("leaseGeneration").GetInt32());
                    Assert.Equal(600000,lease.GetProperty("validForMs").GetInt64());
                }
            }
            Assert.Equal(2,ice.Calls.Count);
            clock.Advance(540);
            await hub.PrepareRelayAsync();
            Assert.Equal(2,ice.Calls.Count);
            clock.Advance(10);
            if(mode=="partial")ice.FailAt=4;
            if(mode is "late" or "revoked")ice.BlockThird=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task pending=Task.CompletedTask;
            if(mode!="cold"){
                pending=hub.PrepareRelayAsync();
                await hub.PrepareRelayAsync();
                Assert.Equal(ice.BlockThird is null?4:3,ice.Calls.Count);
                Assert.False(h.Outbound.Reader.TryPeek(out _));Assert.False(v.Outbound.Reader.TryPeek(out _));
            }
            if(mode=="revoked"){
                await hub.HandleAsync(h,M(Envelope("disconnect",g)));
                ice.BlockThird!.SetResult(new([],clock.GetUtcNow().AddHours(6)));
                await pending;
                Assert.Equal(0,hub.SessionCount);Assert.Equal(3,ice.Calls.Count);
                return;
            }
            clock.Advance(20);
            await hub.HandleAsync(h,M(Envelope("renew",g)));
            foreach(var p in new[]{h,v}){
                var suspended=Read(p);
                Assert.Equal("suspended",suspended.GetProperty("type").GetString());
                Assert.Equal("relay-rotation",suspended.GetProperty("suspendCause").GetString());
            }
            hub.Disconnect(h,true);hub.Disconnect(v,true);
            h=Register(hub,true,1,true);v=Register(hub,false,1,true);
            int previous=ice.Calls.Count;
            await hub.HandleAsync(v,M(Envelope("resume",g)));Assert.Equal(previous,ice.Calls.Count);
            Assert.False(v.Outbound.Reader.TryPeek(out _));
            await hub.HandleAsync(h,M(Envelope("resume",g)));
            ice.BlockThird?.SetResult(new([],clock.GetUtcNow().AddHours(6)));
            await pending;
            Assert.Equal(previous+(mode=="prepared"?0:2),ice.Calls.Count);
            foreach(var p in new[]{h,v}){
                var r=Read(p);Assert.Equal(37,r.GetProperty("leaseGeneration").GetInt32());
                Assert.NotEqual(nonce,r.GetProperty("nonce").GetString());
                Assert.Equal(600000,r.GetProperty("validForMs").GetInt64());
                Assert.InRange(r.GetProperty("turnEstimateMs").GetInt64(),mode=="prepared"?21580000L:21600000L,mode=="prepared"?21595000L:21615000L);
            }
        }finally{hub.Close();}
    }
    [Theory]
    [InlineData("host-loss")]
    [InlineData("viewer-loss")]
    [InlineData("proof-timeout")]
    public Task FourStreamsKeepRenewingAfterInterruptedProof(string fault)=>ExerciseFourStreams(fault,12);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FourStreamsRotateAcrossSimulatedDayAfterOneHostLoss(bool partialPreparation)
        =>ExerciseFourStreams("host-loss",152,partialPreparation);

    private static async Task ExerciseFourStreams(string fault,int cycles,bool partialPreparation=false){
        var clock=new Clock();
        var ice=new TimedIce();
        var names=Enumerable.Range(0,4).Select(i=>$"lease-host-{i}_h").ToArray();
        var devices=names.Select(id=>new DeviceCredential(id,"host",Hash()))
            .Append(new DeviceCredential(Viewer,"viewer",Hash())).ToArray();
        var settings=WithRelay(21600) with {Devices=devices,MaxSessionsPerViewer=4};
        var hub=new SessionHub(settings,externalIce:ice,timeProvider:clock);
        Peer Join(string deviceId){
            var p=hub.Register(M(new{type="register",deviceId,token=Token,sessionLeaseProtocol=1,streamRenewal=true}),new Socket());
            Read(p);return p;
        }
        async Task Negotiate(Peer h,Peer v,JsonElement grant){
            var sessionId=grant.GetProperty("sessionId");var nonce=grant.GetProperty("nonce");
            await hub.HandleAsync(h,M(new{type="format",sessionId,nonce,width=1920,height=1080,fps=30,profile="42e01f"}));Read(v);
            string Sdp(string hex)=>"a=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat(hex,32))+"\r\n";
            await hub.HandleAsync(h,M(new{type="sdp",sessionId,nonce,kind="offer",sdp=Sdp("AA")}));Read(v);
            await hub.HandleAsync(v,M(new{type="sdp",sessionId,nonce,kind="answer",sdp=Sdp("BB")}));Read(h);
        }
        try{
            var hosts=names.Select(Join).ToArray();
            var viewers=names.Select(_=>Join(Viewer)).ToArray();
            var grants=new JsonElement[4];
            for(int i=0;i<4;i++){
                await hub.HandleAsync(viewers[i],M(new{type="request",hostId=names[i]}));
                var id=Read(hosts[i]).GetProperty("sessionId");Read(viewers[i]);
                await hub.HandleAsync(hosts[i],M(new{type="approve",sessionId=id,renewable=true}));
                grants[i]=Read(hosts[i]);Read(viewers[i]);
                await Negotiate(hosts[i],viewers[i],grants[i]);
            }
            void Tick(int seconds){
                clock.Advance(seconds);hub.Expire();
                foreach(var p in hosts.Concat(viewers))Assert.Equal("heartbeat",Read(p).GetProperty("type").GetString());
            }
            var rotations=new int[4];
            int coldRotations=0;
            var started=clock.GetUtcNow();
            for(int generation=1;generation<=cycles;generation++){
                clock.Advance(550);
                // Fail the second grant of the first prep pair, after four opens and one rejoin.
                if(partialPreparation && generation==37)ice.FailAt=12;
                // One eligible session per maintenance tick, including simultaneous expiries.
                for(int tick=0;tick<4;tick++){
                    await hub.PrepareRelayAsync();
                    clock.Advance(1);
                }
                Tick(16);
                for(int i=0;i<4;i++){
                    var h=hosts[i];var v=viewers[i];var g=grants[i];
                    await hub.HandleAsync(h,M(Envelope("renew",g)));
                    var ch=Read(h);var cv=Read(v);
                    if(ch.GetProperty("type").GetString()=="suspended"){
                        foreach(var message in new[]{ch,cv})
                            Assert.Equal("relay-rotation",message.GetProperty("suspendCause").GetString());
                        hub.Disconnect(h,true);hub.Disconnect(v,true);
                        h=hosts[i]=Join(names[i]);v=viewers[i]=Join(Viewer);
                        var preparedCalls=ice.Calls.Count;
                        await hub.HandleAsync(v,M(Envelope("resume",g)));
                        Assert.False(v.Outbound.Reader.TryPeek(out _));
                        Assert.Equal(preparedCalls,ice.Calls.Count);
                        await hub.HandleAsync(h,M(Envelope("resume",g)));
                        if(ice.Calls.Count!=preparedCalls){
                            Assert.True(partialPreparation);
                            Assert.Equal(37,generation);
                            Assert.Equal(preparedCalls+2,ice.Calls.Count);
                            coldRotations++;
                        }
                        var next=Read(h);var remote=Read(v);
                        foreach(var resumed in new[]{next,remote}){
                            Assert.Equal(g.GetProperty("sessionId").GetString(),resumed.GetProperty("sessionId").GetString());
                            Assert.NotEqual(g.GetProperty("nonce").GetString(),resumed.GetProperty("nonce").GetString());
                            Assert.Equal(generation,resumed.GetProperty("leaseGeneration").GetInt32());
                            Assert.Equal(600000,resumed.GetProperty("validForMs").GetInt64());
                        }
                        Assert.Equal(next.GetProperty("nonce").GetString(),remote.GetProperty("nonce").GetString());
                        grants[i]=next;
                        await Negotiate(h,v,next);
                        rotations[i]++;
                        continue;
                    }
                    if(generation==5 && i==3){
                        hub.ProveRenewal(Proof(ch,names[i]));
                        bool timedOut=fault=="proof-timeout";
                        if(timedOut){
                            clock.Advance(8);hub.Expire();
                            Assert.Equal("renewal-proof-timeout",Read(h).GetProperty("suspendCause").GetString());
                            Assert.Equal("renewal-proof-timeout",Read(v).GetProperty("suspendCause").GetString());
                            foreach(var p in hosts.Concat(viewers))Assert.Equal("heartbeat",Read(p).GetProperty("type").GetString());
                        }
                        var lost=fault=="viewer-loss"?v:h;
                        var other=lost==v?h:v;
                        hub.Disconnect(lost,true);
                        if(!timedOut)Assert.Equal("suspended",Read(other).GetProperty("type").GetString());
                        hub.Disconnect(other,true);
                        clock.Advance(2);
                        h=hosts[i]=Join(names[i]);v=viewers[i]=Join(Viewer);
                        await hub.HandleAsync(h,M(Envelope("resume",g)));
                        Assert.False(h.Outbound.Reader.TryPeek(out _));
                        await hub.HandleAsync(v,M(Envelope("resume",g)));
                        var next=Read(h);Read(v);
                        Assert.Equal(g.GetProperty("sessionId").GetString(),next.GetProperty("sessionId").GetString());
                        Assert.NotEqual(g.GetProperty("nonce").GetString(),next.GetProperty("nonce").GetString());
                        Assert.Equal(timedOut?generation:generation-1,next.GetProperty("leaseGeneration").GetInt32());
                        Assert.Equal(timedOut?600000:28000,next.GetProperty("validForMs").GetInt64());
                        Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(cv,Viewer)));
                        g=grants[i]=next;
                        await Negotiate(h,v,g);
                        Tick(7); // Past the original challenge deadline, still inside the lease.
                        if(timedOut)continue;
                        await hub.HandleAsync(h,M(Envelope("renew",g)));
                        ch=Read(h);cv=Read(v);
                    }
                    hub.ProveRenewal(Proof(ch,names[i]));
                    hub.ProveRenewal(Proof(cv,Viewer));
                    foreach(var p in new[]{h,v}){
                        Assert.Equal("lease-advanced",Read(p).GetProperty("type").GetString());
                        await hub.HandleAsync(p,M(Envelope("lease-confirm",g)));
                        var lease=Read(p);
                        Assert.Equal(generation,lease.GetProperty("leaseGeneration").GetInt32());
                        Assert.Equal(600000,lease.GetProperty("validForMs").GetInt64());
                    }
                }
                Assert.Equal(4,hub.SessionCount);
            }
            if(cycles==152){
                Assert.True(clock.GetUtcNow()-started>=TimeSpan.FromDays(1));
                // The fourth Host acquired new credentials on recovery at generation five.
                Assert.Equal(new[]{4,4,4,3},rotations);
            }else Assert.All(rotations,count=>Assert.Equal(0,count));
            Assert.Equal(partialPreparation?1:0,coldRotations);
            Assert.Equal(10+2*(rotations.Sum()+coldRotations),ice.Calls.Count);
            Tick(1);
            clock.Advance(600);hub.Expire();Assert.Equal(0,hub.SessionCount);
        }finally{hub.Close();}
    }
#if REALTIME_RENEWAL_TEST
    // Opt-in wall-clock run. Never shorten the proof deadline or skip expiry checks.
    [Fact] public async Task RealtimeInterruptedRenewalSurvivesTwoLeaseBoundaries(){
        var hub=new SessionHub(Settings());
        try{
            var h=Register(hub,true,1,true);var v=Register(hub,false,1,true);
            var grant=Approve(hub,h,v,Request(hub,h,v,true));Bind(hub,h,v,grant);
            async Task WaitWithExpiryChecks(int seconds){
                for(int i=0;i<seconds;i++){
                    await Task.Delay(1000);
                    hub.Expire();
                    foreach(var p in new[]{h,v})Assert.Equal("heartbeat",Read(p).GetProperty("type").GetString());
                    Assert.Equal(1,hub.SessionCount);
                }
            }
            await WaitWithExpiryChecks(41);
            hub.Handle(h,M(Envelope("renew",grant)));
            var old=Read(h);hub.ProveRenewal(Proof(Read(v),Viewer));
            hub.Handle(v,M(Envelope("suspend",grant)));
            foreach(var p in new[]{h,v}){
                Assert.Equal("viewer-request",Read(p).GetProperty("suspendCause").GetString());
                hub.Disconnect(p,true);
            }
            h=Register(hub,true,1,true);v=Register(hub,false,1,true);
            hub.Handle(h,M(Envelope("resume",grant)));hub.Handle(v,M(Envelope("resume",grant)));
            var resumed=Read(h);Read(v);
            Assert.Equal(grant.GetProperty("expires").GetDateTimeOffset(),resumed.GetProperty("expires").GetDateTimeOffset());
            Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(old,Host)));
            Bind(hub,h,v,resumed);
            for(int generation=1;generation<=2;generation++){
                hub.Handle(h,M(Envelope("renew",resumed)));
                hub.ProveRenewal(Proof(Read(h),Host));hub.ProveRenewal(Proof(Read(v),Viewer));
                foreach(var p in new[]{h,v}){
                    Assert.Equal("lease-advanced",Read(p).GetProperty("type").GetString());
                    hub.Handle(p,M(Envelope("lease-confirm",resumed)));
                    var confirmed=Read(p);
                    Assert.Equal(generation,confirmed.GetProperty("leaseGeneration").GetInt32());
                    Assert.InRange(confirmed.GetProperty("validForMs").GetInt64(),50000,60000);
                }
                await WaitWithExpiryChecks(generation==1?42:21);
            }
            hub.Handle(h,M(Envelope("disconnect",resumed)));
            Assert.Equal(0,hub.SessionCount);
        }finally{hub.Close();}
    }
#endif
    [Theory]
    [InlineData(60,12)]
    [InlineData(600,150)] // 150 * 582 s > 24 hours of simulated lease time
    public async Task StreamRenewalRequiresBothFreshProofsAndRetainsChannel(int duration,int cycles)
    {
        var clock=new Clock();var hub=new SessionHub(Settings() with {SessionSeconds=duration},timeProvider:clock);
        try {
            var h=Register(hub,true,1,true);var v=Register(hub,false,1,true);
            var g=Approve(hub,h,v,Request(hub,h,v,true));Bind(hub,h,v,g);
            for(int generation=1;generation<=cycles;generation++){
                // Lease time is virtual, but Peer.RateCheck uses a real one-second window.
                if(generation%15==0)await Task.Delay(1050);
                clock.Advance(duration-18);
                hub.Handle(h,M(Envelope("renew",g)));
                var ch=Read(h);var cv=Read(v);
                Assert.Equal("lease-challenge",ch.GetProperty("type").GetString());
                Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(ch,Viewer)));
                Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(ch,Host,"wrong")));
                hub.ProveRenewal(Proof(ch,Host));
                Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(ch,Host)));
                Assert.False(v.Outbound.Reader.TryRead(out _));
                hub.Handle(h,M(Envelope("lease-confirm",g)));
                Assert.Equal(18000,Read(h).GetProperty("validForMs").GetInt64());
                hub.ProveRenewal(Proof(cv,Viewer));
                Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(cv,Viewer)));
                foreach(var peer in new[]{h,v}){
                    var notice=Read(peer);
                    Assert.Equal("lease-advanced",notice.GetProperty("type").GetString());
                    Assert.Equal(generation,notice.GetProperty("leaseGeneration").GetInt64());
                    hub.Handle(peer,M(Envelope("lease-confirm",g)));
                    Assert.Equal(duration*1000,Read(peer).GetProperty("validForMs").GetInt64());
                }
            }
        }finally{hub.Close();}
    }

    [Theory][InlineData("stop")][InlineData("lost")][InlineData("timeout")][InlineData("expired")][InlineData("legacy")]
    public void StreamProofCannotReviveInterruptedSession(string scenario)
    {
        var clock=new Clock();var hub=new SessionHub(Settings(),timeProvider:clock);
        try {
            var h=Register(hub,true,1,true);var v=Register(hub,false,1,scenario!="legacy");
            var g=Approve(hub,h,v,Request(hub,h,v,true));Bind(hub,h,v,g);
            clock.Advance(42);hub.Handle(h,M(Envelope("renew",g)));
            var ch=Read(h);var cv=Read(v);
            if(scenario=="legacy"){
                Assert.Equal("suspended",ch.GetProperty("type").GetString());
                Assert.Equal("renewal-reconnect",ch.GetProperty("suspendCause").GetString());return;
            }
            hub.ProveRenewal(Proof(cv,Viewer));
            if(scenario=="stop")hub.Handle(v,M(Envelope("disconnect",g)));
            if(scenario=="lost")hub.Disconnect(v,true);
            if(scenario=="expired")clock.Advance(18);
            if(scenario=="timeout"){
                clock.Advance(8);hub.Expire();
                var suspended=Read(h);
                Assert.Equal("suspended",suspended.GetProperty("type").GetString());
                Assert.Equal("renewal-proof-timeout",suspended.GetProperty("suspendCause").GetString());
            }
            Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(ch,Host)));
        }finally{hub.Close();}
    }
    [Theory][InlineData(true)][InlineData(false)]
    public void SuspensionUsesAuthenticatedRoleAndReportsOnlyFirstCause(bool hostFirst){
        var hub=new SessionHub(Settings());
        try{
            var h=Register(hub,true);var v=Register(hub,false);
            var g=Approve(hub,h,v,Request(hub,h,v,true));
            var first=hostFirst?h:v;var second=hostFirst?v:h;
            hub.Handle(first,M(new{type="suspend",sessionId=g.GetProperty("sessionId"),nonce=g.GetProperty("nonce"),suspendCause="forged"}));
            hub.Handle(second,M(Envelope("suspend",g)));
            foreach(var peer in new[]{h,v}){
                Assert.Equal(hostFirst?"host-request":"viewer-request",Read(peer).GetProperty("suspendCause").GetString());
                Assert.False(peer.Outbound.Reader.TryRead(out _));
            }
        }finally{hub.Close();}
    }
    [Theory][InlineData(true)][InlineData(false)]
    public void SuspensionIdentifiesLostSocket(bool hostLost){
        var hub=new SessionHub(Settings());
        try{
            var h=Register(hub,true);var v=Register(hub,false);
            Approve(hub,h,v,Request(hub,h,v,true));
            hub.Disconnect(hostLost?h:v,true);
            Assert.Equal(hostLost?"host-signal-lost":"viewer-signal-lost",Read(hostLost?v:h).GetProperty("suspendCause").GetString());
        }finally{hub.Close();}
    }
    [Fact] public void AvailableModeDoesNotImplyHostConsent(){
        var hub=new SessionHub(Settings());try{var h=Register(hub,true);var v=Register(hub,false);var id=Request(hub,h,v,true);
            hub.Handle(h,M(new{type="approve",sessionId=id}));var grant=Read(h);Read(v);Assert.False(grant.GetProperty("renewable").GetBoolean());
            Assert.Throws<ProtocolException>(()=>hub.Handle(v,M(Envelope("lease-confirm",grant))));
        }finally{hub.Close();}
    }
    [Fact] public void RenewalRequiresFreshAuthenticationOnBothSidesAndKeepsPermissions(){
        var clock=new Clock();var hub=new SessionHub(Settings(),timeProvider:clock);try{
            var h=Register(hub,true);var v=Register(hub,false);var grant=Approve(hub,h,v,Request(hub,h,v,true));Bind(hub,h,v,grant);
            Assert.Throws<ProtocolException>(()=>hub.Handle(h,M(Envelope("renew",grant))));clock.Advance(40);
            Assert.Throws<ProtocolException>(()=>hub.Handle(v,M(Envelope("renew",grant))));
            hub.Handle(h,M(Envelope("renew",grant)));Read(h);Read(v);
            Assert.Throws<ProtocolException>(()=>hub.Handle(h,M(Envelope("resume",grant))));
            hub.Disconnect(h,true);hub.Disconnect(v,true);h=Register(hub,true);v=Register(hub,false);
            hub.Handle(h,M(Envelope("resume",grant)));Assert.False(h.Outbound.Reader.TryRead(out _));clock.Advance(2);
            hub.Handle(v,M(Envelope("resume",grant)));var renewed=Read(h);Read(v);
            Assert.Equal(1,renewed.GetProperty("leaseGeneration").GetInt64());Assert.Equal(60000,renewed.GetProperty("validForMs").GetInt64());
            Assert.Equal(clock.GetUtcNow().AddSeconds(60),renewed.GetProperty("expires").GetDateTimeOffset());
            Assert.NotEqual(grant.GetProperty("nonce").GetString(),renewed.GetProperty("nonce").GetString());Assert.Equal("view-only",renewed.GetProperty("permission").GetString());
            // Ordinary network recovery never obtains another lease extension.
            clock.Advance(5);hub.Handle(h,M(Envelope("suspend",renewed)));Read(h);Read(v);
            hub.Handle(h,M(Envelope("resume",renewed)));hub.Handle(v,M(Envelope("resume",renewed)));var normal=Read(h);Read(v);
            Assert.Equal(renewed.GetProperty("expires").GetDateTimeOffset(),normal.GetProperty("expires").GetDateTimeOffset());Assert.Equal(1,normal.GetProperty("leaseGeneration").GetInt64());
        }finally{hub.Close();}
    }
    [Fact] public void RepeatedRenewalKeepsOneApprovedSessionAndExplicitStopIsTerminal(){
        // Logical clock and synthetic authenticated protocol peers only. This
        // is not a long-duration desktop/video or network benchmark.
        var clock=new Clock();var hub=new SessionHub(Settings(),timeProvider:clock);try{
            var h=Register(hub,true);var v=Register(hub,false);var grant=Approve(hub,h,v,Request(hub,h,v,true));
            var original=grant.GetProperty("sessionId").GetString();var nonces=new HashSet<string>();
            for(int cycle=0;cycle<20;++cycle){
                Assert.Equal(original,grant.GetProperty("sessionId").GetString());Assert.True(nonces.Add(grant.GetProperty("nonce").GetString()!));
                Assert.Equal(cycle,grant.GetProperty("leaseGeneration").GetInt64());Assert.Equal(1,hub.SessionCount);
                Bind(hub,h,v,grant);clock.Advance(40);hub.Handle(h,M(Envelope("renew",grant)));Read(h);Read(v);
                hub.Disconnect(h,true);hub.Disconnect(v,true);h=Register(hub,true);v=Register(hub,false);
                hub.Handle(h,M(Envelope("resume",grant)));Assert.False(h.Outbound.Reader.TryRead(out _));
                hub.Handle(v,M(Envelope("resume",grant)));grant=Read(h);Read(v);Assert.True(grant.GetProperty("renewable").GetBoolean());
            }
            Assert.Equal(20,grant.GetProperty("leaseGeneration").GetInt64());
            hub.Handle(h,M(Envelope("disconnect",grant)));Assert.Equal(0,hub.SessionCount);Read(h);Read(v);
            Assert.Throws<ProtocolException>(()=>hub.Handle(v,M(Envelope("resume",grant))));
        }finally{hub.Close();}
    }
    [Theory]
    [InlineData(25, true)]
    [InlineData(13, true)]
    [InlineData(12, false)]
    [InlineData(6, false)]
    public void RecoveryDuringTenMinuteRenewalKeepsOriginalDeadline(int remaining, bool inPlace){
        var clock=new Clock();
        var hub=new SessionHub(Settings() with {SessionSeconds=600},timeProvider:clock);
        try {
            var h=Register(hub,true,1,true);var v=Register(hub,false,1,true);
            var initial=Approve(hub,h,v,Request(hub,h,v,true));
            Bind(hub,h,v,initial);
            clock.Advance(570);
            hub.Handle(h,M(Envelope("renew",initial)));
            var interrupted=Read(h);
            hub.ProveRenewal(Proof(Read(v),Viewer));
            hub.Handle(v,M(Envelope("suspend",initial)));
            foreach(var p in new[]{h,v}){
                Assert.Equal("suspended",Read(p).GetProperty("type").GetString());
                hub.Disconnect(p,true);
            }
            clock.Advance(30-remaining);
            hub.Expire();
            h=Register(hub,true,1,true);v=Register(hub,false,1,true);
            foreach(var p in new[]{h,v})hub.Handle(p,M(Envelope("resume",initial)));
            var resumed=Read(h);Read(v);
            Assert.NotEqual(initial.GetProperty("nonce").GetString(),resumed.GetProperty("nonce").GetString());
            Assert.Equal(initial.GetProperty("expires").GetDateTimeOffset(),resumed.GetProperty("expires").GetDateTimeOffset());
            Assert.Throws<ProtocolException>(()=>hub.ProveRenewal(Proof(interrupted,Host)));
            Bind(hub,h,v,resumed);
            hub.Handle(h,M(Envelope("renew",resumed)));
            if(!inPlace){
                foreach(var p in new[]{h,v})Assert.Equal("renewal-reconnect",Read(p).GetProperty("suspendCause").GetString());
                clock.Advance(remaining);
                hub.Expire();
                Assert.Equal(0,hub.SessionCount);
                return;
            }
            var hostChallenge=Read(h);var viewerChallenge=Read(v);
            Assert.Equal("lease-challenge",hostChallenge.GetProperty("type").GetString());
            hub.ProveRenewal(Proof(hostChallenge,Host));
            hub.Handle(h,M(Envelope("lease-confirm",resumed)));
            Assert.Equal(remaining*1000L,Read(h).GetProperty("validForMs").GetInt64());
            hub.ProveRenewal(Proof(viewerChallenge,Viewer));
            foreach(var p in new[]{h,v}){
                Assert.Equal("lease-advanced",Read(p).GetProperty("type").GetString());
                hub.Handle(p,M(Envelope("lease-confirm",resumed)));
                var confirmed=Read(p);
                Assert.Equal(1,confirmed.GetProperty("leaseGeneration").GetInt64());
                Assert.Equal(600000,confirmed.GetProperty("validForMs").GetInt64());
            }
        }finally{hub.Close();}
    }
    [Fact] public void MissingParticipantCannotExtendExpiredLease(){
        var clock=new Clock();var hub=new SessionHub(Settings(),timeProvider:clock);try{
            var h=Register(hub,true);var v=Register(hub,false);var g=Approve(hub,h,v,Request(hub,h,v,true));Bind(hub,h,v,g);clock.Advance(40);
            hub.Handle(h,M(Envelope("renew",g)));Read(h);Read(v);hub.Disconnect(h,true);h=Register(hub,true);hub.Handle(h,M(Envelope("resume",g)));
            clock.Advance(20);Assert.Throws<ProtocolException>(()=>hub.Handle(v,M(Envelope("resume",g))));hub.Expire();Assert.Equal(0,hub.SessionCount);
            Assert.Equal("expired",Read(h).GetProperty("reason").GetString());
        }finally{hub.Close();}
    }
    [Fact] public void RevocationDuringRenewalIsTerminal(){
        var clock=new Clock();var hub=new SessionHub(Settings(),timeProvider:clock);try{
            var h=Register(hub,true);var v=Register(hub,false);var g=Approve(hub,h,v,Request(hub,h,v,true));Bind(hub,h,v,g);clock.Advance(40);
            hub.Handle(h,M(Envelope("renew",g)));Read(h);Read(v);hub.RevokeDevice("lease-host");Assert.Equal(0,hub.SessionCount);
            Assert.Throws<ProtocolException>(()=>hub.Handle(v,M(Envelope("resume",g))));
        }finally{hub.Close();}
    }
    [Fact] public void InvalidCapabilityAndDevelopmentUnlimitedConfigurationAreRejected(){
        var hub=new SessionHub(Settings());try{Assert.Throws<ProtocolException>(()=>Register(hub,true,2));}finally{hub.Close();}
        Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Settings()));
    }
    [Fact] public void ProductConfigurationAcceptsShortLeasesAndRejectsUnsafeIntervals(){
        var settings=Settings() with{EnableDesktopEnrollment=true,AllowLegacyCredentials=false,StateDirectory=System.IO.Path.GetFullPath("unused-renewable-state")};
        ServerConfiguration.Validate(settings);
        var error=Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(settings with{SessionSeconds=59}));
        Assert.Contains("60..18000",error.Message);
    }
    [Fact] public void ConfirmationIsNonceBoundAndDoesNotExtendTheLease(){
        var clock=new Clock();var hub=new SessionHub(Settings(),timeProvider:clock);try{
            var h=Register(hub,true);var v=Register(hub,false);var grant=Approve(hub,h,v,Request(hub,h,v,true));
            clock.Advance(5);hub.Handle(v,M(Envelope("lease-confirm",grant)));var confirmed=Read(v);
            Assert.Equal("lease-confirmed",confirmed.GetProperty("type").GetString());Assert.Equal(55000,confirmed.GetProperty("validForMs").GetInt64());Assert.Equal(0,confirmed.GetProperty("leaseGeneration").GetInt64());
            Assert.Throws<ProtocolException>(()=>hub.Handle(v,M(new{type="lease-confirm",sessionId=grant.GetProperty("sessionId").GetString(),nonce=new string('0',64)})));
            clock.Advance(55);hub.Expire();Assert.Equal(0,hub.SessionCount);
        }finally{hub.Close();}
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
