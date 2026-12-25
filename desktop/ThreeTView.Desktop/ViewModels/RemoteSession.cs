using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
namespace ThreeTView.Desktop.ViewModels;
public enum RemoteLinkState{Waiting,Live,Offline}
public sealed class RemoteSession:Observable {
    // A remote copy takes precedence until the local clipboard changes again.
    internal uint? ClipboardAtRemoteCopy {get;set;}
    private readonly Dispatcher dispatcher;private readonly Func<RemoteSession,Task> removed;
    private readonly CancellationTokenSource lifetime;
    private NativeEngine? engine;
    private Task retiredEngine=Task.CompletedTask;
    private Task starting=Task.CompletedTask,focusWrite=Task.CompletedTask;private Task? closing;
    private bool focusRunning,focusOffRequired;
    private bool closed,started,approved,awaitingApproval,failed,presenting,canControl,canTypeText,focused,desiredFocus,inputFenced;private string? endReason;
    private uint remoteWidth,remoteHeight;
    private RemoteLinkState linkState=RemoteLinkState.Waiting;
    private string status="Đang mở phiên xem…",metrics="Chưa có phiên video",codec="Chưa khởi tạo codec",connectionPath="Đường truyền: đang thương lượng…",permissionText="CHỈ XEM · Chưa cấp quyền điều khiển";
    public string TargetId {get;}
    public string Title {get;}
    public string ConnectionId {get;}
    public string ComputerName=>Chat.PeerComputerName;
    public string DisplayTitle=>ComputerName.Length>0?ComputerName:Title;
    public string TabTitle=>ComputerName.Length>0?ComputerName:LinkState switch{
        RemoteLinkState.Live=>UiLanguage.Text("Máy đối tác"),
        RemoteLinkState.Offline=>UiLanguage.Text("Đã ngắt kết nối"),
        _=>UiLanguage.Text("Đang kết nối")
    };
    public bool SeparateWindow {get;}
    public ChatViewModel Chat {get;}
    public AsyncCommand Disconnect {get;}
    public AsyncCommand InviteRoleChange {get;}
    private readonly Views.RoleInvitePrompt incomingRolePrompt=new();
    private bool paneVisible;
    public bool PaneVisible {get=>paneVisible;internal set=>Set(ref paneVisible,value);}
    private long roleEpoch;
    private readonly DispatcherTimer roleInviteTimeout;
    internal event Action<JsonElement>? ReverseHostRequested;
    private void FinishRoleInvite(){
        roleInviteTimeout.Stop();InviteRoleChange.Refresh();
    }
    public bool RoleInviteAvailable=>roleEpoch>0 && CanControl && Presenting && !IsEnded && !closed;
    public string RoleInviteHint => IsEnded ? "Phiên đã kết thúc." : !Presenting ? "Đang chờ hình ảnh của máy bên kia." : !CanControl ? "Đổi vai cần quyền điều khiển." : roleEpoch<=0 ? "Phiên này chưa có hỗ trợ đổi vai từ hai đầu và máy chủ." : "Mời "+DisplayTitle+" đổi chiều điều khiển";
    private void UpdateRoleInvite(long epoch){
        if(roleEpoch!=epoch)FinishRoleInvite();
        roleEpoch=epoch;
        Changed(nameof(RoleInviteAvailable));InviteRoleChange.Refresh();
    }
    public string Status {get=>status;private set=>Set(ref status,value);}
    public string Metrics {get=>metrics;private set=>Set(ref metrics,value);}
    public string Codec {get=>codec;private set=>Set(ref codec,value);}
    public string ConnectionPath {get=>connectionPath;private set=>Set(ref connectionPath,value);}
    public string PermissionText {get=>permissionText;private set=>Set(ref permissionText,value);}
    public bool HasInputFocus {get=>focused;private set=>Set(ref focused,value);}
    public bool CanControl {get=>canControl;private set=>Set(ref canControl,value);}
    public RemoteLinkState LinkState {get=>linkState;private set{if(Set(ref linkState,value))Changed(nameof(TabTitle));}}
    public bool CanTypeText {get=>canTypeText;private set=>Set(ref canTypeText,value);}
    public bool Presenting {get=>presenting;private set=>Set(ref presenting,value);}
    public uint RemoteWidth=>remoteWidth;
    public uint RemoteHeight=>remoteHeight;
    public double RemoteAspect=>remoteWidth>0&&remoteHeight>0?(double)remoteWidth/remoteHeight:16.0/9.0;
    public bool Approved{get=>approved;private set=>Set(ref approved,value);}
    public bool IsClosed=>closed;
    private bool paneMinimized;
    private bool playbackSelected,remoteAudio;
    private long lastAudio;
    public bool RemoteAudio{get=>remoteAudio;private set{if(Set(ref remoteAudio,value))Changed(nameof(AudioHint));}}
    public string AudioHint=>RemoteAudio?"Máy bên kia đang chia sẻ âm thanh":"Máy bên kia chưa chia sẻ âm thanh";
    internal bool PlaybackEnabled=>playbackSelected;
    internal async void ReportAudio(bool enabled){
        lastAudio=Environment.TickCount64;
        if(!enabled){RemoteAudio=false;return;}
        if(RemoteAudio||closed)return;
        RemoteAudio=true;
        while(RemoteAudio&&!closed&&Environment.TickCount64-lastAudio<1800)await Task.Delay(400);
        RemoteAudio=false;
    }
    internal void SelectPlayback(bool selected){
        if(playbackSelected==selected)return;
        playbackSelected=selected;
        SyncPlayback();
    }
    // Sound follows the selected tab even when chat takes keyboard focus.
    private void SyncPlayback(){
        if(started && !closed && !IsEnded && engine is {} current)
            _=WritePlaybackAsync(current,PlaybackEnabled,playbackSelected);
    }
    private static async Task WritePlaybackAsync(NativeEngine current,bool enabled,bool selected){
        try{await current.SendAsync(new JsonObject{["type"]="playback",["enabled"]=enabled,["selected"]=selected});}
        catch(Exception e) when(e is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException or TimeoutException){
            // An engine stopping during a tab switch must not interrupt another session.
        }
    }
    public bool PaneMinimized {get=>paneMinimized;internal set=>Set(ref paneMinimized,value);}
    public bool IsEnded {get;private set;}
    public int CloseShortcutSlot {get;internal set;}
    public string CloseShortcutHint=>$"Đóng riêng phiên này (Ctrl+Shift+F{CloseShortcutSlot})";
    internal bool FromRoleSwap {get;set;}
    internal string PinFailureHint {get;private set;}="";
    internal static string LoginHint(string code,bool waiting,bool authorized)=>authorized?"":code switch {
        "pin-incorrect" or "pin-expired" or "pin-cooldown"=>SessionDiagnostics.FailureMessage(code),
        "pair-rejected"=>"Mật khẩu bị từ chối. Kiểm tra lại hoặc thử sau.",
        "session-failed" when waiting=>"Không kết nối được. Kiểm tra mật khẩu và mạng.",
        _=>""
    };
    public bool SessionFailed=>failed;
    // Set only by a terminal event; shown on the main window after the tab closes.
    public string? EndMessage {get;private set;}
    public RemoteSession(string targetId,string title,Dispatcher dispatcher,Func<RemoteSession,Task> removed,CancellationToken appLifetime,bool separateWindow=false){
        TargetId=targetId;Title=title;var compact=title.Replace(" ","");ConnectionId=EnrollmentClient.NumericId(compact)?compact:targetId;SeparateWindow=separateWindow;this.dispatcher=dispatcher;this.removed=removed;
        lifetime=CancellationTokenSource.CreateLinkedTokenSource(appLifetime);
        Chat=new(text=>engine is { } current?current.SendChatAsync(text):Task.FromException(new IOException("No active chat")));
        Chat.SendRoomCopy=(text,sender,epoch)=>Active().SendRoomCopyAsync(text,sender,epoch);
        Chat.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(ChatViewModel.PeerComputerName)){Changed(nameof(ComputerName));Changed(nameof(DisplayTitle));Changed(nameof(TabTitle));}};
        Chat.Files=new FileTransferViewModel(
            path=>Active().SendFileOfferAsync(path),
            (id,directory,overwrite)=>Active().AcceptFileAsync(id,directory,overwrite),
            id=>Active().RejectFileAsync(id),
            id=>Active().CancelFileAsync(id));
        Chat.Files.OfferInGroup=path=>Active().SendFileOfferAsync(path,true);
        Disconnect=new(CloseAsync,_=>{},()=>!closed);
        roleInviteTimeout=new DispatcherTimer(DispatcherPriority.Normal,dispatcher){Interval=TimeSpan.FromSeconds(30)};
        roleInviteTimeout.Tick+=(_,_)=>{FinishRoleInvite();Status="Lời mời đổi vai đã hết hạn.";};
        InviteRoleChange=new(async()=>{
            if(!Views.LocalConsentInput.IsLocalGesture()){
                Status="Hãy bấm Đổi vai trực tiếp trên máy này.";
                return;
            }
            roleInviteTimeout.Start();
            await Active().SendAsync(new JsonObject{["type"]="role-invite",["roleEpoch"]=roleEpoch});
        },_=>{FinishRoleInvite();Status="Không gửi được lời mời đổi vai.";},()=>RoleInviteAvailable && !roleInviteTimeout.IsEnabled);
        PropertyChanged+=(_,e)=>{
            if(e.PropertyName is nameof(Presenting) or nameof(CanControl))UpdateRoleInvite(roleEpoch);
        };
    }
    public CancellationToken Lifetime=>lifetime.Token;
    internal RemoteDisplays? Displays {get;private set;}
    private void SetDisplays(RemoteDisplays? value){
        if(Displays==value)return;
        Displays=value;Changed(nameof(Displays));
    }
    internal async Task<bool> SelectDisplayAsync(RemoteDisplays list,int index){
        if(!ReferenceEquals(list,Displays) || !list.Allows(index) || !CanControl || !Presenting || IsEnded || closed)return false;
        try{
            await Active().SendAsync(new JsonObject{["type"]="select-display",["index"]=index,["displayEpoch"]=list.Epoch});
            return true;
        }catch(Exception ex) when(ex is IOException or InvalidOperationException or OperationCanceledException or TimeoutException){return false;}
    }
    private NativeEngine Active()=>engine??throw new InvalidOperationException("Không có phiên hoạt động.");
    public Task StartAsync(JsonObject config,nint parent,string diagnosticsDirectory){
        if(closed)throw new OperationCanceledException();
        if(engine is not null)throw new InvalidOperationException("Phiên đã được mở.");
        return starting=StartCoreAsync(config,parent,diagnosticsDirectory);
    }
    private async Task StartCoreAsync(JsonObject config,nint parent,string diagnosticsDirectory){
        if(parent==0)throw new InvalidOperationException("Cửa sổ ứng dụng chưa sẵn sàng.");
        var instance=new NativeEngine();engine=instance;
        instance.Observe=value=>dispatcher.InvokeAsync(()=>OnEngineEvent(instance,value)).Task;
        await instance.StartAsync(config,parent,diagnosticsDirectory,lifetime.Token);
        if(closed || IsEnded)return;
        started=true;SyncPlayback();focusOffRequired=true;await PumpFocus(instance);
    }
    private void OnEngineEvent(NativeEngine instance,JsonElement value){
        if(closed || !ReferenceEquals(engine,instance))return;
        Chat.Tools.Observe(instance,value,Chat,this);
        incomingRolePrompt.Observe(instance,value,DisplayTitle,Chat,viewer:true);
        if(value.GetProperty("type").GetString()=="role-invited")Chat.RememberSwap(value);
        switch(value.GetProperty("type").GetString()){
            case "role-join-ready":ReverseHostRequested?.Invoke(value.Clone());break;
            case "role-invite-ready":UpdateRoleInvite(value.GetProperty("roleEpoch").GetInt64());break;
            case "role-invited" when value.GetProperty("roleEpoch").GetInt64()==roleEpoch:
                Status=value.TryGetProperty("hostInvited",out var origin) && origin.GetBoolean()?"Máy bên kia muốn đổi vai.":"Đang chuyển quyền điều khiển…";break;
            case "role-invite-result" when value.GetProperty("roleEpoch").GetInt64()==roleEpoch:
                FinishRoleInvite();
                Status=value.GetProperty("accepted").GetBoolean()?"Máy bên kia đã đồng ý đổi vai.":"Lời mời đổi vai đã đóng.";break;
            case "display-list":
                if(RemoteDisplays.Parse(value) is {} list)SetDisplays(list);
                break;
            case "peer-name":Chat.SetPeerComputerName(value.GetProperty("name").GetString());break;
            case "activate-request":ActivationRequested?.Invoke(this);break;
            case "state":
                var state=value.GetProperty("state").GetString();
                if(state is "Suspended" or "Backoff" or "Terminated" or "Connecting")UpdateRoleInvite(0);
                if(state=="AwaitingApproval")awaitingApproval=true;
                if(state=="Negotiating")Approved=true;
                // Keep the specific denial/expiry/revocation reason visible.
                if(state=="Terminated" && endReason is not null){SetControl(false);break;}
                Status=state switch{"Connecting"=>"Đang kết nối…","Authenticating"=>"Đang xác thực…","AwaitingApproval"=>approved?"Đang khôi phục phiên đã được duyệt — chờ máy bên kia kết nối lại…":"Đang chờ máy bên kia chấp thuận…","Negotiating"=>"Đang thiết lập phiên mã hóa…","Streaming"=>"Đã xác thực — đang chờ khung hình đầu tiên…","Suspended"=>"Mạng gián đoạn — đã tạm dừng video","Backoff"=>"Đang xác thực lại kết nối…","Terminated"=>"Phiên đã kết thúc",_=>"Đang xử lý…"};
                LinkState=state switch{"Streaming"=>RemoteLinkState.Live,"Terminated"=>RemoteLinkState.Offline,_=>RemoteLinkState.Waiting};
                if(state is "Suspended" or "Backoff" or "Terminated"){ConnectionPath="Đường truyền: chưa xác định";if(state=="Terminated")Chat.SetReady(false);else Chat.PauseChannel();SetControl(false);Presenting=false;}
                break;
            case "chat-state":Chat.ObserveChannel(value);break;
            case "input-text-capability":CanTypeText=CanControl && value.GetProperty("supported").GetBoolean();break;
            case "chat-message":Chat.ObserveMessage(value);break;
            case "chat-delivered":Chat.Delivered(value.TryGetProperty("sequence",out var deliveredSequence)&&deliveredSequence.TryGetInt64(out var deliveredValue)?deliveredValue:0);break;
            case "chat-error":Chat.ObserveError(value);break;
            case "file-state":
            case "file-offer":
            case "file-status":
            case "file-progress":
            case "file-complete":
            case "file-error":
            case "file-cancelled":Chat.Files?.Apply(value);break;
            case "permission":failed=false;SetControl(value.GetProperty("permission").GetString()=="view-control");if(value.TryGetProperty("chatAllowed",out var chatGrant)){Chat.SetPermission(chatGrant.GetBoolean());Chat.Files?.SetPermission(chatGrant.GetBoolean());}break;
            case "input-fenced":
                // Safety fence: the engine released held keys and keeps video alive,
                // but this session never regains input.
                inputFenced=true;SetControl(false);
                Status=value.TryGetProperty("released",out var releasedFlag)&&releasedFlag.ValueKind==JsonValueKind.True
                    ?"Đã giải phóng phím an toàn; video vẫn tiếp tục. Kết nối lại nếu cần điều khiển."
                    :"Đã khóa điều khiển để an toàn; video vẫn tiếp tục. Kết nối lại nếu cần điều khiển.";
                break;
            case "connection":ConnectionPath=value.GetProperty("relay").GetBoolean()?"Đường truyền: qua TURN relay":"Đường truyền: P2P trực tiếp";break;
            case "connection-progress":if(value.TryGetProperty("iceState",out var iceState)&&iceState.GetString()=="checking")ConnectionPath="Đang kiểm tra các đường truyền khả dụng…";break;
            case "video-progress":if(value.TryGetProperty("presented",out var shown)&&shown.TryGetUInt64(out ulong count)&&count>0){Presenting=true;LinkState=RemoteLinkState.Live;Status=inputFenced?"Đang hiển thị màn hình — chỉ xem (điều khiển đã khóa để an toàn)":CanControl?"Đang hiển thị màn hình — có thể điều khiển":"Đang hiển thị màn hình — chỉ xem";}break;
            case "metrics":var rtt=value.GetProperty("rttMs");Metrics=$"{value.GetProperty("fps").GetDouble():F1} FPS  ·  CPU {value.GetProperty("cpu").GetDouble():F1}%  ·  RAM {value.GetProperty("privateBytes").GetUInt64()/1048576} MiB"+(rtt.ValueKind==JsonValueKind.Number?$"  ·  RTT chẩn đoán {rtt.GetDouble():F1} ms":"");break;
            case "codec":{
                var frameWidth=value.GetProperty("width").GetUInt32();var frameHeight=value.GetProperty("height").GetUInt32();
                Codec=$"H.264 {frameWidth}×{frameHeight} · luồng giải mã";
                if(frameWidth>0&&frameHeight>0&&(frameWidth!=remoteWidth||frameHeight!=remoteHeight)){
                    remoteWidth=frameWidth;remoteHeight=frameHeight;
                    Changed(nameof(RemoteWidth));Changed(nameof(RemoteHeight));Changed(nameof(RemoteAspect));
                }
                break;}
            case "session-ended":
                endReason=value.GetProperty("reason").GetString();
                Status=endReason switch{"role-change-released"=>"Đã đóng chiều điều khiển cũ để đổi vai.","denied"=>"Máy bên kia đã từ chối yêu cầu.","expired"=>"Yêu cầu hoặc quyền truy cập đã hết hạn. Hãy tạo phiên mới.","credentials-rotated"=>"Mật khẩu đã được thay đổi; phiên cũ đã bị thu hồi.","peer-disconnected"=>"Máy bên kia đã ngắt kết nối.","reconnect-timeout"=>"Không thể phục hồi mạng trong thời hạn cho phép.","relay-unavailable"=>"Máy chủ chưa cấp được đường truyền TURN. Phiên đã dừng; hãy kiểm tra dịch vụ chuyển tiếp.",_=>"Phiên đã kết thúc."};
                if(endReason is not (null or "local-disconnect"))EndMessage=Status;
                SetControl(false);Chat.SetReady(false);LinkState=RemoteLinkState.Offline;
                break;
            case "failure":
                failed=true;LinkState=RemoteLinkState.Offline;
                if(endReason is null){
                    // The signaling server aborts rejected requests without a reason;
                    // only this stage (requested, never negotiated) can be a PIN or
                    // authorization refusal.
                    var code=SessionDiagnostics.SafeFailure(value.TryGetProperty("code",out var failureCode)?failureCode.GetString():null);
                    PinFailureHint=LoginHint(code,awaitingApproval,approved);
                    Status=awaitingApproval&&!approved && code=="session-failed"?SessionDiagnostics.ApprovalFailureMessage:SessionDiagnostics.FailureMessage(code);
                    EndMessage=Status;
                }
                Changed(nameof(SessionFailed));break;
            case "exited":
                LinkState=RemoteLinkState.Offline;
                if(!approved || endReason=="role-change-released"){dispatcher.BeginInvoke(new Action(async()=>await CloseAsync()));break;}
                // Keep the tab and its reason after the authenticated transport ends.
                // Release the worker independently of when the operator closes the tab.
                engine=null;started=false;HasInputFocus=false;IsEnded=true;
                retiredEngine=instance.DisposeAsync().AsTask();
                SetControl(false);Chat.SetReady(false);Presenting=false;
                Status=(EndMessage??"Phiên đã kết thúc.")+" Kết nối lại để mở phiên mới.";
                Changed(nameof(IsEnded));break;
        }
    }
    private void SetControl(bool value){if(!value)SetDisplays(null);if(inputFenced)value=false;CanTypeText=false;CanControl=value;PermissionText=inputFenced?"CHỈ XEM · Điều khiển đã khóa để an toàn":value?"ĐIỀU KHIỂN · Host đã cấp quyền chuột/phím":"CHỈ XEM · Chưa cấp quyền điều khiển";}
    public Task SetFocusAsync(bool value){
        if(closed || IsEnded || desiredFocus==value)return focusWrite;
        desiredFocus=value;if(!value){HasInputFocus=false;focusOffRequired=true;}
        if(started && engine is { } current)PumpFocus(current);
        return focusWrite;
    }
    private Task PumpFocus(NativeEngine current){
        if(focusRunning)return focusWrite;
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        focusRunning=true;focusWrite=completion.Task;_=RunFocusAsync(current,completion);return focusWrite;
    }
    private async Task RunFocusAsync(NativeEngine current,TaskCompletionSource completion){
        Exception? failure=null;
        try{
            while(!closed && ReferenceEquals(engine,current)){
                // One in flight plus one latest intent. A required OFF barrier
                // cannot be coalesced away by a subsequent return to this tab.
                bool value=focusOffRequired?false:desiredFocus;focusOffRequired=false;
                try{await current.SetInputFocusAsync(value);}
                catch(Exception e) when(e is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException or TimeoutException){HasInputFocus=false;if(!closed)await current.AbortInputAsync("owner-focus",NativeEngine.InputFailureCause(e));break;}
                HasInputFocus=value && desiredFocus && !focusOffRequired && !closed;
                if(!focusOffRequired && value==desiredFocus)break;
            }
        }catch(Exception error){HasInputFocus=false;failure=error;}
        finally{focusRunning=false;}
        if(failure is null)completion.TrySetResult();else completion.TrySetException(failure);
    }
    public event Action<RemoteSession>? ActivationRequested;
    public async Task<bool> SendTextAsync(string text){var current=engine;if(current is null || !CanControl || !CanTypeText || !focused)throw new InvalidOperationException("Chưa được cấp quyền gõ chữ.");return await current.SendTextAsync(text);}
    public void SendKey(int vk,bool down){var current=engine;if(current is null || !CanControl || !focused || vk<1 || vk>255)return;_=SafeInput(current,new JsonObject{["t"]="key",["vk"]=vk,["down"]=down});}
    public void ReleaseInput(){var current=engine;if(current is null || !started)return;_=SafeInput(current,new JsonObject{["t"]="release"});}
    private static async Task SafeInput(NativeEngine current,JsonObject input){try{await current.SendInputAsync(input);}catch(Exception e) when(e is IOException or OperationCanceledException or InvalidDataException or ObjectDisposedException or TimeoutException){await current.AbortInputAsync(cause:NativeEngine.InputFailureCause(e));}}
    public Task CloseAsync(){
        incomingRolePrompt.Close();
        FinishRoleInvite();
        if(closing is not null)return closing;
        // Publish the completion BEFORE synchronous teardown/removal callbacks
        // can reenter CloseAsync. ??= assigns only after the async method returns.
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        closing=completion.Task;_=CompleteCloseAsync(completion);return closing;
    }
    private async Task CompleteCloseAsync(TaskCompletionSource completion){
        try{await CloseCoreAsync();completion.TrySetResult();}catch(Exception error){completion.TrySetException(error);}
    }
    private async Task CloseCoreAsync(){
        closed=true;HasInputFocus=false;LinkState=RemoteLinkState.Offline;Disconnect.Refresh();lifetime.Cancel();
        SetControl(false);Chat.SetReady(false);Presenting=false;
        // Stop revokes the native focus waiter and sends disconnect immediately;
        // do not wait out its deadline before beginning process/peer cleanup.
        _=engine?.StopAsync();
        try{
            try{await starting;}catch(Exception e) when(e is IOException or OperationCanceledException or InvalidOperationException or ObjectDisposedException){}
            await focusWrite;
        }finally{
            // Focus/startup failure must not skip disposal of the process/pipe.
            var old=engine;engine=null;
            try{await retiredEngine;if(old is not null)await old.DisposeAsync();}
            finally{try{await removed(this);}finally{lifetime.Dispose();}}
        }
    }
}
