using System.IO;
using System.Text.Json;
namespace ThreeTView.Desktop.Services;
// Strict scalar allowlist. Never persist entire pipe messages, stdout, SDP,
// device/session IDs, candidate addresses, passwords, tokens or exception text.
public sealed class SessionDiagnostics(string directory) {
    public const int MaximumRecords=256,MaximumSessions=12;
    private readonly SemaphoreSlim recordGate=new(1,1);
    private int records;
    private bool disabled;
    // An always-online host opens one journal per session. The support report
    // exports this same bounded window; keep enough for concurrent listeners
    // and earlier failures without growing the profile indefinitely.
    public static int TrimSessions(string root,IReadOnlyCollection<string>? activeDirectories=null) {
        int removed=0;
        try {
            var directories=new List<DirectoryInfo>();
            foreach(var directory in new DirectoryInfo(root).EnumerateDirectories())
                if((directory.Attributes&FileAttributes.ReparsePoint)==0)directories.Add(directory);
            directories.Sort((left,right)=>right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc));
            for(int index=MaximumSessions;index<directories.Count;index++){
                if(activeDirectories?.Contains(directories[index].FullName)==true)continue;
                try { directories[index].Delete(true);removed++; }
                catch(Exception error) when(error is IOException or UnauthorizedAccessException){}
            }
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException){}
        return removed;
    }
    private static string SafeState(string? text)=>text is "New" or "Connecting" or "Authenticating" or "AwaitingApproval" or "Negotiating" or "Streaming" or "Suspended" or "Backoff" or "Terminated" or "new" or "connecting" or "connected" or "completed" or "disconnected" or "failed" or "closed" or "checking" or "in-progress" or "inprogress" or "complete" ? text:"unknown";
    private static string Text(JsonElement value,string key)=>value.TryGetProperty(key,out var item)&&item.ValueKind==JsonValueKind.String?item.GetString()??"":"";
    public static string SafeFailure(string? code)=>ConnectionFailure.IsCode(code)?code!:code is "pin-incorrect" or "pin-expired" or "pin-cooldown" or "pair-rejected" or "ice-timeout" or "video-recovery-timeout" or "video-startup-timeout" or "engine-unexpected-exit" or "encoder-startup-timeout" or "encoder-unavailable" or "authentication-timeout" or "registration-retries-exhausted" or "peer-identity-rejected" or "input-delivery-failed" or "input-cleanup-unverified" ? code:"session-failed";
    public static string SafeEndReason(string? reason)=>reason is "denied" or "expired" or "credentials-rotated" or "peer-disconnected" or "signaling-disconnected" or "reconnect-timeout" or "relay-unavailable" or "local-disconnect" or "run-duration-reached" or "role-change-released" or "role-cleanup-failed" ? reason:"unknown";
    public const string ApprovalFailureMessage="Kết nối dừng trong lúc chờ máy đích xác nhận. Kiểm tra kết nối và mã PIN hiện trên máy đích trước khi thử lại. Máy đích tạm khóa sau 5 lần nhập sai.";
    public static string FailureMessage(string? code)=>SafeFailure(code) switch {
        var known when ConnectionFailure.IsCode(known)=>ConnectionFailure.Message(known),
        "pin-incorrect"=>"Sai mật khẩu. Vui lòng nhập lại.",
        "pin-expired"=>"Mật khẩu đã hết hạn. Hãy xin mật khẩu mới.",
        "pin-cooldown"=>"Tạm khóa do nhập sai mật khẩu 5 lần.",
        "pair-rejected"=>"Mật khẩu bị từ chối. Hãy kiểm tra lại hoặc thử sau.",
        "ice-timeout"=>"Phiên đã được duyệt nhưng không thiết lập được đường truyền P2P/TURN trong 30 giây. Mạng hoặc dịch vụ chuyển tiếp chưa đáp ứng.",
        "video-recovery-timeout"=>"Đã kết nối nhưng video không giải mã/hiển thị được trong thời hạn phục hồi. Phiên đã dừng.",
        "video-startup-timeout"=>"Đã xác thực kết nối nhưng chưa giải mã được khung hình đầu tiên sau 15 giây. Phiên đã dừng.",
        "engine-unexpected-exit"=>"Video Engine đã dừng hoặc mất liên lạc trước khi hoàn tất phiên.",
        "encoder-startup-timeout"=>"Bộ mã hóa chưa tạo được khung H.264 khởi đầu. Phiên đã dừng.",
        "encoder-unavailable"=>"Máy chia sẻ chưa có bộ mã hóa H.264 tương thích. Hãy lưu báo cáo lỗi để kiểm tra khả năng media trên máy này.",
        "registration-retries-exhausted"=>"Máy chủ chưa phản hồi sau nhiều lần đăng ký lại.",
        "authentication-timeout"=>"Xác thực máy chủ quá thời hạn. Kiểm tra kết nối và thử lại.",
        "peer-identity-rejected"=>"Danh tính mã hóa của máy bên kia không khớp phiên được duyệt. Kết nối đã bị chặn.",
        "input-delivery-failed"=>"Kênh điều khiển lỗi; phiên đã dừng để giải phóng phím. Hãy kết nối lại.",
        "input-cleanup-unverified"=>"Chưa xác nhận giải phóng chuột/phím của mọi người điều khiển. Đã chặn input. Host cần dừng chia sẻ, kiểm tra trạng thái phím và đóng ứng dụng trước khi mở lại; không tự khôi phục quyền.",
        _=>"Phiên không thể tiếp tục. Kiểm tra nhật ký chẩn đoán để phân biệt lỗi kết nối và lỗi video."
    };
    public static string? Filter(JsonElement value,DateTimeOffset? recordedAt=null) {
        if(value.ValueKind!=JsonValueKind.Object)return null;
        var row=new Dictionary<string,object?>{["utc"]=recordedAt??DateTimeOffset.UtcNow};
        // Same-process elapsed timing only; journal UTC can lag behind events
        // while the UI/observation queue is busy. Not a cross-machine clock.
        if(value.TryGetProperty("nativeQpcUs",out var qpc)&&qpc.ValueKind==JsonValueKind.Number&&qpc.TryGetInt64(out long sourceUs)&&sourceUs>=0)row["nativeQpcUs"]=sourceUs;
        var type=Text(value,"type");
        row["type"]=type;
        if(type is "failure" or "input-failure-detected" or "input-fenced"){
            var observerKind=Text(value,"observerKind");if(observerKind is "disposed" or "invalid-operation" or "argument" or "missing-key" or "null-reference" or "io" or "json" or "cancelled" or "other")row["observerKind"]=observerKind;
            var observerTarget=Text(value,"observerTarget");if(observerTarget is "MainWindow" or "RemoteSession" or "ViewerWindow" or "ChatWorkspaceViewModel" or "ChatViewModel" or "ChatPanel" or "ChatWorkspacePanel" or "NativeEngine" or "SessionDiagnostics" or "HostParticipant" or "MainViewModel" or "PartnerStore" or "RememberedCredentialStore" or "other")row["observerTarget"]=observerTarget;
            var observerEvent=Text(value,"observerEvent");if(observerEvent is "metrics" or "video-progress" or "peer-name" or "permission" or "codec" or "state" or "connection" or "connection-progress" or "chat-state" or "chat-message" or "chat-delivered" or "file-state" or "session-ended" or "failure" or "other")row["observerEvent"]=observerEvent;
            if(value.TryGetProperty("observerLine",out var line)&&line.ValueKind==JsonValueKind.Number&&line.TryGetInt32(out var lineNumber)&&lineNumber is >=0 and <=100000)row["observerLine"]=lineNumber;
        }
        switch(type) {
            case "host-capacity":
                if(!value.TryGetProperty("capacity",out var capacity)||capacity.ValueKind!=JsonValueKind.Number||!capacity.TryGetInt32(out var slots)||slots is <1 or >4)return null;
                row["capacity"]=slots;
                foreach(var key in new[]{"passwordAccessSupported","concurrentControl"})if(value.TryGetProperty(key,out var flag)&&flag.ValueKind is JsonValueKind.True or JsonValueKind.False)row[key]=flag.GetBoolean();
                break;
            case "input-failure-detected":
                var inputStage=Text(value,"stage");if(inputStage is not ("owner-focus" or "owner-input"))return null;
                var inputCause=Text(value,"cause");if(inputCause is not ("queue-timeout" or "write-timeout" or "ack-timeout" or "cancelled" or "disposed" or "invalid-data" or "pipe-io"))inputCause="unknown";
                row["stage"]=inputStage;row["cause"]=inputCause;
                var readCause=Text(value,"readerCause");row["readerCause"]=readCause is "none" or "ack-timeout" or "cancelled" or "disposed" or "invalid-data" or "pipe-io" or "observation-backlog"?readCause:"unknown";
                foreach(var key in new[]{"readStage","readLength","observationsPending"})if(value.TryGetProperty(key,out var snapshot)&&snapshot.ValueKind==JsonValueKind.Number&&snapshot.TryGetInt32(out var snapshotNumber)&&snapshotNumber is >=0 and <=16384)row[key]=snapshotNumber;
                break;
            case "input-fenced":
                var fenceStage=Text(value,"stage");if(fenceStage is not ("owner-focus" or "owner-input"))return null;
                var fenceCause=Text(value,"cause");if(fenceCause is not ("queue-timeout" or "write-timeout" or "ack-timeout" or "cancelled" or "disposed" or "invalid-data" or "pipe-io"))fenceCause="unknown";
                if(!value.TryGetProperty("released",out var releasedFlag)||releasedFlag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                row["stage"]=fenceStage;row["cause"]=fenceCause;row["released"]=releasedFlag.GetBoolean();
                break;
            case "local-stop":
                if(!value.TryGetProperty("disconnectSent",out var sent)||sent.ValueKind is not (JsonValueKind.True or JsonValueKind.False)||!value.TryGetProperty("serverConfirmed",out var confirmed)||confirmed.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                row["disconnectSent"]=sent.GetBoolean();row["serverConfirmed"]=confirmed.GetBoolean();break;
            case "concurrent-input":
                if(!value.TryGetProperty("negotiated",out var sharedInput)||sharedInput.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                var inputRole=Text(value,"role");if(inputRole is not ("host" or "viewer"))return null;
                row["negotiated"]=sharedInput.GetBoolean();row["role"]=inputRole;
                if(inputRole=="host"&&value.TryGetProperty("hostSlot",out var inputSlot)&&inputSlot.ValueKind==JsonValueKind.Number&&inputSlot.TryGetInt32(out var sharedSlot)&&sharedSlot is >=0 and <=3)row["hostSlot"]=sharedSlot;
                break;
            case "transport-timing":
                var clockStage=Text(value,"stage");
                var clockRole=Text(value,"role");
                if(clockStage is not ("initial" or "resume" or "connected" or "renewed" or "suspended" or "peer-lost" or "signal-lost" or "local-suspend" or "first-presentation" or "input-ready" or "stall-limit") ||
                   clockRole is not ("host" or "viewer"))return null;
                row["stage"]=clockStage;row["role"]=clockRole;
                if(clockRole=="host")
                    foreach(var field in new[]{"mouseApplied","keyApplied","inputDropped","releaseFailures"})
                        if(value.TryGetProperty(field,out var count) && count.ValueKind==JsonValueKind.Number &&
                           count.TryGetUInt64(out var total))row[field]=total;
                foreach(var field in new[]{"generation","transportAgeMs","leaseRemainingMs","turnEstimateMs","rtpGapMs","presentationGapMs"}){
                    if(value.TryGetProperty(field,out var scalar) && scalar.ValueKind==JsonValueKind.Number &&
                       scalar.TryGetInt64(out var clockValue) && (clockValue>=0 || field=="turnEstimateMs") &&
                       (field!="turnEstimateMs" || clockValue<=172800000))row[field]=clockValue;
                }
                break;
            case "lease-progress":
                var leaseStage=Text(value,"stage");if(leaseStage is not ("granted" or "renewal-requested"))return null;
                row["stage"]=leaseStage;
                if(value.TryGetProperty("renewable",out var mode)&&mode.ValueKind is JsonValueKind.True or JsonValueKind.False)row["renewable"]=mode.GetBoolean();
                if(value.TryGetProperty("generation",out var gen)&&gen.ValueKind==JsonValueKind.Number&&gen.TryGetInt64(out long generation)&&generation>=0)row["generation"]=generation;
                break;
            case "consent-progress":
                var consentStage=Text(value,"stage");if(consentStage is not ("native-accepted" or "signaling-sent"))return null;
                row["stage"]=consentStage;
                foreach(var key in new[]{"approved","control","renewable"})if(value.TryGetProperty(key,out var consentFlag)&&consentFlag.ValueKind is JsonValueKind.True or JsonValueKind.False)row[key]=consentFlag.GetBoolean();
                break;
            case "consent-status":
                if(!value.TryGetProperty("pending",out var pending)||pending.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                row["pending"]=pending.GetBoolean();break;
            case "signaling-cleanup":
                foreach(var key in new[]{"interruptMs","shutdownMs","readerJoinMs","websocketCloseMs","handlesCloseMs","totalMs"})
                    if(value.TryGetProperty(key,out var timing)&&timing.ValueKind==JsonValueKind.Number&&timing.TryGetDouble(out double elapsed)&&double.IsFinite(elapsed)&&elapsed is >=0 and <=600000)row[key]=elapsed;
                var cleanupRole=Text(value,"role");if(cleanupRole is "host" or "viewer")row["role"]=cleanupRole;
                if(cleanupRole=="host"&&value.TryGetProperty("hostSlot",out var slot)&&slot.ValueKind==JsonValueKind.Number&&slot.TryGetInt32(out int slotNumber)&&slotNumber is >=0 and <=3)row["hostSlot"]=slotNumber;
                break;
            case "control-state":
                var controlStage=Text(value,"stage");
                if(controlStage is not ("releasing" or "requested" or "blocked" or "busy" or "stale" or "unchanged" or "unsupported-controller" or "view-only" or "controlling" or "waiting" or "not-accepted"))return null;
                row["stage"]=controlStage;
                foreach(var key in new[]{"available","ready","requested"})if(value.TryGetProperty(key,out var controlFlag)&&controlFlag.ValueKind is JsonValueKind.True or JsonValueKind.False)row[key]=controlFlag.GetBoolean();
                break;
            case "control-cleanup":
                if(!value.TryGetProperty("complete",out var cleanup)||cleanup.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                row["complete"]=cleanup.GetBoolean();break;
            case "codec":
                foreach(var field in new[]{"desktopWidth","desktopHeight","systemDpi"})
                    if(value.TryGetProperty(field,out var measure) && measure.ValueKind==JsonValueKind.Number &&
                       measure.TryGetUInt32(out var amount) && (field=="systemDpi"?amount is >=48 and <=960:amount is >0 and <=65536))
                        row[field]=amount;
                foreach(var field in new[]{"physicalMatch","perMonitor"})
                    if(value.TryGetProperty(field,out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        row[field]=enabled.GetBoolean();
                foreach(var key in new[]{"width","height"})if(value.TryGetProperty(key,out var size)&&size.ValueKind==JsonValueKind.Number&&size.TryGetUInt32(out var dimension)&&dimension is >0 and <=16384)row[key]=dimension;
                foreach(var key in new[]{"decode","hardwareMft"})if(value.TryGetProperty(key,out var flag)&&flag.ValueKind is JsonValueKind.True or JsonValueKind.False)row[key]=flag.GetBoolean();
                break;
            case "state":row["state"]=SafeState(Text(value,"state"));break;
            case "failure":
                row["code"]=SafeFailure(Text(value,"code"));
                var ownerKind=Text(value,"ownerFailureKind");
                if(ownerKind is "IOException" or "EndOfStreamException" or "InvalidDataException" or "InvalidOperationException" or "KeyNotFoundException" or "ArgumentException" or "ObjectDisposedException" or "OperationCanceledException")row["ownerFailureKind"]=ownerKind;
                if(value.TryGetProperty("ownerFailureLine",out var line)&&line.ValueKind==JsonValueKind.Number&&line.TryGetInt32(out int ownerLineNumber)&&ownerLineNumber is >0 and <10000)row["ownerFailureLine"]=ownerLineNumber;
                if(value.TryGetProperty("nativeExitCode",out var exit)&&exit.ValueKind==JsonValueKind.Number&&exit.TryGetInt32(out int ownerExitNumber))row["nativeExitCode"]=ownerExitNumber;
                foreach(var key in new[]{"ownerReadStage","ownerReadLength"})if(value.TryGetProperty(key,out var progress)&&progress.ValueKind==JsonValueKind.Number&&progress.TryGetInt32(out int progressNumber)&&progressNumber is >=0 and <=16384)row[key]=progressNumber;
                if(value.TryGetProperty("ownerStartFailure",out var bootstrap)&&bootstrap.ValueKind==JsonValueKind.Number&&bootstrap.TryGetInt32(out int bootstrapNumber)&&bootstrapNumber is >=1 and <=5)row["ownerStartFailure"]=bootstrapNumber;
                var stage=Text(value,"stage");
                if(stage is "owner-focus" or "owner-input" or "owner-initialize" or "session" or "host-initialize" or "host-first-frame" or "host-encode" or "viewer-initialize" or "peer-create")row["stage"]=stage;
                var role=Text(value,"role");if(role is "host" or "viewer")row["role"]=role;
                if(value.TryGetProperty("hresult",out var hr)&&hr.ValueKind==JsonValueKind.Number&&hr.TryGetUInt32(out uint result))row["hresult"]=result;
                break;
            case "interruption":
                if(value.TryGetProperty("hresult",out var desktopHr)&&desktopHr.ValueKind==JsonValueKind.Number&&desktopHr.TryGetUInt32(out uint desktopCode))row["hresult"]=desktopCode;
                var source=Text(value,"source");row["source"]=source is "server-suspended" or "signaling-lease" or "peer-failed" or "peer-closed" or "signaling-closed" or "registration-timeout" or "registration-closed" or "desktop-unavailable" or "resume-ice-empty" or "resume-ice-timeout" or "relay-peer-silent" or "resumed-video-no-rtp" or "renewed-video-no-rtp" or "video-presentation-stalled"?source:"unknown";
                if(source=="server-suspended"){
                    var cause=Text(value,"suspendCause");
                    row["suspendCause"]=cause is "host-request" or "viewer-request" or "host-signal-lost" or "viewer-signal-lost"
                        or "renewal-reconnect" or "renewal-proof-timeout" or "relay-rotation" or "relay-cancelled"?cause:"unknown";
                }
                if(source=="signaling-lease"){
                    if(value.TryGetProperty("heartbeatGapMs",out var gap)&&gap.ValueKind==JsonValueKind.Number&&gap.TryGetInt64(out var gapMs)&&gapMs>=0)row["heartbeatGapMs"]=gapMs;
                    if(value.TryGetProperty("idleListener",out var idle)&&idle.ValueKind is JsonValueKind.True or JsonValueKind.False)row["idleListener"]=idle.GetBoolean();
                }
                if(value.TryGetProperty("winHttpError",out var error)&&error.ValueKind==JsonValueKind.Number&&error.TryGetUInt32(out uint number))row["winHttpError"]=number;
                if(value.TryGetProperty("closeStatus",out var close)&&close.ValueKind==JsonValueKind.Number&&close.TryGetUInt16(out ushort status))row["closeStatus"]=status;
                break;
            case "connection-progress":
                foreach(var key in new[]{"peerState","iceState","gatheringState"})row[key]=SafeState(Text(value,key));
                if(value.TryGetProperty("localCandidateTypes",out var mask)&&mask.ValueKind==JsonValueKind.Number&&mask.TryGetInt32(out int bits)&&bits is >=0 and <=7)row["localCandidateTypes"]=bits;
                break;
            case "connection":
                row["path"]=Text(value,"path") is "direct" or "relay"?Text(value,"path"):"unknown";break;
            case "session-ended":row["reason"]=SafeEndReason(Text(value,"reason"));break;
            case "authorization-window":
                if(!value.TryGetProperty("remainingMs",out var remaining)||remaining.ValueKind!=JsonValueKind.Number||!remaining.TryGetInt64(out long ms)||ms is <0 or >18000000)return null;
                row["remainingMs"]=ms;break;
            case "video-progress":
                foreach(var key in new[]{"leaseGeneration","received","decoded","presented","decodeErrors","rtpReceived","rtpLost","missingParameterDrops","dependencyDrops","frameAgeDrops","nackPackets","repairedPackets"})
                    if(value.TryGetProperty(key,out var counter)&&counter.ValueKind==JsonValueKind.Number&&counter.TryGetUInt64(out ulong n))row[key]=n;
                break;
            case "ended":if(value.TryGetProperty("failed",out var failed)&&failed.ValueKind is JsonValueKind.True or JsonValueKind.False)row["failed"]=failed.GetBoolean();break;
            case "exited":break;
            default:return null;
        }
        return JsonSerializer.Serialize(row);
    }
    public async Task RecordAsync(JsonElement value,DateTimeOffset? recordedAt=null) {
        var line=Filter(value,recordedAt);if(line is null)return;
        await recordGate.WaitAsync().ConfigureAwait(false);
        try {
            if(disabled || records>=MaximumRecords)return;
            var path=Path.Combine(directory,"session-events.jsonl");
            if(File.Exists(path)&&new FileInfo(path).Length>=131072){disabled=true;return;}
            ++records;
            await File.AppendAllTextAsync(path,line+Environment.NewLine);
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException){disabled=true;}
        finally{recordGate.Release();}
    }
}
