using System.IO;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class SessionDiagnosticsTests {
    [Fact] public void DisplayDiagnosticsSeparatePhysicalSizeFromEncodedVideo(){
        var safe=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="codec",width=1600,height=900,
            desktopWidth=1920,desktopHeight=1080,systemDpi=115,physicalMatch=false,perMonitor=true,device="SECRET"}))!;
        Assert.DoesNotContain("SECRET",safe);
        using var doc=JsonDocument.Parse(safe);
        Assert.Equal(1920,doc.RootElement.GetProperty("desktopWidth").GetInt32());
        Assert.Equal(1600,doc.RootElement.GetProperty("width").GetInt32());
        Assert.Equal(115,doc.RootElement.GetProperty("systemDpi").GetInt32());
        Assert.False(doc.RootElement.GetProperty("physicalMatch").GetBoolean());
        var malformed=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="codec",
            systemDpi=0,physicalMatch="SECRET",desktopWidth=-5,desktopHeight=999999}))!;
        Assert.DoesNotContain("SECRET",malformed);Assert.DoesNotContain("desktop",malformed);Assert.DoesNotContain("systemDpi",malformed);
        var timing=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="transport-timing",stage="suspended",role="host",
            mouseApplied=20,keyApplied=3,inputDropped=1,releaseFailures=-1,x=400,key="SECRET"}))!;
        Assert.Contains("mouseApplied",timing);Assert.Contains("inputDropped",timing);
        Assert.DoesNotContain("releaseFailures",timing);Assert.DoesNotContain("SECRET",timing);
        using var timingDoc=JsonDocument.Parse(timing);
        Assert.False(timingDoc.RootElement.TryGetProperty("x",out _));
    }
    [Fact] public void TransportEstimateCanExpireWithoutExpiringPermission(){
        var row=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new {type="transport-timing",stage="renewed",role="viewer",
            generation=1,leaseRemainingMs=590000,turnEstimateMs=-12000,transportAgeMs=627000,credential="SECRET",nonce="SECRET",username="SECRET"}))!;
        Assert.DoesNotContain("SECRET",row);
        using var doc=JsonDocument.Parse(row);
        Assert.Equal(-12000,doc.RootElement.GetProperty("turnEstimateMs").GetInt64());
        Assert.Equal(590000,doc.RootElement.GetProperty("leaseRemainingMs").GetInt64());
        Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="transport-timing",stage="SECRET",role="viewer"})));
    }
    [Fact] public void CleanupTimingKeepsBoundedNumbersAndRoleWithoutSecrets(){
        var line=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="signaling-cleanup",interruptMs=19220.2,shutdownMs=1.0,readerJoinMs=2.0,websocketCloseMs=3.0,handlesCloseMs=4.0,totalMs=10.0,role="host",hostSlot=3,token="SECRET",url="SECRET",reason="SECRET"}))!;
        Assert.Contains("19220.2",line);Assert.Contains("\"hostSlot\":3",line);Assert.DoesNotContain("SECRET",line);
        var bad=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="signaling-cleanup",interruptMs=-1,shutdownMs=600001,readerJoinMs="SECRET",role="SECRET",hostSlot=4}))!;
        Assert.DoesNotContain("interruptMs",bad);Assert.DoesNotContain("shutdownMs",bad);Assert.DoesNotContain("readerJoinMs",bad);Assert.DoesNotContain("hostSlot",bad);Assert.DoesNotContain("SECRET",bad);
    }
    [Fact] public void SourceMonotonicClockSurvivesFilteringWithoutTrustingMalformedValues(){
        var safe=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="state",state="Backoff",nativeQpcUs=123456789L,token="SECRET"}))!;
        Assert.Contains("123456789",safe);Assert.DoesNotContain("SECRET",safe);
        foreach(var bad in new object[]{-1L,"SECRET"})Assert.DoesNotContain("nativeQpcUs",SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="state",state="Backoff",nativeQpcUs=bad}))!);
        Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="unknown",nativeQpcUs=123L})));
    }
    [Fact] public void LeaseDiagnosticsKeepOnlyBoundedPublicStatus(){
        var line=SessionDiagnostics.Filter(Event(new{type="lease-progress",stage="granted",renewable=true,generation=12,nonce="SECRET",sessionId="SECRET"}))!;
        Assert.Contains("\"generation\":12",line);Assert.DoesNotContain("SECRET",line);
        Assert.Null(SessionDiagnostics.Filter(Event(new{type="lease-progress",stage="SECRET"})));
    }
    [Fact] public void ConsentProgressRetainsOnlyKnownStagesAndBooleans(){
        var line=SessionDiagnostics.Filter(Event(new{type="consent-progress",stage="native-accepted",approved=true,control=false,renewable=true,sessionId="SECRET",token="SECRET"}))!;
        Assert.Contains("\"renewable\":true",line);
        Assert.Contains("native-accepted",line);Assert.Contains("\"control\":false",line);Assert.DoesNotContain("SECRET",line);
        Assert.Null(SessionDiagnostics.Filter(Event(new{type="consent-progress",stage="SECRET"})));
    }
    [Fact] public void ConsentDiagnosticsKeepOnlyPendingFlag(){
        var identity=new string('A',32);
        var line=SessionDiagnostics.Filter(Event(new{type="consent-status",pending=true,sessionId=identity,viewerId="SECRET",password="SECRET"}))!;
        Assert.Contains("\"pending\":true",line);Assert.DoesNotContain(identity,line);Assert.DoesNotContain("SECRET",line);Assert.DoesNotContain("sessionId",line);
        Assert.Contains("\"pending\":false",SessionDiagnostics.Filter(Event(new{type="consent-status",pending=false}))!);
        Assert.Null(SessionDiagnostics.Filter(Event(new{type="consent-status",pending="SECRET"})));
        Assert.Null(SessionDiagnostics.Filter(Event(new{type="approval-request",sessionId="SECRET"})));
    }
    [Fact] public void CodecDiagnosticsKeepSelectionWithoutClaimingGpuExecution(){
        var line=SessionDiagnostics.Filter(Event(new{type="codec",width=1920,height=1080,hardwareMft=false,token="SECRET",device="SECRET"}))!;
        Assert.Contains("\"hardwareMft\":false",line);Assert.Contains("1920",line);Assert.DoesNotContain("SECRET",line);
        var malformed=SessionDiagnostics.Filter(Event(new{type="codec",width=-1,height="SECRET",hardwareMft="SECRET"}))!;
        Assert.DoesNotContain("width",malformed);Assert.DoesNotContain("hardwareMft",malformed);Assert.DoesNotContain("SECRET",malformed);
    }
    [Fact] public void FailureKeepsAllowlistedStageAndUnsignedHresultWithoutExceptionText(){
        var safe=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="failure",code="session-failed",stage="host-initialize",role="host",hresult=2147500037U,message="SECRET",token="SECRET"}))!;
        Assert.Contains("host-initialize",safe);Assert.Contains("2147500037",safe);Assert.DoesNotContain("SECRET",safe);
        var unsafeValue=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="failure",code="SECRET",stage="SECRET",role="SECRET",hresult=-1,message="SECRET"}))!;
        Assert.DoesNotContain("SECRET",unsafeValue);Assert.DoesNotContain("stage",unsafeValue);Assert.DoesNotContain("hresult",unsafeValue);Assert.DoesNotContain("role",unsafeValue);
    }
    [Fact] public void VideoProgressPreservesPacketCountersButRejectsNegativeOrStringValues(){
        var line=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="video-progress",received=0,rtpReceived=120,rtpLost=2,missingParameterDrops=3,nackPackets=8,repairedPackets=1,packet="SECRET",sdp="SECRET"}))!;
        Assert.Contains("\"rtpReceived\":120",line);Assert.Contains("\"missingParameterDrops\":3",line);Assert.DoesNotContain("SECRET",line);
        var bad=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="video-progress",rtpReceived=-1,rtpLost="SECRET"}))!;
        Assert.DoesNotContain("rtpReceived",bad);Assert.DoesNotContain("rtpLost",bad);Assert.DoesNotContain("SECRET",bad);
    }
    [Fact] public void SuspensionCauseIsOptionalAllowlistedAndBoundToServerEvent(){
        foreach(var cause in new[]{"host-request","viewer-request","host-signal-lost","viewer-signal-lost","renewal-reconnect","renewal-proof-timeout","relay-rotation","relay-cancelled"}){
            var line=SessionDiagnostics.Filter(Event(new{type="interruption",source="server-suspended",suspendCause=cause}))!;
            Assert.Contains(cause,line);
        }
        var legacy=SessionDiagnostics.Filter(Event(new{type="interruption",source="server-suspended"}))!;
        Assert.Contains("unknown",legacy);
        var malformed=SessionDiagnostics.Filter(Event(new{type="interruption",source="server-suspended",suspendCause="SECRET"}))!;
        Assert.DoesNotContain("SECRET",malformed);
        var wrong=SessionDiagnostics.Filter(Event(new{type="interruption",source="peer-failed",suspendCause="viewer-request"}))!;
        Assert.DoesNotContain("suspendCause",wrong);
    }
    [Theory][InlineData("first-presentation")][InlineData("local-suspend")][InlineData("input-ready")][InlineData("stall-limit")]
    public void TransportGapOnlyRecordsNonnegativeCounters(string stage){
        var line=SessionDiagnostics.Filter(Event(new{type="transport-timing",stage,role="viewer",rtpGapMs=22,presentationGapMs=5400,nonce="SECRET"}))!;
        Assert.Contains("rtpGapMs",line);Assert.Contains("presentationGapMs",line);Assert.DoesNotContain("SECRET",line);
        var bad=SessionDiagnostics.Filter(Event(new{type="transport-timing",stage,role="viewer",rtpGapMs=-1,presentationGapMs="SECRET"}))!;
        Assert.DoesNotContain("rtpGapMs",bad);Assert.DoesNotContain("presentationGapMs",bad);
    }
    [Fact] public void InterruptionKeepsOnlySafeSourceAndNumericTransportStatus(){
        foreach(var source in new[]{"resume-ice-empty","resume-ice-timeout","relay-peer-silent"}){
            var safe=SessionDiagnostics.Filter(Event(new{type="interruption",source,candidate="SECRET"}))!;
            Assert.Contains(source,safe);
            Assert.DoesNotContain("SECRET",safe);
        }
        var line=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="interruption",source="signaling-closed",winHttpError=12030,closeStatus=1008,reason="SECRET",sdp="SECRET"}))!;
        Assert.Contains("12030",line);Assert.Contains("1008",line);Assert.DoesNotContain("SECRET",line);
        var malformed=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="interruption",source="SECRET",winHttpError=-1,closeStatus=999999}))!;
        Assert.Contains("unknown",malformed);Assert.DoesNotContain("SECRET",malformed);Assert.DoesNotContain("winHttpError",malformed);Assert.DoesNotContain("closeStatus",malformed);
    }
    private static JsonElement Event(object value)=>JsonSerializer.SerializeToElement(value);
    [Fact] public async Task JournalKeepsConnectionEvidenceButRedactsUnapprovedFieldsAndValues() {
        var directory=Path.Combine(Path.GetTempPath(),"ThreeTViewDiagnostics-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try {
            var journal=new SessionDiagnostics(directory);
            await journal.RecordAsync(Event(new{type="connection-progress",peerState="connecting",iceState="checking",gatheringState="complete",localCandidateTypes=3,password="SECRET",sdp="SECRET",candidate="SECRET"}));
            await journal.RecordAsync(Event(new{type="failure",code="ice-timeout",token="SECRET"}));
            await journal.RecordAsync(Event(new{type="failure",code="SECRET"}));
            await journal.RecordAsync(Event(new{type="state",state="SECRET"}));
            await journal.RecordAsync(Event(new{type="approval-request",sessionId="SECRET",viewerId="SECRET"}));
            var text=await File.ReadAllTextAsync(Path.Combine(directory,"session-events.jsonl"));
            Assert.DoesNotContain("SECRET",text);Assert.DoesNotContain("password",text);Assert.DoesNotContain("sdp",text);Assert.DoesNotContain("viewerId",text);
            Assert.Contains("checking",text);Assert.Contains("ice-timeout",text);Assert.Contains("session-failed",text);Assert.Contains("\"localCandidateTypes\":3",text);
            Assert.Equal(4,File.ReadAllLines(Path.Combine(directory,"session-events.jsonl")).Length);
        }finally{Directory.Delete(directory,true);}
    }
    [Fact] public async Task JournalBoundsRepeatedEventsAndIgnoresMalformedCandidateCounters() {
        var directory=Path.Combine(Path.GetTempPath(),"ThreeTViewDiagnostics-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try {
            var journal=new SessionDiagnostics(directory);
            var value=Event(new{type="connection-progress",localCandidateTypes="SECRET"});
            for(int i=0;i<SessionDiagnostics.MaximumRecords+10;i++)await journal.RecordAsync(value);
            var path=Path.Combine(directory,"session-events.jsonl");
            Assert.Equal(SessionDiagnostics.MaximumRecords,File.ReadAllLines(path).Length);Assert.True(new FileInfo(path).Length<131072);
            Assert.DoesNotContain("SECRET",await File.ReadAllTextAsync(path));
        }finally{Directory.Delete(directory,true);}
    }
    [Fact] public void TrimSessionsKeepsTheNewestJournalsAndBoundTheProfile(){
        var root=Path.Combine(Path.GetTempPath(),"ThreeTViewTrim-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try {
            var start=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
            for(int i=0;i<SessionDiagnostics.MaximumSessions+6;i++){var directory=Directory.CreateDirectory(Path.Combine(root,i.ToString("D2")));Directory.SetLastWriteTimeUtc(directory.FullName,start.AddMinutes(i));}
            Assert.Equal(6,SessionDiagnostics.TrimSessions(root));
            var left=Directory.GetDirectories(root).Select(Path.GetFileName).OrderBy(name=>name).ToArray();
            Assert.Equal(SessionDiagnostics.MaximumSessions,left.Length);
            Assert.DoesNotContain("00",left);Assert.DoesNotContain("05",left);Assert.Contains("06",left);Assert.Contains("17",left);
            Assert.Equal(0,SessionDiagnostics.TrimSessions(root));
            Assert.Equal(0,SessionDiagnostics.TrimSessions(Path.Combine(root,"missing")));
        }finally{Directory.Delete(root,true);}
    }
    [Fact] public void TrimmingOtherSessionsPreservesActiveMediaAndJournalDirectories(){
        var root=Path.Combine(Path.GetTempPath(),"ThreeTViewActiveTrim-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var start=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
            for(int i=0;i<SessionDiagnostics.MaximumSessions+4;i++){var directory=Directory.CreateDirectory(Path.Combine(root,i.ToString("D2")));Directory.SetLastWriteTimeUtc(directory.FullName,start.AddMinutes(i));}
            var active=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Path.Combine(root,"00"),Path.Combine(root,"01")};
            Assert.Equal(2,SessionDiagnostics.TrimSessions(root,active));
            Assert.All(active,path=>Assert.True(Directory.Exists(path)));
            Assert.Equal(SessionDiagnostics.MaximumSessions+2,Directory.GetDirectories(root).Length);
            active.Clear();Assert.Equal(2,SessionDiagnostics.TrimSessions(root,active));
            Assert.Equal(SessionDiagnostics.MaximumSessions,Directory.GetDirectories(root).Length);
        }finally{Directory.Delete(root,true);}
    }
    [Fact] public void IceTimeoutMessageDoesNotAskForCertificateBypassOrPasswordReset() {
        var message=SessionDiagnostics.FailureMessage("ice-timeout");Assert.Contains("P2P",message);Assert.Contains("TURN",message);
        Assert.Equal(SessionDiagnostics.FailureMessage("session-failed"),SessionDiagnostics.FailureMessage("SECRET"));
    }
    [Fact] public void ApprovalFailureMessageExplainsStalePinWithoutLeakingSecrets() {
        // The signaling server aborts rejected requests without a reason; the
        // pre-negotiation message must point at the host PIN, not the journal.
        var message=SessionDiagnostics.ApprovalFailureMessage;
        Assert.Contains("PIN",message);Assert.Contains("5 lần nhập sai",message);
        Assert.DoesNotContain("nhật ký",message);Assert.DoesNotContain("mật khẩu",message);
    }
    [Fact] public async Task EndReasonAndAuthorizationWindowAreRecordedWithoutRemoteSecrets() {
        var directory=Path.Combine(Path.GetTempPath(),"ThreeTViewEndReason-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try {
            var journal=new SessionDiagnostics(directory);
            await journal.RecordAsync(Event(new{type="session-ended",reason="reconnect-timeout",nonce="SECRET"}));
            await journal.RecordAsync(Event(new{type="session-ended",reason="local-disconnect"}));
            await journal.RecordAsync(Event(new{type="session-ended",reason="SECRET"}));
            await journal.RecordAsync(Event(new{type="authorization-window",remainingMs=599000,token="SECRET"}));
            await journal.RecordAsync(Event(new{type="authorization-window",remainingMs=18000001}));
            await journal.RecordAsync(Event(new{type="ended",failed=true}));
            var path=Path.Combine(directory,"session-events.jsonl");var text=await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("SECRET",text);Assert.Contains("reconnect-timeout",text);Assert.Contains("local-disconnect",text);
            Assert.Contains("\"reason\":\"unknown\"",text);Assert.Contains("599000",text);Assert.Contains("\"failed\":true",text);
            Assert.Equal(5,File.ReadAllLines(path).Length);
        }finally{Directory.Delete(directory,true);}
    }
}
