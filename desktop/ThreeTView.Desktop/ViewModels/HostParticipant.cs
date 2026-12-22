using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
namespace ThreeTView.Desktop.ViewModels;
// One native process/pipe/peer/codec/chat per incoming participant. The primary
// listener remains owned by MainViewModel; no raw frames enter WPF.
public sealed class HostParticipant:Observable,IAsyncDisposable {
    private readonly Views.RoleInvitePrompt roleInvitePrompt=new();
    public AsyncCommand RequestRoleSwap=>roleInvitePrompt.Request;
    private readonly Dispatcher dispatcher;private readonly HostControlReservation control;
    private readonly Func<JsonObject> configuration;private readonly nint parent;private readonly string diagnostics;
    private NativeEngine? engine;private bool pending,active,canControl,closed,stopping;private string session="";
    private Task? stopTask;private Task starting=Task.CompletedTask;
    private bool passwordDecisionPending,passwordSupported;
    private readonly Func<bool> passwordEnabled;
    private Task passwordDecision=Task.CompletedTask;
    internal NativeEngine? IdleListener=>!closed && !stopping && !IsActive && !IsPending?engine:null;
    internal event Action<JsonElement>? ReverseViewerRequested;
    public bool PasswordDecisionPending {get=>passwordDecisionPending;private set{Set(ref passwordDecisionPending,value);Refresh();}}
    private string status="Đang mở vị trí nhận kết nối…",identity="Chưa có người xem",permission="CHỈ XEM",metrics="",codec="",path="";
    public int Slot {get;}
    public string Title=>$"Người xem {Slot+1}";
    public string Status {get=>status;private set=>Set(ref status,value);}
    private bool incomingRenewableAvailable;
    public bool IncomingRenewableAvailable {get=>incomingRenewableAvailable;private set{Set(ref incomingRenewableAvailable,value);Changed(nameof(SessionDurationNotice));}}
    public string SessionDurationNotice=>SessionConsent.DurationNotice(IncomingRenewableAvailable);
    public string IncomingIdentity {get=>identity;private set=>Set(ref identity,value);}
    public string PermissionText {get=>permission;private set=>Set(ref permission,value);}
    public string Metrics {get=>metrics;private set=>Set(ref metrics,value);}
    public string Codec {get=>codec;private set=>Set(ref codec,value);}
    public string ConnectionPath {get=>path;private set=>Set(ref path,value);}
    public bool IsPending {get=>pending;private set{Set(ref pending,value);Refresh();}}
    public bool IsActive {get=>active;private set{Set(ref active,value);Refresh();}}
    public bool CanControl {get=>canControl;private set=>Set(ref canControl,value);}
    public ChatViewModel Chat {get;}
    public AsyncCommand Approve {get;}
    public AsyncCommand ApproveControl {get;}
    public AsyncCommand Reject {get;}
    public AsyncCommand Disconnect {get;}
    public ActionCommand ShowChat {get;}
    public Action? OpenChat {get;set;}
    public HostParticipant(int slot,Dispatcher dispatcher,HostControlReservation control,Func<JsonObject> configuration,nint parent,string diagnostics,Func<bool>? passwordAccess=null){
        if(slot is <1 or >3)throw new ArgumentOutOfRangeException(nameof(slot));
        Slot=slot;this.dispatcher=dispatcher;this.control=control;this.configuration=configuration;this.parent=parent;this.diagnostics=diagnostics;
        passwordEnabled=passwordAccess??(()=>false);
        Chat=new(text=>Current().SendChatAsync(text));
        Chat.SendRoomCopy=(text,sender,epoch)=>Current().SendRoomCopyAsync(text,sender,epoch);
        Chat.Files=new(path=>Current().SendFileOfferAsync(path),(id,directory,overwrite)=>Current().AcceptFileAsync(id,directory,overwrite),id=>Current().RejectFileAsync(id),id=>Current().CancelFileAsync(id));
        Chat.Files.OfferInGroup=path=>Current().SendFileOfferAsync(path,true);
        Approve=new(()=>DecisionAsync(true,false),Failed,()=>IsPending&&!stopping&&!closed&&!PasswordDecisionPending);
        ApproveControl=new(()=>DecisionAsync(true,true),Failed,()=>IsPending&&!stopping&&!closed&&!PasswordDecisionPending&&control.Available(Slot));
        Reject=new(()=>DecisionAsync(false,false),Failed,()=>IsPending&&!stopping&&!closed&&!PasswordDecisionPending);
        Disconnect=new(()=>StopAsync(true),Failed,()=>!closed&&!stopping&&(IsPending||IsActive));
        ShowChat=new(()=>OpenChat?.Invoke());control.Changed+=Refresh;
    }
    private NativeEngine Current()=>engine??throw new IOException("Host participant is offline");
    private void Refresh(){Approve?.Refresh();ApproveControl?.Refresh();Reject?.Refresh();Disconnect?.Refresh();}
    private void Failed(Exception error){Status="Không hoàn tất thao tác với người xem này. Hãy ngắt riêng phiên và thử lại.";}
    public Task StartAsync(){if(closed||stopping||engine is not null)return starting;starting=StartCoreAsync();return starting;}
    private async Task StartCoreAsync(){
        var current=new NativeEngine();engine=current;
        current.Observe=value=>dispatcher.InvokeAsync(()=>Observe(current,value)).Task;
        try{await current.StartAsync(configuration(),parent,diagnostics,CancellationToken.None);}
        catch{if(ReferenceEquals(engine,current)){engine=null;await current.DisposeAsync();}throw;}
    }
    private void Observe(NativeEngine current,JsonElement value){
        if(closed||stopping||!ReferenceEquals(current,engine))return;
        Chat.Tools.Observe(current,value,Chat);
        roleInvitePrompt.Observe(current,value,Chat.PeerComputerName.Length>0?Chat.PeerComputerName:Title,Chat);
        if(value.GetProperty("type").GetString()=="role-invited")Chat.RememberSwap(value);
        switch(value.GetProperty("type").GetString()){
            case "role-join-ready":ReverseViewerRequested?.Invoke(value.Clone());break;
            case "host-capacity":passwordSupported=value.TryGetProperty("passwordAccessSupported",out var proof) && proof.ValueKind==JsonValueKind.True;break;
            case "state":
                var state=value.GetProperty("state").GetString();
                if(state=="AwaitingApproval")Status="Trực tuyến — chờ người xem";
                if(state=="Streaming"){IsActive=true;IsPending=false;Status="Đang chia sẻ màn hình";}
                if(state is "Suspended" or "Backoff"){Chat.PauseChannel();CanControl=false;Status="Đang phục hồi phiên đã được duyệt…";}
                break;
            case "approval-request":
                if(session!=value.GetProperty("sessionId").GetString())Chat.SetReady(false);
                // Password access is verified by the server; never wait for a click.
                PasswordDecisionPending=PasswordAccessPolicy.Authorized(passwordEnabled(),passwordSupported,value);
                IncomingRenewableAvailable=value.TryGetProperty("renewableAvailable",out var renewableMode)&&renewableMode.ValueKind==JsonValueKind.True;
                session=value.GetProperty("sessionId").GetString()??"";
                if(session.Length>0){IncomingIdentity=value.GetProperty("viewerId").GetString()??"";IsPending=true;Status="Đang cấp quyền điều khiển…";if(PasswordDecisionPending)passwordDecision=DecidePasswordAsync(current,session);}break;
            case "control-unavailable":control.Release(Slot);Status="Đã có người điều khiển. Bạn có thể chọn Cho xem + nhắn tin.";IsPending=true;break;
            case "permission":CanControl=value.GetProperty("permission").GetString()=="view-control";PermissionText=CanControl?"ĐIỀU KHIỂN · đã được Host cấp quyền":"CHỈ XEM";
                if(value.TryGetProperty("chatAllowed",out var chat)){Chat.SetPermission(chat.GetBoolean());Chat.Files?.SetPermission(chat.GetBoolean());}break;
            case "peer-name":Chat.SetPeerComputerName(value.GetProperty("name").GetString());break;
            case "chat-state":Chat.ObserveChannel(value);break;
            case "chat-message":Chat.ObserveMessage(value);break;
            case "chat-delivered":Chat.Delivered(value.GetProperty("sequence").GetInt64());break;
            case "chat-error":Chat.ObserveError(value);break;
            case "file-state":case "file-offer":case "file-status":case "file-progress":case "file-complete":case "file-error":case "file-cancelled":Chat.Files?.Apply(value);break;
            case "connection":ConnectionPath=value.GetProperty("relay").GetBoolean()?"TURN relay":"P2P trực tiếp";break;
            case "metrics":Metrics=$"{value.GetProperty("fps").GetDouble():F1} FPS · RAM {value.GetProperty("privateBytes").GetUInt64()/1048576} MiB";break;
            case "codec":Codec=$"H.264 {value.GetProperty("width").GetUInt32()}×{value.GetProperty("height").GetUInt32()} · "+(value.GetProperty("hardwareMft").GetBoolean()?"hardware MFT đang dùng; GPU engine chưa xác minh":"mã hóa phần mềm");break;
            case "session-ended":IsActive=false;IsPending=false;CanControl=false;Chat.SetReady(false);control.Release(Slot);session="";Status="Phiên đã kết thúc — đang trở lại chờ";break;
            case "failure":Chat.SetReady(false);Status=SessionDiagnostics.FailureMessage(value.TryGetProperty("code",out var failureCode)?failureCode.GetString():null);break;
            case "exited":dispatcher.BeginInvoke(new Action(async()=>{try{await StopAsync(false);}catch{Failed(new IOException());}}));break;
        }
    }
    private async Task DecidePasswordAsync(NativeEngine owner,string pendingSession){
        try{
            if(closed||stopping||!ReferenceEquals(engine,owner)||session!=pendingSession)return;
            await DecisionAsync(control.Available(Slot),true);
            if(ReferenceEquals(engine,owner)&&session==pendingSession&&IsPending)await DecisionAsync(false,false);
        }catch(Exception error){if(ReferenceEquals(engine,owner)&&session==pendingSession){Failed(error);await owner.StopAsync();}}
        finally{if(ReferenceEquals(engine,owner)&&session==pendingSession)PasswordDecisionPending=false;}
    }
    private async Task DecisionAsync(bool approve,bool wantsControl){
        if(!IsPending||closed||stopping)return;
        var owner=Current();var pendingSession=session;
        if(approve&&wantsControl&&!control.Acquire(Slot)){Status="Một người khác đang điều khiển.";return;}
        try{await owner.DecideAsync(pendingSession,approve,wantsControl?"view-control":"view-only",IncomingRenewableAvailable);if(!ReferenceEquals(engine,owner)||session!=pendingSession||closed||stopping)return;IsPending=false;if(approve){IsActive=true;Status="Đã chấp thuận — đang thiết lập phiên…";}}
        catch{if(wantsControl&&ReferenceEquals(engine,owner)&&session==pendingSession)control.Release(Slot);throw;}
    }
    public Task StopAsync(bool restart){
        if(stopTask is not null)return stopTask;
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stopTask=completion.Task;_=CompleteStopAsync(restart,completion);return completion.Task;
    }
    private async Task CompleteStopAsync(bool restart,TaskCompletionSource completion){
        Exception? failure=null;try{await StopCoreAsync(restart);}catch(Exception error){failure=error;}
        stopTask=null;if(failure is null)completion.TrySetResult();else completion.TrySetException(failure);
    }
    private async Task StopCoreAsync(bool restart){
        roleInvitePrompt.Close();
        stopping=true;IsPending=false;IsActive=false;CanControl=false;Chat.SetReady(false);
        var old=engine;engine=null;
        try{if(old is not null){var stop=old.StopAsync();try{try{await starting;}catch{}await Task.WhenAll(stop,passwordDecision);}finally{await old.DisposeAsync();}}}
        finally{control.Release(Slot);stopping=false;Refresh();}
        if(restart&&!closed)await StartAsync();else Status="Vị trí nhận kết nối đã dừng";
    }
    public async ValueTask DisposeAsync(){if(closed)return;closed=true;control.Changed-=Refresh;await StopAsync(false);if(engine is not null)await StopAsync(false);OpenChat=null;}
}
