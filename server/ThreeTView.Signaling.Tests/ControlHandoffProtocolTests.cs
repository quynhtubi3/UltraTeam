using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;

namespace ThreeTView.Signaling.Tests;
// Authenticated protocol fixtures, not real Host approval or Windows input.
public sealed class ControlHandoffProtocolTests {
    private const string Host="host_h",Token="fixture-control-token";
    private sealed class Clock:TimeProvider {
        private DateTimeOffset utc=new(2026,11,16,0,0,0,TimeSpan.Zero);private long ticks;
        public override DateTimeOffset GetUtcNow()=>utc;public override long GetTimestamp()=>ticks;public override long TimestampFrequency=>1000000;
        public void Advance(int seconds){utc=utc.AddSeconds(seconds);ticks+=seconds*TimestampFrequency;}
    }
    private sealed class Fixture:IDisposable {
        public Clock Clock {get;}=new();public SessionHub Hub {get;}
        public Peer A {get;} public Peer B {get;} public Peer VA {get;} public Peer VB {get;}
        public JsonElement GA {get;} public JsonElement GB {get;}
        public JsonElement RegisteredA {get;}public JsonElement RegisteredB {get;}
        private readonly Dictionary<string,long> sequence=[];
        private readonly bool roleInvites;
        public Fixture(bool enabled=true,int viewerCapability=1,bool firstController=true,bool roleInvites=false){
            this.roleInvites=roleInvites;
            var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token)));
            var settings=new ServerSettings(8443,"unused","unused",[new(Host,"host",hash),new("a_v","viewer",hash),new("b_v","viewer",hash),new("c_v","viewer",hash)],SessionSeconds:60,MaxSessionsPerViewer:4,MaxViewersPerHost:4,LiveControlHandoff:enabled && !roleInvites);
            Hub=new(settings,timeProvider:Clock);
            A=Register(Host,0);RegisteredA=Take(A,"registered");B=Register(Host,1);RegisteredB=Take(B,"registered");
            VA=Register("a_v",capability:viewerCapability);Take(VA,"registered");VB=Register("b_v",capability:viewerCapability);Take(VB,"registered");
            GA=Approve(A,VA,firstController?"view-control":"view-only");GB=Approve(B,VB,"view-only");
        }
        public Peer Register(string id,int? slot=null,int capability=1){
            var message=new Dictionary<string,object>{{"type","register"},{"deviceId",id},{"token",Token},{"controlHandoffProtocol",capability}};
            if(roleInvites)message["roleInviteProtocol"]=1;
            if(slot is not null){message["hostPoolProtocol"]=1;message["hostSlot"]=slot;}
            return Hub.Register(M(message),new Socket());
        }
        private JsonElement Approve(Peer h,Peer v,string permission){
            Hub.Handle(v,M(new{type="request",hostId=Host}));var request=Take(h,"request");Take(v,"pending");
            Hub.Handle(h,M(new{type="approve",sessionId=request.GetProperty("sessionId").GetString(),permission}));
            var grant=Take(h,"approved");Take(v,"approved");
            Hub.Handle(h,Envelope("format",grant,("width",1280),("height",720),("fps",30),("profile","42e01f")));Take(v,"format");
            string Sdp(string hex)=>"a=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat(hex,32))+"\r\n";
            Hub.Handle(h,Envelope("sdp",grant,("kind","offer"),("sdp",Sdp("AA"))));Take(v,"sdp");
            Hub.Handle(v,Envelope("sdp",grant,("kind","answer"),("sdp",Sdp("BB"))));Take(h,"sdp");return grant;
        }
        public JsonElement Select(Peer h,JsonElement grant,string action="grant"){
            var id=grant.GetProperty("sessionId").GetString()!;sequence.TryGetValue(id,out long next);sequence[id]=++next;
            var message=Envelope("control-select",grant,("action",action),("intentId",Convert.ToHexString(RandomNumberGenerator.GetBytes(16))),("intentSequence",next));Hub.Handle(h,message);return message;
        }
        public void Release(Peer h,JsonElement grant,JsonElement operation,bool clean=true)=>Hub.Handle(h,ReleaseMessage(grant,operation,clean));
        public void Ready(Peer h,JsonElement grant,JsonElement operation,bool ready=true)=>Hub.Handle(h,Envelope("control-ready",grant,("handoffId",operation.GetProperty("handoffId").GetString()!),("controlEpoch",operation.GetProperty("controlEpoch").GetInt64()),("nativeLeaseReady",ready)));
        public void Dispose()=>Hub.Close();
    }
    private static JsonElement M(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static JsonElement Envelope(string type,JsonElement grant,params (string Key,object Value)[] fields){
        var body=new Dictionary<string,object?>{{"type",type},{"sessionId",grant.GetProperty("sessionId").GetString()},{"nonce",grant.GetProperty("nonce").GetString()}};
        foreach(var field in fields)body[field.Key]=field.Value;return M(body);
    }
    private static JsonElement ReleaseMessage(JsonElement grant,JsonElement operation,bool clean=true)=>Envelope("control-released",grant,
        ("handoffId",operation.GetProperty("handoffId").GetString()!),("controlEpoch",operation.GetProperty("controlEpoch").GetInt64()),
        ("nativeGeneration",7L),("epochFenced",clean),("keysReleased",clean),("buttonsReleased",clean),("osLeaseReleased",clean));
    private static List<JsonElement> Drain(Peer peer){var values=new List<JsonElement>();while(peer.Outbound.Reader.TryRead(out var text)){using var document=JsonDocument.Parse(text);values.Add(document.RootElement.Clone());}return values;}
    private static JsonElement Take(Peer peer,string type){var value=Drain(peer).FirstOrDefault(m=>m.GetProperty("type").GetString()==type);Assert.True(value.ValueKind==JsonValueKind.Object,"Expected "+type);return value;}
    [Theory][InlineData(true)][InlineData(false)]
    public void OnlyTheInvitedHostAnswersOnceAndSiblingSessionIsUntouched(bool accepted){
        using var f=new Fixture(roleInvites:true);
        f.Hub.Handle(f.VA,Envelope("role-invite",f.GA));
        var invite=Take(f.A,"role-invited").GetProperty("inviteId").GetString()!;
        Take(f.VA,"role-invited");
        var answer=Envelope("role-answer",f.GA,("inviteId",invite),("accepted",accepted));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.VA,answer));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.B,answer));
        f.Hub.Handle(f.A,answer);
        Assert.Equal(accepted,Take(f.VA,"role-invite-result").GetProperty("accepted").GetBoolean());
        Take(f.A,"role-invite-result");
        f.Hub.Handle(f.A,answer);Assert.Empty(Drain(f.VA));Assert.Empty(Drain(f.A));
        Assert.Empty(Drain(f.B));Assert.Empty(Drain(f.VB));Assert.Equal(2,f.Hub.SessionCount);
    }
    [Fact] public void ExpiredRoleInvitationCannotBeAcceptedAndLegacyPeerCannotInvite(){
        using var legacy=new Fixture();
        Assert.False(legacy.GA.TryGetProperty("roleInviteProtocol",out _));
        Assert.Throws<ProtocolException>(()=>legacy.Hub.Handle(legacy.VA,Envelope("role-invite",legacy.GA)));
        using var f=new Fixture(roleInvites:true);
        Assert.Equal(1,f.GA.GetProperty("roleInviteProtocol").GetInt32());
        Assert.False(f.GB.TryGetProperty("roleInviteProtocol",out _)); // view-only
        f.Hub.Handle(f.VA,Envelope("role-invite",f.GA));Take(f.VA,"role-invited");
        var invite=Take(f.A,"role-invited").GetProperty("inviteId").GetString()!;
        f.Clock.Advance(31);
        f.Hub.Handle(f.A,Envelope("role-answer",f.GA,("inviteId",invite),("accepted",true)));
        Assert.Empty(Drain(f.VA));Assert.Equal(2,f.Hub.SessionCount);
    }
    [Theory][InlineData(true,"role-change-released")][InlineData(false,"role-cleanup-failed")]
    public void AcceptedRoleChangeRequiresCleanupFromExactHost(bool clean,string reason){
        using var f=new Fixture(roleInvites:true);
        f.Hub.Handle(f.VA,Envelope("role-invite",f.GA));
        var invite=Take(f.A,"role-invited").GetProperty("inviteId").GetString()!;
        f.Hub.Handle(f.A,Envelope("role-answer",f.GA,("inviteId",invite),("accepted",true)));
        Assert.Equal(invite,Take(f.A,"role-release").GetProperty("inviteId").GetString());
        var receipt=Envelope("role-released",f.GA,("inviteId",invite),("nativeGeneration",5),
            ("epochFenced",true),("keysReleased",clean),("buttonsReleased",true),("osLeaseReleased",true));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.VA,receipt));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.B,receipt));
        Assert.Equal(2,f.Hub.SessionCount);
        f.Hub.Handle(f.A,receipt);
        Assert.Equal(reason,Take(f.VA,"ended").GetProperty("reason").GetString());
        Assert.Equal(1,f.Hub.SessionCount);
        Assert.Empty(Drain(f.B));Assert.Empty(Drain(f.VB));
    }
    [Fact] public void MissingRoleReleaseReceiptTimesOutOnlyTheOriginalSession(){
        using var f=new Fixture(roleInvites:true);
        f.Hub.Handle(f.VA,Envelope("role-invite",f.GA));
        var invite=Take(f.A,"role-invited").GetProperty("inviteId").GetString()!;
        f.Hub.Handle(f.A,Envelope("role-answer",f.GA,("inviteId",invite),("accepted",true)));
        f.Clock.Advance(6);f.Hub.Expire();
        Assert.Equal("role-cleanup-timeout",Take(f.VA,"ended").GetProperty("reason").GetString());
        Assert.Equal(1,f.Hub.SessionCount);
    }
    [Theory][InlineData("join")][InlineData("host-invite")][InlineData("parallel")][InlineData("expire")][InlineData("disconnect")][InlineData("revoke")]
    public Task ReversePairRequiresBothAuthenticatedRolesAndSingleUseTickets(string outcome)=>RunReverse(outcome);
    internal static async Task RunReverse(string outcome,Func<Task>? pendingAction=null,Func<Task>? releasedAction=null){
        var clock=new Clock();var directory=new DesktopDirectory(clock);
        DesktopEnrollmentReply Enroll(){
            using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var challenge=directory.Begin(new(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
            var signature=key.SignData(Convert.FromBase64String(challenge.Challenge),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return directory.Activate(directory.Verify(new(challenge.ChallengeId,Convert.ToBase64String(signature))),true);
        }
        var a=Enroll();var b=Enroll();
        var hub=new SessionHub(new(8443,"unused","unused",[],MaxViewersPerHost:4,MaxSessionsPerViewer:4),directory,timeProvider:clock);
        Peer Host(DesktopEnrollmentReply d,int slot=0)=>hub.Register(M(new{type="register",deviceId=d.HostDeviceId,token=d.HostToken,hostPoolProtocol=1,hostSlot=slot,roleInviteProtocol=1,roleReverseProtocol=1,chatProtocol=1,hostRoleInvite=true,viewerRoomProtocol=2}),new Socket());
        Peer Viewer(DesktopEnrollmentReply d)=>hub.Register(M(new{type="register",deviceId=d.ViewerDeviceId,token=d.ViewerToken,roleInviteProtocol=1,roleReverseProtocol=1,chatProtocol=1,hostRoleInvite=outcome=="host-invite",viewerRoomProtocol=outcome=="parallel"?2:1}),new Socket());
        try{
            var h=Host(b);var v=Viewer(a);var reverseHost=Host(a);var reverseViewer=Viewer(b);
            var parallel=new List<(Peer Host,Peer Viewer,JsonElement Grant)>();
            Peer? additionalViewer=null;
            if(outcome=="parallel"){
                var c=Enroll();var d=Enroll();
                foreach(var (source,target) in new[]{(a,c),(b,d)}){
                    var host=Host(target);var viewer=Viewer(source);
                    hub.Handle(viewer,M(new{type="request",hostId=target.HostDeviceId,password=target.TemporaryPassword}));
                    var req=Take(host,"request");
                    hub.Handle(host,M(new{type="approve",sessionId=req.GetProperty("sessionId").GetString(),permission="view-control"}));
                    parallel.Add((host,viewer,Take(host,"approved")));Take(viewer,"approved");
                }
                additionalViewer=Viewer(Enroll());
            }
            hub.Handle(v,M(new{type="request",hostId=b.HostDeviceId,password=b.TemporaryPassword}));
            var sessionId=Take(h,"request").GetProperty("sessionId").GetString();
            Assert.Throws<ProtocolException>(()=>hub.Handle(reverseViewer,M(new{type="request",hostId=a.HostDeviceId,password=a.TemporaryPassword})));
            hub.Handle(h,M(new{type="approve",sessionId,permission="view-control",chatAllowed=true}));
            var grant=Take(h,"approved");Take(v,"approved");
            Assert.Equal(outcome=="parallel",grant.TryGetProperty("viewerRoomProtocol",out var room)&&room.GetInt32()==2);
            if(additionalViewer is not null){
                var additionalHost=Host(b,1);
                hub.Handle(additionalViewer,M(new{type="request",hostId=b.HostDeviceId,password=b.TemporaryPassword}));
                var req=Take(additionalHost,"request");
                hub.Handle(additionalHost,M(new{type="approve",sessionId=req.GetProperty("sessionId").GetString(),permission="view-only"}));
                parallel.Add((additionalHost,additionalViewer,Take(additionalHost,"approved")));Take(additionalViewer,"approved");
            }
            Assert.Equal(2,grant.GetProperty("roleInviteProtocol").GetInt32());
            hub.Handle(h,Envelope("format",grant,("width",1280),("height",720),("fps",30),("profile","42e01f")));
            string Sdp(string hex)=>"a=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat(hex,32))+"\r\n";
            hub.Handle(h,Envelope("sdp",grant,("kind","offer"),("sdp",Sdp("AA"))));
            hub.Handle(v,Envelope("sdp",grant,("kind","answer"),("sdp",Sdp("BB"))));
            bool fromHost=outcome=="host-invite";
            Assert.Equal(fromHost,grant.TryGetProperty("hostRoleInvite",out _));
            var inviter=fromHost?h:v;
            var responder=fromHost?v:h;
            if(!fromHost)Assert.Throws<ProtocolException>(()=>hub.Handle(h,Envelope("role-invite",grant)));
            hub.Handle(inviter,Envelope("role-invite",grant));
            var prompt=Take(h,"role-invited");
            Assert.Equal(fromHost,prompt.GetProperty("hostInvited").GetBoolean());
            var invite=prompt.GetProperty("inviteId").GetString()!;
            var accept=Envelope("role-answer",grant,("inviteId",invite),("accepted",true));
            Assert.Throws<ProtocolException>(()=>hub.Handle(inviter,accept));
            if(pendingAction!=null)await pendingAction();
            hub.Handle(responder,accept);
            hub.Handle(h,Envelope("role-released",grant,("inviteId",invite),("nativeGeneration",5),
                ("epochFenced",true),("keysReleased",true),("buttonsReleased",true),("osLeaseReleased",true)));
            JsonElement Join(Peer old)=>M(new{type="role-join",sessionId,ticket=Take(old,"role-join-ready").GetProperty("ticket").GetString()});
            var forHost=Join(v);var forViewer=Join(h);
            if(releasedAction!=null)await releasedAction();
            Assert.Throws<ProtocolException>(()=>hub.Handle(reverseHost,forViewer));
            Assert.Throws<ProtocolException>(()=>hub.Handle(v,forViewer));
            hub.Handle(reverseHost,forHost);
            Assert.Throws<ProtocolException>(()=>hub.Handle(reverseHost,forHost));
            Assert.DoesNotContain(Drain(reverseHost),m=>m.GetProperty("type").GetString()=="approved");
            if(outcome=="expire"){
                clock.Advance(16);Assert.Throws<ProtocolException>(()=>hub.Handle(reverseViewer,forViewer));
                hub.Expire();Assert.Equal(0,hub.SessionCount);return;
            }
            if(outcome is "disconnect" or "revoke"){
                if(outcome=="disconnect")hub.Disconnect(reverseHost,true);
                else hub.RevokeDevice(b.DeviceId);
                Assert.Throws<ProtocolException>(()=>hub.Handle(reverseViewer,forViewer));
                Assert.Equal(0,hub.SessionCount);return;
            }
            hub.Handle(reverseViewer,forViewer);
            var request=Take(reverseHost,"role-request");var pending=Take(reverseViewer,"pending");
            Assert.Equal(b.ViewerDeviceId,request.GetProperty("viewerId").GetString());
            Assert.Equal(a.HostDeviceId,pending.GetProperty("hostId").GetString());
            Assert.Equal(request.GetProperty("sessionId").GetString(),pending.GetProperty("sessionId").GetString());
            Assert.NotEqual(sessionId,pending.GetProperty("sessionId").GetString());
            Assert.Throws<ProtocolException>(()=>hub.Handle(reverseViewer,forViewer));
            Assert.Equal(1+parallel.Count,hub.SessionCount);
            hub.Handle(reverseHost,M(new{type="approve",sessionId=request.GetProperty("sessionId").GetString(),permission="view-control"}));
            var reversed=Take(reverseViewer,"approved");
            Assert.Equal(a.HostDeviceId,reversed.GetProperty("hostId").GetString());
            Assert.Equal(b.ViewerDeviceId,reversed.GetProperty("viewerId").GetString());
            Assert.NotEqual(grant.GetProperty("nonce").GetString(),reversed.GetProperty("nonce").GetString());
            hub.Handle(reverseHost,Envelope("format",reversed,("width",1280),("height",720),("fps",30),("profile","42e01f")));
            hub.Handle(reverseHost,Envelope("sdp",reversed,("kind","offer"),("sdp",Sdp("BB"))));Take(reverseViewer,"sdp");
            hub.Handle(reverseViewer,Envelope("sdp",reversed,("kind","answer"),("sdp",Sdp("AA"))));Take(reverseHost,"sdp");
            foreach(var (host,viewer,original) in parallel){
                hub.Handle(host,Envelope("format",original,("width",1280),("height",720),("fps",30),("profile","42e01f")));
                Assert.Equal(original.GetProperty("sessionId").GetString(),Take(viewer,"format").GetProperty("sessionId").GetString());
            }
        }finally{hub.Close();}
    }
    [Fact] public void CanceledInviteCannotApproveAReplacementInvite(){
        using var f=new Fixture(roleInvites:true);
        string Invite(){
            f.Hub.Handle(f.VA,Envelope("role-invite",f.GA));
            Take(f.VA,"role-invited");
            return Take(f.A,"role-invited").GetProperty("inviteId").GetString()!;
        }
        var old=Invite();
        f.Hub.Handle(f.VA,Envelope("role-cancel",f.GA,("inviteId",old)));
        Assert.False(Take(f.A,"role-invite-result").GetProperty("accepted").GetBoolean());
        Take(f.VA,"role-invite-result");
        var current=Invite();Assert.NotEqual(old,current);
        f.Hub.Handle(f.A,Envelope("role-answer",f.GA,("inviteId",old),("accepted",true)));
        Assert.Empty(Drain(f.VA));
        f.Hub.Handle(f.A,Envelope("role-answer",f.GA,("inviteId",current),("accepted",true)));
        Assert.True(Take(f.VA,"role-invite-result").GetProperty("accepted").GetBoolean());
    }
    [Fact] public void RequestOnlyNotifiesAndViewerCannotSelectOrSupplyProof(){
        using var f=new Fixture();f.Hub.Handle(f.VB,Envelope("control-request",f.GB));Assert.True(Take(f.B,"control-requested").GetProperty("requested").GetBoolean());
        Assert.Empty(Drain(f.VB));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.VB,Envelope("control-select",f.GB,("action","grant"),("intentId",new string('1',32)),("intentSequence",1))));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.VB,Envelope("control-released",f.GB,("handoffId",new string('1',32)),("controlEpoch",1))));
        Assert.Equal(2,f.Hub.SessionCount);
    }
    [Theory][InlineData(false,1)][InlineData(true,0)]
    public void LegacyOrDisabledEndpointsNeverGainLiveHandoff(bool enabled,int capability){
        using var f=new Fixture(enabled,capability);Assert.False(f.GB.GetProperty("controlHandoff").GetBoolean());
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.VB,Envelope("control-request",f.GB)));
    }
    [Fact] public void HostSelectionRequiresOldReleaseThenExactTargetReadiness(){
        using var f=new Fixture();Assert.Equal(64,f.GA.GetProperty("controlToken").GetString()!.Length);Assert.Equal("",f.GB.GetProperty("controlToken").GetString());
        f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");Take(f.VA,"control-revoke");Assert.Empty(Drain(f.B));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.B,ReleaseMessage(f.GA,revoke)));
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.A,Envelope("control-released",f.GA,("nonce",new string('0',64)),("handoffId",revoke.GetProperty("handoffId").GetString()!),("controlEpoch",revoke.GetProperty("controlEpoch").GetInt64()))));
        f.Release(f.A,f.GA,revoke);var prepare=Take(f.B,"control-prepare");Assert.Empty(Drain(f.VB));
        Assert.Throws<ProtocolException>(()=>f.Ready(f.A,f.GA,prepare));
        f.Ready(f.B,f.GB,prepare);var commit=Take(f.B,"control-commit");var viewer=Take(f.VB,"control-commit");
        Assert.Equal("view-control",commit.GetProperty("permission").GetString());Assert.Equal(commit.GetProperty("controlToken").GetString(),viewer.GetProperty("controlToken").GetString());
        Assert.NotEqual(f.GA.GetProperty("controlToken").GetString(),commit.GetProperty("controlToken").GetString());Assert.Equal(64,commit.GetProperty("controlToken").GetString()!.Length);
        Assert.Equal("view-only",Take(f.VA,"control-commit").GetProperty("permission").GetString());Assert.Equal(2,f.Hub.SessionCount);
    }
    [Fact] public void RevokeKeepsBothSessionsAndNeverOffersAnotherController(){
        using var f=new Fixture();f.Select(f.B,f.GB,"revoke");var revoke=Take(f.A,"control-revoke");f.Release(f.A,f.GA,revoke);
        Assert.Equal("view-only",Take(f.B,"control-status").GetProperty("stage").GetString());Assert.Equal(2,f.Hub.SessionCount);
        Assert.DoesNotContain(Drain(f.VB),m=>m.GetProperty("type").GetString()=="control-prepare");
    }
    [Fact] public void TimeoutAndLateReleaseRequireFreshIntentAndFreshToken(){
        using var f=new Fixture();var select=f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");
        f.Clock.Advance(5);f.Hub.Expire();Drain(f.B);Drain(f.VB);f.Release(f.A,f.GA,revoke);
        Assert.DoesNotContain(Drain(f.B),m=>m.GetProperty("type").GetString()=="control-prepare");
        f.Hub.Handle(f.B,select);Assert.Equal("stale",Take(f.B,"control-status").GetProperty("stage").GetString());
        f.Select(f.B,f.GB);var prepare=Take(f.B,"control-prepare");Assert.NotEqual(revoke.GetProperty("handoffId").GetString(),prepare.GetProperty("handoffId").GetString());
        f.Ready(f.B,f.GB,prepare);Assert.Equal("view-control",Take(f.VB,"control-commit").GetProperty("permission").GetString());
    }
    [Fact] public void FailedNativeProofBlocksFurtherInitialControlApprovals(){
        using var f=new Fixture();f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");f.Release(f.A,f.GA,revoke,false);
        Assert.DoesNotContain(Drain(f.B),m=>m.GetProperty("type").GetString()=="control-prepare");
        var h=f.Register(Host,2);Take(h,"registered");var v=f.Register("c_v");Take(v,"registered");
        f.Hub.Handle(v,M(new{type="request",hostId=Host}));var request=Take(h,"request");Take(v,"pending");
        f.Hub.Handle(h,M(new{type="approve",sessionId=request.GetProperty("sessionId").GetString(),permission="view-control"}));Take(h,"control-unavailable");
        Assert.DoesNotContain(Drain(v),m=>m.GetProperty("type").GetString()=="approved");
    }
    [Fact] public void ExpirationDuringTransitionCannotElevateOrResume(){
        using var f=new Fixture();f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");f.Clock.Advance(60);f.Hub.Expire();
        Assert.Equal(0,f.Hub.SessionCount);f.Release(f.A,f.GA,revoke);
        Assert.Throws<ProtocolException>(()=>f.Ready(f.B,f.GB,revoke));
        Assert.DoesNotContain(Drain(f.VB),m=>m.GetProperty("type").GetString()=="control-commit");
    }
    [Fact] public void DisconnectIsNotReleaseButBoundHostCanAcknowledgeAfterRemoval(){
        using var f=new Fixture();f.Hub.Disconnect(f.VA);var revoke=Take(f.A,"control-revoke");
        Drain(f.B);f.Select(f.B,f.GB);Assert.Equal("busy",Take(f.B,"control-status").GetProperty("stage").GetString());
        f.Release(f.A,f.GA,revoke);f.Select(f.B,f.GB);var prepare=Take(f.B,"control-prepare");f.Ready(f.B,f.GB,prepare);Take(f.VB,"control-commit");
        Assert.Equal(1,f.Hub.SessionCount);
    }
    [Fact] public void PreparedTargetCleanupCannotBeAcknowledgedByOldHost(){
        using var f=new Fixture();f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");f.Release(f.A,f.GA,revoke);var prepare=Take(f.B,"control-prepare");
        f.Clock.Advance(5);f.Hub.Expire();Assert.Throws<ProtocolException>(()=>f.Release(f.A,f.GA,revoke));
        f.Release(f.B,f.GB,prepare);f.Select(f.B,f.GB);Take(f.B,"control-prepare");
    }
    [Fact] public void RecoveryRequiresFreshHostRegistrationChallengeAndCannotBeReplayed(){
        using var f=new Fixture();f.Select(f.B,f.GB);Take(f.A,"control-revoke");f.Clock.Advance(5);f.Hub.Expire();Drain(f.B);
        var oldChallenge=f.RegisteredB.GetProperty("controlRecoveryChallenge").GetString()!;
        f.Hub.Handle(f.B,M(new{type="control-recovered",challenge=oldChallenge,nativeMutexBarrier=true}));
        f.Select(f.B,f.GB);Assert.Equal("busy",Take(f.B,"control-status").GetProperty("stage").GetString());
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.VB,M(new{type="control-recovered",challenge=oldChallenge,nativeMutexBarrier=true})));
        f.Hub.Disconnect(f.A);var fresh=f.Register(Host,0);var registered=Take(fresh,"registered");
        var recovery=M(new{type="control-recovered",challenge=registered.GetProperty("controlRecoveryChallenge").GetString(),nativeMutexBarrier=true});
        f.Hub.Handle(fresh,recovery);Assert.Throws<ProtocolException>(()=>f.Hub.Handle(fresh,recovery));
        Drain(f.B);f.Select(f.B,f.GB);var prepare=Take(f.B,"control-prepare");f.Ready(f.B,f.GB,prepare);Take(f.VB,"control-commit");
    }
    [Fact] public void RecoveryChallengeExpiresAndMalformedProofIsRejected(){
        using var f=new Fixture();f.Clock.Advance(10);
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.A,M(new{type="control-recovered",challenge=f.RegisteredA.GetProperty("controlRecoveryChallenge").GetString(),nativeMutexBarrier=true})));
        f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.A,Envelope("control-released",f.GA,("handoffId",revoke.GetProperty("handoffId").GetString()!),("controlEpoch","1"))));
    }
    [Fact] public void SiblingHostAndViewerCannotApproveTargetReadiness(){
        using var f=new Fixture();
        Assert.Throws<ProtocolException>(()=>f.Hub.Handle(f.A,Envelope("control-select",f.GB,("action","grant"),("intentId",new string('1',32)),("intentSequence",1))));
        f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");f.Release(f.A,f.GA,revoke);var prepare=Take(f.B,"control-prepare");
        Assert.Throws<ProtocolException>(()=>f.Ready(f.VB,f.GB,prepare));Assert.Empty(Drain(f.VB));
        f.Ready(f.B,f.GB,prepare);Take(f.VB,"control-commit");
    }
    [Fact] public void CancellationWhileTargetPreparesCannotRestoreItsSession(){
        using var f=new Fixture();f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");f.Release(f.A,f.GA,revoke);var prepare=Take(f.B,"control-prepare");
        f.Hub.Handle(f.VB,Envelope("disconnect",f.GB));f.Release(f.B,f.GB,prepare);
        Assert.Equal(1,f.Hub.SessionCount);Assert.Throws<ProtocolException>(()=>f.Ready(f.B,f.GB,prepare));
        Assert.DoesNotContain(Drain(f.VB),m=>m.GetProperty("type").GetString()=="control-commit");
        f.Select(f.A,f.GA);var next=Take(f.A,"control-prepare");f.Ready(f.A,f.GA,next);Take(f.VA,"control-commit");
    }
    [Fact] public void RecoveryPreservesEpochFloorForSurvivingViewer(){
        using var f=new Fixture();f.Select(f.B,f.GB);var revoke=Take(f.A,"control-revoke");f.Release(f.A,f.GA,revoke);var prepare=Take(f.B,"control-prepare");
        f.Ready(f.B,f.GB,prepare);Take(f.VB,"control-commit");
        f.Hub.Disconnect(f.B);var lost=Take(f.VB,"control-revoke");
        var fresh=f.Register(Host,1);var registered=Take(fresh,"registered");
        f.Hub.Handle(fresh,M(new{type="control-recovered",challenge=registered.GetProperty("controlRecoveryChallenge").GetString(),nativeMutexBarrier=true}));
        Drain(f.A);f.Select(f.A,f.GA);var next=Take(f.A,"control-prepare");
        Assert.True(next.GetProperty("controlEpoch").GetInt64()>lost.GetProperty("controlEpoch").GetInt64());
        f.Ready(f.A,f.GA,next);Take(f.VA,"control-commit");
    }
    [Fact] public void LiveConfigurationIsExplicitAndCannotCombineWithUnqualifiedRenewableMode(){
        var state=System.IO.Path.GetFullPath("unused-control-state");
        var settings=new ServerSettings(8443,"unused","unused",[],EnableDesktopEnrollment:true,AllowLegacyCredentials:false,StateDirectory:state,MaxViewersPerHost:4,LiveControlHandoff:true);
        ServerConfiguration.Validate(settings);
        foreach(var bad in new[]{settings with{RenewableSessions=true},settings with{AllowLegacyCredentials=true},settings with{StateDirectory=null},settings with{MaxViewersPerHost=5}})
            Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(bad));
    }
    [Fact] public void UnknownCapabilityDoesNotSilentlyEnableControl(){
        using var f=new Fixture();Assert.Throws<ProtocolException>(()=>f.Register(Host,2,2));
    }
    [Theory][InlineData(false,false,false)][InlineData(false,true,false)][InlineData(true,false,false)][InlineData(true,true,false)]
    [InlineData(false,false,true)][InlineData(false,true,true)][InlineData(true,false,true)][InlineData(true,true,true)]
    public void ProductCredentialExpiryOrRevocationStopsElevationBeforePeriodicPruning(bool expired,bool viewer,bool beforeApproval){
        var clock=new Clock();var directory=new DesktopDirectory(clock);
        DesktopEnrollmentReply Enroll(){using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var challenge=directory.Begin(new(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
            var proof=new DesktopEnrollmentRequest(challenge.ChallengeId,Convert.ToBase64String(key.SignData(Convert.FromBase64String(challenge.Challenge),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
            return directory.Activate(directory.Verify(proof),applicationPassword:true);
        }
        var host=Enroll();var client=Enroll();
        var settings=new ServerSettings(8443,"unused","unused",[],PendingSeconds:120,SessionSeconds:600,EnableDesktopEnrollment:true,AllowLegacyCredentials:false,MaxViewersPerHost:4,LiveControlHandoff:true);
        var hub=new SessionHub(settings,directory,timeProvider:clock);
        try{
            var h=hub.Register(M(new{type="register",deviceId=host.HostDeviceId,token=host.HostToken,hostPoolProtocol=1,hostSlot=0,controlHandoffProtocol=1}),new Socket());Take(h,"registered");
            var v=hub.Register(M(new{type="register",deviceId=client.ViewerDeviceId,token=client.ViewerToken,controlHandoffProtocol=1}),new Socket());Take(v,"registered");
            hub.Handle(v,M(new{type="request",hostId=host.HostDeviceId,password=host.TemporaryPassword}));var request=Take(h,"request");Take(v,"pending");
            void InvalidateCredential(){
                if(expired){clock.Advance(60);var survivor=viewer?host:client;
                    Assert.NotNull(directory.RenewApplication(new(survivor.DeviceId,survivor.HostToken)));clock.Advance(30);
                }else{var device=viewer?client:host;Assert.True(directory.EndApplication(new(device.DeviceId,device.HostToken)));}
                Assert.Null(directory.Credential(viewer?client.ViewerDeviceId:host.HostDeviceId));
                Assert.NotNull(directory.Credential(viewer?host.HostDeviceId:client.ViewerDeviceId));
            }
            if(beforeApproval){
                InvalidateCredential();hub.Handle(h,M(new{type="approve",sessionId=request.GetProperty("sessionId").GetString(),permission="view-control"}));
                Assert.Equal(0,hub.SessionCount);Assert.Equal("expired",Take(h,"ended").GetProperty("reason").GetString());
                Assert.DoesNotContain(Drain(v),m=>m.GetProperty("type").GetString()=="approved");return;
            }
            hub.Handle(h,M(new{type="approve",sessionId=request.GetProperty("sessionId").GetString(),permission="view-only"}));var grant=Take(h,"approved");Take(v,"approved");
            hub.Handle(h,Envelope("format",grant,("width",1280),("height",720),("fps",30),("profile","42e01f")));Take(v,"format");
            string Sdp(string hex)=>"a=rtpmap:96 H264/90000\r\na=fingerprint:sha-256 "+string.Join(':',Enumerable.Repeat(hex,32))+"\r\n";
            hub.Handle(h,Envelope("sdp",grant,("kind","offer"),("sdp",Sdp("AA"))));Take(v,"sdp");
            hub.Handle(v,Envelope("sdp",grant,("kind","answer"),("sdp",Sdp("BB"))));Take(h,"sdp");
            InvalidateCredential();
            // Deliberately do not call hub.Expire(): a live socket is not proof
            // that the product credential still authorizes a new control grant.
            hub.Handle(h,Envelope("control-select",grant,("action","grant"),("intentId",new string('1',32)),("intentSequence",1)));
            Assert.Equal(0,hub.SessionCount);Assert.Equal("expired",Take(h,"ended").GetProperty("reason").GetString());
            Assert.DoesNotContain(Drain(v),m=>m.GetProperty("type").GetString()=="control-commit");
        }finally{hub.Close();}
    }
    private sealed class GatedIce:IExternalIceIssuer {
        public readonly TaskCompletionSource Gate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;public bool Fail;
        public async Task<ExternalIceGrant> IssueAsync(DateTimeOffset expires,CancellationToken cancellation){
            Interlocked.Increment(ref Calls);await Gate.Task.WaitAsync(cancellation);
            if(Fail)throw new TurnIssuanceException();return new([],expires.AddSeconds(15));
        }
    }
    [Theory][InlineData("success")][InlineData("failure")][InlineData("disconnect")]
    public async Task PendingExternalIceCannotCreatePrematureNativeCleanupCommands(string mode){
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Token)));var issuer=new GatedIce{Fail=mode=="failure"};
        var settings=new ServerSettings(8443,"unused","unused",[new("ice-host","host",hash),new("ice-viewer","viewer",hash)],MaxViewersPerHost:4,LiveControlHandoff:true,CloudflareTurn:new(new string('A',32),"unused.token"));
        var hub=new SessionHub(settings,externalIce:issuer);
        try{
            var h=hub.Register(M(new{type="register",deviceId="ice-host",token=Token,hostPoolProtocol=1,hostSlot=0,controlHandoffProtocol=1}),new Socket());Take(h,"registered");
            var v=hub.Register(M(new{type="register",deviceId="ice-viewer",token=Token,controlHandoffProtocol=1}),new Socket());Take(v,"registered");
            await hub.HandleAsync(v,M(new{type="request",hostId="ice-host"}));var request=Take(h,"request");Take(v,"pending");
            var pending=hub.HandleAsync(h,M(new{type="approve",sessionId=request.GetProperty("sessionId").GetString(),permission="view-control"}));
            Assert.Equal(2,issuer.Calls);Assert.False(pending.IsCompleted);Assert.Empty(Drain(h));Assert.Empty(Drain(v));
            if(mode=="disconnect")hub.Disconnect(h);
            issuer.Gate.SetResult();await pending;
            var hostEvents=Drain(h);var viewerEvents=Drain(v);
            Assert.DoesNotContain(hostEvents,m=>m.GetProperty("type").GetString()=="control-revoke");
            if(mode=="success"){
                var approved=Assert.Single(hostEvents,m=>m.GetProperty("type").GetString()=="approved");
                Assert.True(approved.GetProperty("controlHandoff").GetBoolean());Assert.Equal(64,approved.GetProperty("controlToken").GetString()!.Length);
            }else{
                Assert.Equal(0,hub.SessionCount);Assert.DoesNotContain(hostEvents.Concat(viewerEvents),m=>m.GetProperty("type").GetString()=="approved");
            }
            // Fake issuance only; no Cloudflare API, allocation or media sent.
        }finally{issuer.Gate.TrySetResult();hub.Close();}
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
