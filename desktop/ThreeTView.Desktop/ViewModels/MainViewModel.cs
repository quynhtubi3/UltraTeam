using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
namespace ThreeTView.Desktop.ViewModels;
public sealed class MainViewModel:Observable,IAsyncDisposable {
    private readonly Views.RoleInvitePrompt roleInvitePrompt=new();
    public AsyncCommand RequestRoleSwap=>roleInvitePrompt.Request;
    private readonly Dictionary<RemoteSession,string> submittedCredentials=new();
    private readonly string root;private readonly Dispatcher dispatcher;
    private LocalStore? store;private DeviceIdentity? identity;private HistoryStore? history;
    private ServiceProfile? profile;private EnrollmentClient? client;private Enrollment? enrollment;
    private NativeEngine? engine;private string pendingSession="",peer="";
    private readonly HostControlReservation hostControl=new();
    private Task hostPoolStart=Task.CompletedTask;private long hostPoolGeneration;
    private bool savedPasswordAccess,passwordAccessEnabled,passwordAccessSupported,passwordDecisionPending;
    private Task passwordDecision=Task.CompletedTask;
    public bool PasswordAccessEnabled {get=>passwordAccessEnabled;private set=>Set(ref passwordAccessEnabled,value);}
    public bool PasswordAccessSupported {get=>passwordAccessSupported;private set{Set(ref passwordAccessSupported,value);Changed(nameof(PasswordAccessNotice));}}
    public bool PasswordDecisionPending {get=>passwordDecisionPending;private set{Set(ref passwordDecisionPending,value);Refresh();}}
    public string PasswordAccessNotice=>!PasswordAccessEnabled ? "Để nhận hỗ trợ, đóng ứng dụng rồi mở lối tắt “3TViewer – Nhận hỗ trợ bằng ID và PIN”." : string.Empty;
    private bool concurrentControlSupported;
    public bool ConcurrentControlSupported {get=>concurrentControlSupported;private set{Set(ref concurrentControlSupported,value);Changed(nameof(ConcurrentControlNotice));}}
    public string ConcurrentControlNotice=>ConcurrentControlSupported?"Tối đa 4 người có thể dùng chung chuột và bàn phím.":"Máy chủ chưa cho phép nhiều người cùng điều khiển.";
    public ObservableCollection<HostParticipant> HostParticipants {get;}=[];
    public bool HasAdditionalHostSessions=>HostParticipants.Any(p=>p.IsActive||p.IsPending);
    private async Task StartHostParticipantsAsync(NativeEngine owner,int capacity){
        var epoch=hostPoolGeneration;
        if(capacity is <1 or >4)return;
        try{
            for(int slot=1;slot<capacity;slot++){
                if(disposing||epoch!=hostPoolGeneration||!ReferenceEquals(engine,owner)||client is null||enrollment is null)break;
                if(HostParticipants.Any(p=>p.Slot==slot))continue;
                int index=slot;var currentClient=client;var currentEnrollment=enrollment;
                var participant=new HostParticipant(index,dispatcher,hostControl,()=>{
                    var cfg=currentClient.NativeConfig(currentEnrollment,true);PasswordAccessPolicy.Configure(cfg,PasswordAccessEnabled);cfg["hostPoolProtocol"]=1;cfg["hostSlot"]=index;return cfg;
                },HostWindow?.Invoke()??0,Path.Combine(root,"diagnostics",Guid.NewGuid().ToString("N")),()=>PasswordAccessEnabled);
                participant.PropertyChanged+=(_,_)=>{Changed(nameof(HasAdditionalHostSessions));Settings.Refresh();Disconnect.Refresh();};
                participant.ReverseViewerRequested+=offer=>StartReverseViewer(offer,participant.Chat);
                HostParticipants.Add(participant);await participant.StartAsync();
            }
        }catch(Exception){Status="Không mở đủ các vị trí người xem. Các phiên đã hoạt động được giữ riêng; hãy kiểm tra cấu hình N:1.";}
    }
    private async Task StopHostParticipantsAsync(){
        ++hostPoolGeneration;var previous=hostPoolStart;var items=HostParticipants.ToArray();
        await Task.WhenAll(items.Select(participant=>participant.DisposeAsync().AsTask()));
        try{await previous;}catch{}
        HostParticipants.Clear();Changed(nameof(HasAdditionalHostSessions));hostControl.Release(0);
    }
    private RemoteSession? selectedSession;
    private bool connecting,viewerInputActive;private long viewerGeneration;
    private object? viewerInputOwner;
    private Task inputFocusTask=Task.CompletedTask;
    private bool inputFocusRunning;private long inputFocusVersion;
    private readonly DispatcherTimer expiryTimer;
    private readonly CancellationTokenSource lifetime=new();
    private Task enrollmentMaintenance=Task.CompletedTask;
    private DateTimeOffset nextMaintenance;
    private bool disposing;
    private bool sessionFailed,historyLogged;private string? endReason;
    private SessionDiagnostics? connectionDiagnostics;private Task connectionDiagnosticWrite=Task.CompletedTask;
    private CancellationTokenSource operation=new();private long generation;
    private bool busy,active,pending,serverConnected,canControl,stayOffline,autoResuming,rejoining;private string status="Đang khởi tạo thiết bị…",server="Chưa kết nối",device="…",password="",remoteId="",remotePassword="",incoming="",metrics="Chưa có phiên video",codec="Chưa khởi tạo codec",connectionPath="Đường truyền: chưa xác định",permissionText="CHỈ XEM · Chưa cấp quyền điều khiển";private string? sessionNotice;private DateTimeOffset noticeUntil;private ConnectionPhase serverPhase;
    public Func<nint>? HostWindow {get;set;}
    public Func<RemoteSession,Task<nint>>? OpenViewer {get;set;}
    private string lastConnectionError="";
    private string pinHint="";
    public string PinHint {get=>pinHint;private set=>Set(ref pinHint,value);}
    private RemoteSession? latestLogin;
    public string LastConnectionError {get=>lastConnectionError;private set=>Set(ref lastConnectionError,value);}
    public Action<RemoteSession>? CloseViewer {get;set;}
    public Action<RemoteSession>? RestoreViewer {get;set;}
    public Action? AddRemoteSession {get;set;}
    // One-shot hint from a viewer's + dialog: open the next session as a tab there.
    public object? PendingViewerWindow {get;set;}
    public ObservableCollection<RemoteSession> Sessions {get;}=[];
    public int MaxRemoteSessions=>12;
    // ID resolution precedes creation of the outgoing tab.
    internal bool IsIdleForUpdate=>!disposing && !connecting && !Busy && !IsActive && !IsPending &&
        !HasAdditionalHostSessions && !Sessions.Any(s=>!s.IsEnded && !s.IsClosed);
    public bool CanAddSession=>!disposing && !Busy && !connecting && enrollment is not null && (Sessions.Count<MaxRemoteSessions || Sessions.Any(s=>s.IsEnded));
    public RemoteSession? SelectedSession {get=>selectedSession;set{
        if(value is not null && !Sessions.Contains(value))return;
        if(ReferenceEquals(selectedSession,value))return;
        selectedSession=value;ScheduleInputFocus();Changed();
    }}
    public void SetViewerInputActive(bool value){if(disposing)value=false;if(viewerInputActive==value)return;viewerInputActive=value;ScheduleInputFocus();}
    public void SetViewerInputActive(object owner,bool active,RemoteSession? target){
        SetViewerWindowInput(owner,active,active,target);
    }
    public void SetViewerWindowInput(object owner,bool windowActive,bool inputActive,RemoteSession? target){
        if(!windowActive){if(!ReferenceEquals(viewerInputOwner,owner))return;viewerInputOwner=null;SetViewerInputActive(false);return;}
        if(disposing)return;
        if(!ReferenceEquals(viewerInputOwner,owner)){SetViewerInputActive(false);viewerInputOwner=owner;}
        if(target is null||target.IsClosed||!Sessions.Contains(target)){SetViewerInputActive(false);return;}
        SelectedSession=target;SetViewerInputActive(inputActive);
    }
    private void ScheduleInputFocus(){
        ++inputFocusVersion;
        foreach(var session in Sessions)session.SetFocusAsync(false);
        if(inputFocusRunning)return;
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inputFocusRunning=true;inputFocusTask=completion.Task;_=ApplyInputFocusAsync(completion);
    }
    private async Task ApplyInputFocusAsync(TaskCompletionSource completion){
        Exception? failure=null;
        try{
            while(!disposing){
                var version=inputFocusVersion;
                await Task.WhenAll(Sessions.ToArray().Select(session=>session.SetFocusAsync(false)));
                if(version!=inputFocusVersion)continue;
                var target=viewerInputActive?SelectedSession:null;
                if(target is not null && !target.IsClosed && Sessions.Contains(target))await target.SetFocusAsync(true);
                if(version==inputFocusVersion)break;
            }
        }catch(Exception error){viewerInputActive=false;Status="Không chuyển được quyền nhập giữa các tab. Hãy ngắt phiên lỗi rồi thử lại.";failure=error;}
        finally{inputFocusRunning=false;}
        if(failure is null)completion.TrySetResult();else completion.TrySetException(failure);
    }
    public Action<bool>? SharingChanged {get;set;}
    public Action? ClearRemotePassword {get;set;}
    public Action? OpenSettings {get;set;}
    public Action? OpenChat {get;set;}
    public Action? CloseChat {get;set;}
    public ChatViewModel Chat {get;}
    public ActionCommand ShowChat {get;}
    public ObservableCollection<HistoryEntry> History {get;}=[];
    public string AboutText=>AppInfo.AboutText;
    public string BuildIdentity=>AppInfo.BuildIdentity;
    public string VersionDetails=>AppInfo.DetailsText;
    public string DeviceId {get=>device;private set=>Set(ref device,value);}
    private string copyFeedback="";
    private DispatcherTimer? copyTimer;
    public string CopyFeedback {get=>copyFeedback;private set=>Set(ref copyFeedback,value);}
    public string Status {get=>status;private set=>Set(ref status,value);}
    public string ServerStatus {get=>server;private set{Set(ref server,value);ServerPhase=ConnectionPhase.Offline;}}
    public bool ServerConnected {get=>serverConnected;private set{Set(ref serverConnected,value);Resume?.Refresh();}}
    public string Metrics {get=>metrics;private set=>Set(ref metrics,value);}
    public string Codec {get=>codec;private set=>Set(ref codec,value);}
    public string ConnectionPath {get=>connectionPath;private set=>Set(ref connectionPath,value);}
    public string PasswordDisplay=>password.Length==0?"Chưa có mật khẩu":password;
    public string PasswordExpiryText{
        get{
            if(password.Length==0)return "Chưa có mật khẩu — đang tự kết nối lại máy chủ.";
            if(enrollment is null)return "";
            if(enrollment.ApplicationPassword)return string.Empty;
            var left=enrollment.PasswordExpires-DateTimeOffset.UtcNow;
            return left<=TimeSpan.Zero?"Mật khẩu đã hết hạn — hãy tạo mật khẩu mới.":$"Còn {Math.Max(0,(int)left.TotalMinutes)}:{left.Seconds:00} trước khi hết hạn.";
        }
    }
    public string RemoteId {get=>remoteId;set{if(Set(ref remoteId,NormalizeId(value))){PinHint="";latestLogin=null;Changed(nameof(RemoteIdText));RemotePassword="";ClearRemotePassword?.Invoke();}}}
    public string RemoteIdText {get=>FormatEditableId(RemoteId);set=>RemoteId=value;}
    internal static string FormatEditableId(string value){var compact=NormalizeId(value);return compact.Length is >4 and <=8&&compact.All(char.IsAsciiDigit)?compact[..4]+" "+compact[4..]:compact;}
    public string RemotePassword {get=>remotePassword;set{if(Set(ref remotePassword,value) && value.Length>0){PinHint="";latestLogin=null;}}}
    private bool incomingRenewableAvailable;
    public bool IncomingRenewableAvailable {get=>incomingRenewableAvailable;private set{Set(ref incomingRenewableAvailable,value);Changed(nameof(SessionDurationNotice));}}
    public string SessionDurationNotice=>SessionConsent.DurationNotice(IncomingRenewableAvailable);
    public string IncomingIdentity {get=>incoming;private set=>Set(ref incoming,value);}
    public bool CanControl {get=>canControl;private set=>Set(ref canControl,value);}
    public string PermissionText {get=>permissionText;private set=>Set(ref permissionText,value);}
    public bool IsPending {get=>pending;private set{Set(ref pending,value);Refresh();}}
    public bool IsActive {get=>active;private set{Set(ref active,value);Refresh();}}
    public enum ConnectionPhase { Offline, Connecting }
    public ConnectionPhase ServerPhase {get=>serverPhase;private set=>Set(ref serverPhase,value);}
    private void Connecting(string message){ServerStatus=message;ServerPhase=ConnectionPhase.Connecting;}
    public bool Busy {get=>busy;private set{Set(ref busy,value);Refresh();}}
    public AsyncCommand Activate {get;}
    public AsyncCommand Resume {get;}
    public AsyncCommand Regenerate {get;}
    public AsyncCommand Connect {get;}
    public AsyncCommand Disconnect {get;}
    public AsyncCommand DisconnectPrimary {get;}
    private bool primaryStopping;
    private Task primaryStop=Task.CompletedTask;
    public AsyncCommand Approve {get;}
    public AsyncCommand ApproveControl {get;}
    public AsyncCommand Reject {get;}
    public ActionCommand CopyId {get;}
    public ActionCommand CopyPassword {get;}
    public event Action? CredentialsCopied;
    public ActionCommand CopyCredentials {get;}
    public ActionCommand Settings {get;}
    public MainViewModel(string root,Dispatcher dispatcher){
        this.root=root;this.dispatcher=dispatcher;
        // Restrictive marker used by the explicitly launched manual diagnostic.
        // It never approves a session and is never included in customer packages.
        if(File.Exists(Path.Combine(root,"view-only-test.flag")))hostControl.RestrictToViewOnly();
        Chat=new(text=>engine is { } current?current.SendChatAsync(text):Task.FromException(new IOException("No active chat")));
        Chat.Files=new FileTransferViewModel(
            path=>Active().SendFileOfferAsync(path),
            (id,directory,overwrite)=>Active().AcceptFileAsync(id,directory,overwrite),
            id=>Active().RejectFileAsync(id),
            id=>Active().CancelFileAsync(id));
        Chat.Files.OfferInGroup=path=>Active().SendFileOfferAsync(path,true);
        Chat.SendRoomCopy=(text,sender,epoch)=>engine is {} current?current.SendRoomCopyAsync(text,sender,epoch):Task.FromException(new IOException("No active chat"));
        ShowChat=new(()=>OpenChat?.Invoke());
        Activate=new(ActivateAsync,Failed,()=>!Busy&&!IsActive&&!IsPending&&identity is not null);
        Resume=new(ResumeAsync,Failed,()=>!Busy&&!IsActive&&!IsPending&&identity is not null&&(engine is null||!serverConnected));
        Regenerate=new(RegenerateAsync,Failed,()=>!Busy&&identity is not null);
        Connect=new(ConnectAsync,ConnectFailed,()=>CanAddSession);
        Disconnect=new(DisconnectAsync,Failed,()=>!Busy&&(IsActive||IsPending||HasAdditionalHostSessions||PasswordAccessEnabled));
        DisconnectPrimary=new(StopPrimarySessionAsync,Failed,()=>!Busy&&!primaryStopping&&(IsActive||IsPending));
        Approve=new(()=>DecisionAsync(true,"view-only"),Failed,()=>IsPending&&!Busy&&!PasswordDecisionPending);
        ApproveControl=new(()=>DecisionAsync(true,"view-control"),Failed,()=>IsPending&&!Busy&&!PasswordDecisionPending&&hostControl.Available(0));
        hostControl.Changed+=Refresh;
        Reject=new(()=>DecisionAsync(false,"view-only"),Failed,()=>IsPending&&!Busy&&!PasswordDecisionPending);
        CopyId=new(()=>{try{Clipboard.SetText(DeviceId.Replace(" ",""));Status="Đã sao chép ID thiết bị.";}catch(System.Runtime.InteropServices.COMException){Status="Clipboard đang bận. Vui lòng thử lại.";}},()=>enrollment is not null);
        CopyPassword=new(()=>CopyText(password,"Đã sao chép mật khẩu."),()=>password.Length>0);
        CopyCredentials=new(()=>{if(CopyText(RemoteCredentialText.Format(DeviceId.Replace(" ",""),password),""))CredentialsCopied?.Invoke();},()=>enrollment is not null && password.Length>0);
        Settings=new(()=>OpenSettings?.Invoke(),()=>!Busy&&!connecting&&!IsActive&&!IsPending&&!HasAdditionalHostSessions&&Sessions.Count==0);
        expiryTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};expiryTimer.Tick+=(_,_)=>MaintainEnrollment();expiryTimer.Start();
    }
    private NativeEngine Active()=>engine??throw new InvalidOperationException("Không có phiên hoạt động.");
    private void MaintainEnrollment(){
        var now=DateTimeOffset.UtcNow;
        if(sessionNotice is not null && now>=noticeUntil){
            sessionNotice=null;
            if(engine is not null && !IsActive && !IsPending && ServerConnected)Status="Sẵn sàng nhận yêu cầu — chưa chia sẻ màn hình";
        }
        if(disposing || password.Length==0 || enrollment is null)return;
        Changed(nameof(PasswordExpiryText));
        if(enrollment.ApplicationPassword){
            if(Busy || !enrollmentMaintenance.IsCompleted || now<nextMaintenance)return;
            var current=enrollment;var currentClient=client;if(currentClient is null)return;
            if(current.PasswordExpires<=now)enrollmentMaintenance=ExpireApplicationAsync(current);
            else if(current.CredentialExpires-now<=TimeSpan.FromSeconds(60))enrollmentMaintenance=RenewApplicationAsync(current,currentClient);
        }else if(enrollment.PasswordExpires<=now){password="";Changed(nameof(PasswordDisplay));if(!IsActive)Status="Mật khẩu đã hết hạn. Bấm Tạo mật khẩu mới để tiếp tục.";Refresh();}
    }
    private async Task RenewApplicationAsync(Enrollment current,EnrollmentClient currentClient){
        nextMaintenance=DateTimeOffset.UtcNow.AddSeconds(5);
        try{
            var renewed=await currentClient.RenewApplicationAsync(current,lifetime.Token);
            if(disposing || !ReferenceEquals(enrollment,current) || !ReferenceEquals(client,currentClient))return;
            enrollment=renewed;Changed(nameof(PasswordExpiryText));
        }catch(Exception e) when(e is HttpRequestException or OperationCanceledException or ObjectDisposedException){
            // Retry the same PIN while its authenticated lease remains valid.
            // Never re-enroll silently or extend the authorized media session.
        }catch(Exception e) when(e is InvalidOperationException or InvalidDataException or JsonException){
            if(!disposing && ReferenceEquals(enrollment,current))await ExpireApplicationAsync(current);
        }
    }
    private async Task ExpireApplicationAsync(Enrollment current){
        if(!ReferenceEquals(enrollment,current))return;
        enrollment=null;password="";Changed(nameof(PasswordDisplay));Changed(nameof(PasswordExpiryText));
        await CloseRemoteSessionsAsync();
        await StopSessionAsync(false);
        if(disposing)return;
        // A lease can lapse while Windows sleeps or the network is down. Re-enroll
        // automatically so the machine becomes reachable again without a manual click.
        if(profile is not null && identity is not null){
            Status="Đang tự kết nối lại máy chủ…";Connecting("Đang tự kết nối lại máy chủ…");Refresh();
            try{await ActivateAsync();}
            catch(OperationCanceledException){}
            catch(Exception e){Failed(e);}
            return;
        }
        Status="Không duy trì được xác thực máy chủ. Lượt mở này đã kết thúc; hãy tạo mật khẩu mới.";Refresh();
    }
    public async Task InitializeAsync(bool receiveSupport=false){try{
        var settings=new LocalSettings();
        await Task.Run(()=>{store=new(root);identity=new(store);history=new(store);settings=LoadSettings(store!);PruneDiagnostics(store);});
        savedPasswordAccess=settings.PasswordAccessEnabled;
        #if SUPPORT_SDK
        savedPasswordAccess=false;
#endif
        PasswordAccessEnabled=receiveSupport || savedPasswordAccess;Changed(nameof(PasswordAccessNotice));
        DeviceId="Chờ cấp ID";ReloadHistory();
        profile=ServiceProfile.Load(store!);
        if(profile is null){var resolved=await EndpointResolver.ResolveAsync(store!,null,EmbeddedEndpoint.Read(),CancellationToken.None);profile=resolved?.Profile;}
        Status="Sẵn sàng";ServerStatus=profile is null?"Chưa cấu hình máy chủ sản phẩm":profile.Development?"Máy chủ thử nghiệm":"Đang kết nối máy chủ…";Refresh();if(profile is not null)await ActivateAsync();
    }catch(Exception e){Failed(e);}}
    private CancellationToken Begin(){operation.Cancel();operation.Dispose();operation=new();++generation;return operation.Token;}
    public static string NormalizeId(string value)=>value.Replace(" ","").Replace("-","").ToUpperInvariant();
    private static string FormatId(string value)=>string.Join(" ",Enumerable.Range(0,value.Length/4).Select(i=>value.Substring(i*4,4)));
    public ServiceProfile? CurrentProfile=>profile;
    public async Task SaveProfileAsync(ServiceProfile value){value.Validate();if(store is null)return;await CloseRemoteSessionsAsync();await StopSessionAsync(false);store.Write("service-profile.json",JsonSerializer.SerializeToUtf8Bytes(value,EnrollmentClient.Json));profile=value;client?.Dispose();client=null;enrollment=null;password="";Changed(nameof(PasswordDisplay));Changed(nameof(PasswordExpiryText));ServerStatus="Đã lưu máy chủ — bấm Thử lại";Refresh();}

    private static LocalSettings LoadSettings(LocalStore value){try{
        var path=Path.Combine(value.Root,"settings.json");
        if(!File.Exists(path) || new FileInfo(path).Length>4096)return new();
        return JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(path))??new();
    }catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){return new();}}
    private void PersistSettings(){try{store?.Write("settings.json",JsonSerializer.SerializeToUtf8Bytes(new LocalSettings{PasswordAccessEnabled=savedPasswordAccess}));}catch(IOException){}}
    // Keep journals for roughly the last ten sessions / two weeks. Native media
    // telemetry inside each journal directory is pruned by generation.
    private static void PruneDiagnostics(LocalStore store){
        var root=Path.Combine(store.Root,"diagnostics");
        if(!Directory.Exists(root) || (File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)return;
        var cutoff=DateTime.UtcNow.AddDays(-14);
        var directories=new DirectoryInfo(root).EnumerateDirectories().Where(d=>(d.Attributes&FileAttributes.ReparsePoint)==0).OrderByDescending(d=>d.LastWriteTimeUtc).ToArray();
        for(var index=0;index<directories.Length;index++){
            var directory=directories[index];
            try{
                var keep=index<10 && directory.LastWriteTimeUtc>=cutoff && directory.EnumerateFileSystemInfos().Any();
                if(!keep)directory.Delete(true);
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
    }
    private async Task ActivateAsync(){
        if(identity is null || store is null)return;
        if(profile is null){OpenSettings?.Invoke();return;}
        if(IsActive)throw new InvalidOperationException("Hãy ngắt phiên trước khi đổi mật khẩu.");
        Connecting("Đang kết nối máy chủ…");stayOffline=false;Busy=true;var cancellation=Begin();var epoch=generation;
#if SUPPORT_SDK
        using var cancelled=SupportLifetime.Register(operation.Cancel);
#endif
        try{await CloseRemoteSessionsAsync();await CloseEngineAsync();client?.Dispose();client=new(profile);Status="Đang xác thực thiết bị…";
            Enrollment value;
            try{value=await client.ActivateAsync(identity,cancellation);}
            catch(Exception e) when(e is (HttpRequestException or TaskCanceledException) && !cancellation.IsCancellationRequested){
                // A short, bounded retry rides out a brief signaling restart; the
                // final error stays explicit instead of looping forever.
                Status="Máy chủ chưa phản hồi — đang thử lại…";await Task.Delay(TimeSpan.FromSeconds(2),cancellation);value=await client.ActivateAsync(identity,cancellation);
            }
            if(epoch!=generation)return;
            cancellation.ThrowIfCancellationRequested();
            enrollment=value;DeviceId=FormatId(value.PublicId??value.DeviceId);password=value.TemporaryPassword;Changed(nameof(PasswordDisplay));Changed(nameof(PasswordExpiryText));Status="Đang kết nối máy chủ…";await StartHostAsync(cancellation);}
        finally{Busy=false;Refresh();}
    }
    // Rejoins signaling with the current enrollment when credentials and password
    // are still valid, so a finished session does not force a brand-new password.
    private async Task ResumeAsync(){
        if(identity is null || store is null)return;
        if(profile is null){OpenSettings?.Invoke();return;}
        if(IsActive)throw new InvalidOperationException("Hãy ngắt phiên hiện tại trước.");
        if(rejoining)return;
        Connecting("Đang kết nối máy chủ…");stayOffline=false;rejoining=true;
        try{
            if(enrollment is not null && enrollment.CredentialExpires>DateTimeOffset.UtcNow && enrollment.PasswordExpires>DateTimeOffset.UtcNow){
                Busy=true;var cancellation=Begin();
                try{Status="Đang kết nối lại máy chủ…";await CloseEngineAsync();await StartHostAsync(cancellation);}
                finally{Busy=false;Refresh();}
                return;
            }
            await ActivateAsync();
        }finally{rejoining=false;}
    }
    // Rotation re-enrolls the device: the server revokes existing grants, issues a
    // new password and rotates device tokens before this app reconnects.
    private async Task RegenerateAsync(){
        if(Busy)return;
        if(profile is null){OpenSettings?.Invoke();return;}
        Status="Đang tạo mật khẩu mới và thu hồi phiên cũ…";
        await CloseRemoteSessionsAsync();
        await StopSessionAsync(false);
        await ActivateAsync();
    }
    private async Task StartHostAsync(CancellationToken cancellation){if(client is null || enrollment is null || enrollment.CredentialExpires<=DateTimeOffset.UtcNow)return;stayOffline=false;peer="";hostControl.ProtectHost(enrollment.HostDeviceId);var cfg=client.NativeConfig(enrollment,true);cfg["hostPoolProtocol"]=1;cfg["hostSlot"]=0;PasswordAccessPolicy.Configure(cfg,PasswordAccessEnabled);PasswordAccessSupported=false;await StartEngineAsync(cfg,HostWindow?.Invoke()??0,cancellation);}
    internal static string LookupHint(string? resolved,bool? online)=>online!=false?"":resolved is null
        ?"ID không tồn tại. Vui lòng kiểm tra lại."
        :"Máy đối tác đang ngoại tuyến.";
    internal bool FocusPartnerId {get;private set;}
    private void ShowIdError(string message){
        FocusPartnerId=true;
        PinHint=LastConnectionError=Status=message;
    }
#if SUPPORT_SDK
    private int supportCapacity=1;
    internal async Task PrepareAdditionalViewerAsync(){
        if(engine==null||!IsActive||!PasswordAccessEnabled||!ConcurrentControlSupported||supportCapacity<2)
            throw new InvalidOperationException();
        if(HostParticipants.Any(p=>p.IdleListener!=null))return;
        var needed=HostParticipants.Count+2;
        if(needed>Math.Min(4,supportCapacity))throw new InvalidOperationException();
        await (hostPoolStart=StartHostParticipantsAsync(engine,needed));
        if(!HostParticipants.Any(p=>p.IdleListener!=null))throw new InvalidOperationException();
    }
    internal string? SupportFailure {get;private set;}
    internal CancellationToken SupportLifetime {get;set;}
    internal async Task ConnectSupportAsync(string id,string pin)
    {
        if(!CanAddSession || Sessions.Any(s=>!s.IsEnded))throw new InvalidOperationException();
        RemoteId=id;
        RemotePassword=pin;
        try
        {
            await ConnectAsync();
            if(!Sessions.Any(s=>!s.IsEnded))throw new InvalidOperationException();
        }
        finally {RemotePassword="";}
    }
#endif
    private async Task ConnectAsync(){
        if(client is null || enrollment is null || identity is null)throw new InvalidOperationException("Hãy kích hoạt thiết bị trước.");
        if(connecting || disposing)return;
        var target=NormalizeId(RemoteId);var title=target;var requestedId=target;var numeric=EnrollmentClient.NumericId(target);
        PinHint="";latestLogin=null;FocusPartnerId=false;
        if(!numeric && (target.Length!=24 || !target.All(Uri.IsHexDigit))){
            ShowIdError("ID phải đủ 8 chữ số và không bắt đầu bằng 0.");return;
        }
        if(target==identity.DeviceId || target==enrollment.PublicId){
            ShowIdError("Bạn đang nhập ID của chính máy này.");return;
        }
        var secret=RemotePassword.Trim().Replace(" ","").ToUpperInvariant();if(numeric?!EnrollmentClient.NumericPassword(secret):secret.Length!=12 && !EnrollmentClient.NumericPassword(secret))throw new InvalidOperationException("Mật khẩu cần đủ 4 chữ số và không bắt đầu bằng 0.");
        if(enrollment.CredentialExpires<=DateTimeOffset.UtcNow)throw new InvalidOperationException("Xác thực đã hết hạn. Hãy kích hoạt lại thiết bị.");
        connecting=true;LastConnectionError="";Refresh();var epoch=viewerGeneration;var currentEnrollment=enrollment;var currentClient=client;RemoteSession? session=null;
        try{
            Status="Đang kiểm tra máy bên kia…";
            var lookup=await currentClient.ResolveHostAsync(currentEnrollment.ViewerDeviceId,currentEnrollment.ViewerToken,target,lifetime.Token);
            if(epoch!=viewerGeneration || disposing || enrollment is null || !ReferenceEquals(client,currentClient))return;
            if(lookup.Online==false){
                if(NormalizeId(RemoteId)==requestedId)ShowIdError(LookupHint(lookup.DeviceId,lookup.Online));
                return;
            }
            if(lookup.DeviceId is not null)target=lookup.DeviceId;
            if(target==identity.DeviceId)throw new InvalidOperationException("Không thể kết nối vào chính máy này.");
            if(target.Length!=24 || !target.All(Uri.IsHexDigit))throw new InvalidOperationException("Không tra cứu được danh tính máy đích.");
            if(await RestoreOrRetireViewerAsync(target))return;
            if(epoch!=viewerGeneration || disposing || enrollment is null || !ReferenceEquals(client,currentClient))return;
            if(Sessions.Count>=MaxRemoteSessions)throw new InvalidOperationException($"Đã đạt giới hạn {MaxRemoteSessions} phiên xem đồng thời. Hãy đóng một tab rồi thử lại.");
            LastConnectionError="";
            session=new RemoteSession(target,FormatId(title),dispatcher,OnSessionRemoved,lifetime.Token);
            latestLogin=session;
#if !SUPPORT_SDK
            submittedCredentials[session]=secret;
#endif
            session.PropertyChanged+=RemoteSessionChanged;session.ActivationRequested+=ActivateRemoteSession;session.ReverseHostRequested+=offer=>JoinAsHost(offer,session.Chat);
            AttachViewerRoom(session);
            Sessions.Add(session);SelectedSession=session;Refresh();
            var parent=await (OpenViewer?.Invoke(session)??throw new InvalidOperationException("Không có vùng hiển thị native."));
            if(epoch!=viewerGeneration || session.IsClosed || disposing){await session.CloseAsync();return;}
            const string mode="balanced";
            await session.StartAsync(currentClient.NativeConfig(currentEnrollment,false,target,secret,mode),parent,Path.Combine(root,"diagnostics",Guid.NewGuid().ToString("N")));
            ClearSubmittedCredential(requestedId,secret);
        }catch(OperationCanceledException) when(disposing || session?.IsClosed==true){if(session is not null)await session.CloseAsync();}
        catch{if(session is not null)await session.CloseAsync();throw;}
        // OpenViewer consumes the one-shot hint; clear it even when the attempt
        // aborts before any window opens so a retry cannot route to a stale target.
        finally{connecting=false;PendingViewerWindow=null;Refresh();}
    }
    private async void JoinAsHost(JsonElement offer,ChatViewModel previous){
        try{
            var listener=!IsActive && !IsPending?engine:null;
            var participant=listener==null?HostParticipants.FirstOrDefault(p=>p.IdleListener!=null):null;
            listener??=participant?.IdleListener;
            if(listener==null || disposing){Status="Đổi vai cần một vị trí nhận kết nối còn trống.";return;}
            var command=ReverseJoin(offer);
            if(command!=null){previous.TransferSwap(participant?.Chat??Chat,offer);await listener.SendAsync(command);}
        }catch(Exception){Status="Không gửi được yêu cầu đổi vai tới máy nhận.";}
    }
    private static JsonObject? ReverseJoin(JsonElement offer){
        if(offer.GetProperty("expires").GetDateTimeOffset()<=DateTimeOffset.UtcNow)return null;
        var cmd=new JsonObject{["type"]="role-join"};
        foreach(var (field,length) in new[]{("ticket",64),("sessionId",32),("inviteId",32),("peer",24)}){
            var text=offer.GetProperty(field).GetString();
            if(text==null || text.Length!=length || !text.All(Uri.IsHexDigit))return null;
            cmd[field]=text;
        }
        return cmd;
    }
    private async void StartReverseViewer(JsonElement offer,ChatViewModel previous){
        RemoteSession? session=null;
        try{
            var join=ReverseJoin(offer);
            if(join==null || disposing || enrollment==null || client==null)return;
            var target=join["peer"]!.GetValue<string>();
            if(Sessions.Count>=MaxRemoteSessions || Sessions.Any(s=>s.TargetId==target && !s.IsClosed)){
                Status="Không còn vị trí hoặc máy này đã có cửa sổ điều khiển.";return;
            }
            var config=client.NativeConfig(enrollment,false,target);
            config.Remove("sessionPassword");config["reverseJoin"]=join;
            session=new RemoteSession(target,previous.PeerComputerName.Length>0?previous.PeerComputerName:"Máy đối tác",dispatcher,OnSessionRemoved,lifetime.Token);
            session.FromRoleSwap=true;
            previous.TransferSwap(session.Chat,offer);
            session.PropertyChanged+=RemoteSessionChanged;session.ActivationRequested+=ActivateRemoteSession;session.ReverseHostRequested+=offer=>JoinAsHost(offer,session.Chat);
            AttachViewerRoom(session);
            Sessions.Add(session);SelectedSession=session;Refresh();
            var parent=await (OpenViewer?.Invoke(session)??throw new InvalidOperationException());
            if(disposing || session.IsClosed || offer.GetProperty("expires").GetDateTimeOffset()<=DateTimeOffset.UtcNow){await session.CloseAsync();return;}
            await session.StartAsync(config,parent,Path.Combine(root,"diagnostics",Guid.NewGuid().ToString("N")));
        }catch(Exception){Status="Không mở được cửa sổ xem sau khi đổi vai.";if(session!=null)await session.CloseAsync();}
    }
    private async Task<bool> RestoreOrRetireViewerAsync(string target){
        var existing=Sessions.FirstOrDefault(item=>item.TargetId==target);
        if(existing is null)return false;
        if(existing.IsEnded || existing.IsClosed){
            await existing.CloseAsync();
            return false;
        }
        SelectedSession=existing;
        RestoreViewer?.Invoke(existing);
        Status="Máy này đã có một phiên đang mở.";
        return true;
    }
    private void ActivateRemoteSession(RemoteSession session){if(!session.IsClosed && ReferenceEquals(session,SelectedSession))ScheduleInputFocus();}
    internal void ClearSubmittedCredential(string id,string submittedPassword){
        // Startup of C must not erase D's newly typed credentials while C awaits
        // its native pipe. Successful credentials use a separate DPAPI store.
        if(NormalizeId(RemoteId)!=id||RemotePassword.Trim().Replace(" ","").ToUpperInvariant()!=submittedPassword)return;
        RemotePassword="";ClearRemotePassword?.Invoke();
    }
    public bool RestoreRecentSession(string id){
        var compact=NormalizeId(id);var session=Sessions.FirstOrDefault(s=>!s.IsClosed&&!s.IsEnded&&(s.ConnectionId==compact||s.TargetId==compact));
        if(session is null)return false;SelectedSession=session;RestoreViewer?.Invoke(session);return true;
    }
    internal void RememberSuccessfulCredential(RemoteSession session){
        if(!session.Presenting||!submittedCredentials.Remove(session,out var pin))return;
        var local=new LocalStore(root);var retained=new PartnerStore(local).Load().Select(e=>e.Id).ToHashSet(StringComparer.Ordinal);
        new RememberedCredentialStore(local).Remember(session.ConnectionId,pin,retained);
    }
    internal string RememberedPassword(string id)=>new RememberedCredentialStore(new LocalStore(root)).TryGet(id,out var pin)?pin:"";
    internal void ClearRememberedPartners(){submittedCredentials.Clear();var local=new LocalStore(root);new RememberedCredentialStore(local).Clear();new PartnerStore(local).Clear();RemotePassword="";ClearRemotePassword?.Invoke();}
    private void RemoteSessionChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
        if(e.PropertyName==nameof(RemoteSession.IsEnded))Refresh();
        if(e.PropertyName==nameof(RemoteSession.Status) && sender is RemoteSession session && ReferenceEquals(session,SelectedSession) && !IsActive && !IsPending)Status=$"[{session.Title}] {session.Status}";
    }
    internal void AttachViewerRoom(RemoteSession source){
        source.Chat.RoomMessage=(local,text)=>{
            if(source.IsClosed || source.IsEnded || !Sessions.Contains(source))return;
            var name=source.ComputerName;
            var sender=local?"":PeerDisplayName.Valid(name) && System.Text.Encoding.UTF8.GetByteCount(name)<=128?name:"Thành-viên";
            foreach(var target in Sessions.Where(s=>s!=source && !s.IsClosed && !s.IsEnded).ToArray())
                _=target.Chat.CopyRoomMessageAsync(text,sender);
        };
    }
    private Task OnSessionRemoved(RemoteSession session){
        session.Chat.RoomMessage=null;
        if(ReferenceEquals(latestLogin,session)){
            latestLogin=null;
            if(!disposing && session.SessionFailed)PinHint=session.PinFailureHint;
        }
        submittedCredentials.Remove(session);
        if(session.SessionFailed)LastConnectionError=session.Title+": "+(session.EndMessage??SessionDiagnostics.FailureMessage(null));
        session.PropertyChanged-=RemoteSessionChanged;session.ActivationRequested-=ActivateRemoteSession;
        Sessions.Remove(session);
        if(ReferenceEquals(SelectedSession,session))SelectedSession=Sessions.LastOrDefault();
        CloseViewer?.Invoke(session);
        history?.Add(session.TargetId,"viewer",session.SessionFailed?"Không thành công":"Đã kết thúc");ReloadHistory();
        if(!disposing && !IsActive && !IsPending){
            sessionNotice=session.EndMessage??"Đã đóng phiên xem.";noticeUntil=DateTimeOffset.UtcNow.AddSeconds(30);
            Status=sessionNotice+(ServerConnected?" Sẵn sàng nhận yêu cầu mới.":"");
        }
        Refresh();return Task.CompletedTask;
    }
    public async Task CloseRemoteSessionsAsync(){
        ++viewerGeneration;
        viewerInputOwner=null;SetViewerInputActive(false);
        await Task.WhenAll(Sessions.ToArray().Select(session=>session.CloseAsync()));
        await inputFocusTask;
    }
    private void ConnectFailed(Exception error){
        var code=ConnectionFailure.Classify(error,client?.CertificateFailure);
        if(error is HttpRequestException or TaskCanceledException){var previous=connectionDiagnosticWrite;connectionDiagnosticWrite=Task.Run(()=>RecordConnectionFailureAsync(previous,code));}
        Status=error is InvalidOperationException or FileNotFoundException?error.Message:SessionDiagnostics.FailureMessage(code);LastConnectionError=Status;if(error is InvalidOperationException && Status.StartsWith("Mật khẩu cần",StringComparison.Ordinal))PinHint="Mật khẩu phải đủ 4 số, số đầu tiên khác 0.";Refresh();
    }
    private async Task StartEngineAsync(JsonObject config,nint parent,CancellationToken cancellation){if(parent==0)throw new InvalidOperationException("Cửa sổ ứng dụng chưa sẵn sàng.");registrationRetriesExhausted=false;sessionFailed=false;historyLogged=false;endReason=null;var instance=new NativeEngine();engine=instance;instance.Observe=value=>dispatcher.InvokeAsync(()=>OnEngineEvent(instance,value)).Task;await instance.StartAsync(config,parent,Path.Combine(root,"diagnostics",Guid.NewGuid().ToString("N")),cancellation);}
    private void OnEngineEvent(NativeEngine instance,JsonElement value){
        if(!ReferenceEquals(engine,instance))return;
        Chat.Tools.Observe(instance,value,Chat);
        roleInvitePrompt.Observe(instance,value,Chat.PeerComputerName.Length>0?Chat.PeerComputerName:"đang kết nối",Chat);
        if(value.GetProperty("type").GetString()=="role-join-ready"){StartReverseViewer(value.Clone(),Chat);return;}
        if(value.GetProperty("type").GetString()=="role-invited")Chat.RememberSwap(value);
        switch(value.GetProperty("type").GetString()){
            case "state":
                var state=value.GetProperty("state").GetString();
                if(state=="Terminated" && endReason is not null){SetControl(false);ServerConnected=false;break;}
                Status=state switch{"Connecting"=>"Đang kết nối…","Authenticating"=>"Đang xác thực…","AwaitingApproval"=>"Sẵn sàng nhận yêu cầu — chưa chia sẻ màn hình","Negotiating"=>"Đang thiết lập phiên mã hóa…","Streaming"=>CanControl?"Đang chia sẻ — đã cấp quyền điều khiển":"Đang chia sẻ màn hình — chỉ xem","Suspended"=>"Mạng gián đoạn — đã tạm dừng video","Backoff"=>"Đang xác thực lại kết nối…","Terminated"=>"Phiên đã kết thúc",_=>"Đang xử lý…"};
                if(state=="AwaitingApproval"){ServerConnected=true;ServerStatus="Trực tuyến — chờ yêu cầu";if(sessionNotice is not null && DateTimeOffset.UtcNow<noticeUntil)Status=sessionNotice+" Ứng dụng đang sẵn sàng nhận yêu cầu mới.";}
                if(state is "Suspended" or "Backoff" or "Terminated"){if(state=="Terminated")Chat.SetReady(false);else Chat.PauseChannel();ServerConnected=false;if(state!="Terminated")Connecting("Đang khôi phục kết nối…");SetControl(false);}
                if(state=="Streaming"){IsActive=true;IsPending=false;SharingChanged?.Invoke(true);}
                if(state=="Terminated"){IsActive=false;IsPending=false;SharingChanged?.Invoke(false);}break;
            case "host-capacity":
                ConcurrentControlSupported=value.TryGetProperty("concurrentControl",out var concurrent)&&concurrent.ValueKind==JsonValueKind.True;hostControl.SetConcurrent(ConcurrentControlSupported);
                PasswordAccessSupported=value.TryGetProperty("passwordAccessSupported",out var passwordSupport)&&passwordSupport.ValueKind==JsonValueKind.True;
                Changed(nameof(PasswordAccessNotice));
                int capacity=value.GetProperty("capacity").GetInt32();
                #if SUPPORT_SDK
                supportCapacity=capacity;
                capacity=1; // Additional listeners require a separate invitation accepted in chat.
#endif
                if(hostPoolStart.IsCompleted && capacity>1)hostPoolStart=StartHostParticipantsAsync(instance,capacity);
                break;
            case "control-unavailable":hostControl.Release(0);Status="Đã có người điều khiển. Bạn có thể chọn Cho xem + nhắn tin.";IsPending=true;break;
            case "approval-request":if(pendingSession!=value.GetProperty("sessionId").GetString())Chat.SetReady(false);PasswordDecisionPending=PasswordAccessPolicy.Authorized(PasswordAccessEnabled,PasswordAccessSupported,value);IncomingRenewableAvailable=value.TryGetProperty("renewableAvailable",out var renewableMode)&&renewableMode.ValueKind==JsonValueKind.True;pendingSession=value.GetProperty("sessionId").GetString()??"";if(pendingSession.Length>0){peer=value.GetProperty("viewerId").GetString()??"";IncomingIdentity=peer.EndsWith("_v",StringComparison.Ordinal)?FormatId(peer[..^2]):peer;historyLogged=false;}IsPending=pendingSession.Length>0;if(IsPending && PasswordDecisionPending)passwordDecision=DecidePasswordAsync(instance,pendingSession);break;
            case "peer-name":Chat.SetPeerComputerName(value.GetProperty("name").GetString());break;
            case "chat-state":Chat.ObserveChannel(value);break;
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
            case "permission":historyLogged=false;sessionFailed=false;SetControl(value.GetProperty("permission").GetString()=="view-control");if(value.TryGetProperty("chatAllowed",out var chatGrant)){Chat.SetPermission(chatGrant.GetBoolean());Chat.Files?.SetPermission(chatGrant.GetBoolean());}break;
            case "connection":ConnectionPath=value.GetProperty("relay").GetBoolean()?"Đường truyền: qua TURN relay":"Đường truyền: P2P trực tiếp";break;
            case "connection-progress":if(value.TryGetProperty("iceState",out var iceState)&&iceState.GetString()=="checking")ConnectionPath="Đang kiểm tra đường truyền P2P — chưa xác nhận nhận được video";break;
            case "metrics":var rtt=value.GetProperty("rttMs");Metrics=$"{value.GetProperty("fps").GetDouble():F1} FPS  ·  CPU {value.GetProperty("cpu").GetDouble():F1}%  ·  RAM {value.GetProperty("privateBytes").GetUInt64()/1048576} MiB"+(rtt.ValueKind==JsonValueKind.Number?$"  ·  RTT chẩn đoán {rtt.GetDouble():F1} ms":"");break;
            case "codec":var width=value.GetProperty("width").GetUInt32();var height=value.GetProperty("height").GetUInt32();var decoding=value.TryGetProperty("decode",out var decode)&&decode.GetBoolean();Codec=decoding?$"H.264 {width}×{height} · luồng giải mã":$"H.264 {width}×{height} · "+(value.GetProperty("hardwareMft").GetBoolean()?"hardware MFT đang dùng; GPU engine chưa xác minh":"mã hóa phần mềm");break;
            case "session-ended":
                // A relaunched host engine can receive the late end of a session it
                // never hosted (the server holds a suspended session for 20 s). It is
                // already listening, so a stale reason must not replace the ready state.
                if(!IsActive && !IsPending)break;
                endReason=value.GetProperty("reason").GetString();Status=endReason switch{"denied"=>"Máy bên kia đã từ chối yêu cầu.","expired"=>"Yêu cầu hoặc quyền truy cập đã hết hạn. Hãy tạo phiên mới.","credentials-rotated"=>"Mật khẩu đã được thay đổi; phiên cũ đã bị thu hồi.","peer-disconnected"=>"Máy bên kia đã ngắt kết nối.","reconnect-timeout"=>"Không thể phục hồi mạng trong thời hạn cho phép.","relay-unavailable"=>"Máy chủ chưa cấp được đường truyền TURN. Phiên đã dừng; hãy kiểm tra dịch vụ chuyển tiếp.",_=>"Phiên đã kết thúc."};
                // Auto-rejoin must not hide why the previous session ended.
                if(endReason is not (null or "local-disconnect" or "run-duration-reached" or "credentials-rotated")){sessionNotice=Status;noticeUntil=DateTimeOffset.UtcNow.AddSeconds(30);}
                // The host engine now stays alive across clean sessions, so the
                // ended event itself must clear the session UI instead of waiting
                // for an engine exit that no longer happens.
                hostControl.Release(0);ResetSessionUi();ServerStatus=CleanSessionEnd(endReason)?"Đang trở lại trực tuyến…":endReason=="credentials-rotated"?"Phiên đã bị thu hồi — hãy tạo mật khẩu mới":"Phiên đã đóng";
                break;
            case "failure":
                sessionFailed=true;
                var failureCode=value.TryGetProperty("code",out var failure)?failure.GetString():null;
                
#if SUPPORT_SDK
                SupportFailure=SessionDiagnostics.FailureMessage(failureCode);
#endif
                registrationRetriesExhausted=failureCode=="registration-retries-exhausted";
                if(endReason is null)Status=SessionDiagnostics.FailureMessage(failureCode);
                break;
            case "exited":dispatcher.BeginInvoke(new Action(async()=>await FinishedAsync(instance)));break;
        }
    }
    private async Task FinishedAsync(NativeEngine instance){if(!ReferenceEquals(engine,instance))return;try{await CloseEngineAsync(keepOtherHosts:registrationRetriesExhausted && CanAutoResume());ResetSessionUi();ServerStatus="Phiên đã đóng";if(!sessionFailed && endReason is null)Status="Phiên đã kết thúc.";}
        catch(Exception e){Failed(e);}
        Refresh();
        if(!disposing && !stayOffline && !rejoining && !autoResuming)await AutoResumeHostAsync();
    }
    private static bool CleanSessionEnd(string? reason)=>reason is "peer-disconnected" or "signaling-disconnected" or "expired" or "run-duration-reached" or "denied" or "relay-unavailable" or "reconnect-timeout";
    private bool registrationRetriesExhausted;
    private bool CanAutoResume()=>!disposing && !stayOffline && !rejoining && enrollment is not null && enrollment.CredentialExpires>DateTimeOffset.UtcNow && enrollment.PasswordExpires>DateTimeOffset.UtcNow && endReason is not "credentials-rotated";
    private async Task AutoResumeHostAsync(){
        // Only one supervisor may rejoin. Without this gate two engine exits can
        // wake together, both observe engine==null and each start a host engine.
        if(autoResuming||rejoining)return;
        autoResuming=true;
        try{
            if(disposing || Busy || IsActive || IsPending || stayOffline || engine is not null || rejoining)return;
            if(!CanAutoResume()){
                if(profile is null || identity is null)return;
                // The app-session lease can lapse while Windows sleeps or the
                // network is down. Enroll again instead of asking for a click.
                Busy=true;
                try{Status="Đang tự kết nối lại máy chủ…";Connecting("Đang tự kết nối lại máy chủ…");await ActivateAsync();}
                catch(OperationCanceledException){}
                catch(Exception e){Failed(e);}
                finally{Busy=false;Refresh();}
                return;
            }
            for(var attempt=1;attempt<=5;attempt++){
                if(disposing || Busy || IsActive || IsPending || stayOffline || engine is not null || rejoining || !CanAutoResume())return;
                Connecting(attempt==1?"Mất kết nối máy chủ — đang tự kết nối lại…":$"Đang tự kết nối lại máy chủ (lần {attempt}/5)…");
                try{await Task.Delay(TimeSpan.FromSeconds(Math.Min(30,1<<(attempt-1))),operation.Token);}catch(OperationCanceledException){return;}
                if(disposing || Busy || IsActive || IsPending || stayOffline || engine is not null || rejoining || !CanAutoResume())return;
                Busy=true;var cancellation=Begin();
                try{Status="Đang kết nối lại máy chủ…";await StartHostAsync(cancellation);return;}
                catch(OperationCanceledException){return;}
                catch(Exception){await CloseEngineAsync(keepOtherHosts:CanAutoResume());}
                finally{Busy=false;Refresh();}
            }
            if(!disposing)ServerStatus="Máy chủ chưa phản hồi — bấm Thử lại.";
        }finally{autoResuming=false;}
    }
    private void ResetSessionUi(){
        IsActive=false;IsPending=false;pendingSession="";SetControl(false);Chat.SetReady(false);CloseChat?.Invoke();
        ConnectionPath="Đường truyền: chưa xác định";Metrics="Chưa có phiên video";Codec="Chưa khởi tạo codec";
        SharingChanged?.Invoke(false);
        if(!historyLogged && peer.Length>0){history?.Add(peer,"host",sessionFailed?"Không thành công":"Đã kết thúc");ReloadHistory();historyLogged=true;}
    }
    private async Task DecidePasswordAsync(NativeEngine owner,string session){
        try{
            // The password was verified by the signaling server. This is only a
            // fallback for an engine that still asks for consent: grant the
            // strongest permission immediately, then downgrade if control is taken.
            if(!ReferenceEquals(engine,owner)||pendingSession!=session)return;
            await DecisionAsync(hostControl.Available(0),"view-control");
            if(ReferenceEquals(engine,owner)&&pendingSession==session&&IsPending)await DecisionAsync(false,"view-only");
        }catch(Exception error){if(ReferenceEquals(engine,owner)&&pendingSession==session){Failed(error);await owner.StopAsync();}}
        finally{if(ReferenceEquals(engine,owner)&&pendingSession==session)PasswordDecisionPending=false;}
    }
    private async Task DecisionAsync(bool approve,string permission){
        var current=engine;var session=pendingSession;var epoch=generation;
        if(current is null||!IsPending)return;
        if(approve&&permission=="view-control"&&!hostControl.Acquire(0)){Status="Chưa cấp được quyền điều khiển; kiểm tra chế độ nhiều người và trạng thái cleanup.";return;}
        try{await current.DecideAsync(session,approve,permission,IncomingRenewableAvailable);}
        catch{if(ReferenceEquals(engine,current)&&pendingSession==session&&permission=="view-control")hostControl.Release(0);throw;}
        if(!ReferenceEquals(engine,current)||pendingSession!=session||generation!=epoch)return;
        IsPending=false;
        if(approve){IsActive=true;Status=PasswordDecisionPending?"Đã xác thực mật khẩu — đang thiết lập phiên…":"Đã chấp thuận — đang thiết lập phiên…";SharingChanged?.Invoke(true);}else Status="Đã từ chối yêu cầu.";
    }
    private void SetControl(bool value){CanControl=value;PermissionText=value?"ĐIỀU KHIỂN · Host đã cấp quyền chuột/phím":"CHỈ XEM · Chưa cấp quyền điều khiển";}
    // Incoming Host workers never receive local Viewer input commands. A Viewer
    // that has not completed native startup cannot own remote keys/buttons yet.
    public void ReleaseInput()=>SelectedSession?.ReleaseInput();
    public async Task DisconnectAsync(){savedPasswordAccess=false;PasswordAccessEnabled=false;PersistSettings();Changed(nameof(PasswordAccessNotice));await StopSessionAsync(!disposing);}
    private Task StopPrimarySessionAsync()=>primaryStopping?primaryStop:StopPrimaryCoreAsync();
    private async Task StopPrimaryCoreAsync(){
        if(primaryStopping||engine is not { } old)return;
        var epoch=generation;primaryStopping=true;engine=null; // Retire only slot0 callbacks before teardown.
        // The global barrier covers retirement only, never replacement startup.
        // A replacement failing to enroll must not strand stop-all behind its
        // own FinishedAsync callback or permanently retain that startup error.
        primaryStop=RetirePrimaryAsync(old);
        // Fence input/start retirement before UI notifications or history I/O.
        ResetSessionUi();ServerConnected=false;Refresh();
        try{
            await primaryStop;
            hostControl.Release(0);PasswordDecisionPending=false;
            // Stop-all/expiration/closing supersede this local restart. Keep
            // sibling Host workers and outgoing Viewer sessions untouched.
            if(!disposing&&epoch==generation&&engine is null&&CanAutoResume())await StartHostAsync(operation.Token);
        }finally{primaryStopping=false;Refresh();}
    }
    private async Task RetirePrimaryAsync(NativeEngine old){try{await old.StopAsync();await passwordDecision;}finally{await old.DisposeAsync();}}
    // Ending a session keeps the product always-online: the app immediately
    // rejoins as host unless the user is offline, closing, or "Luôn trực tuyến" is off.
    private async Task StopSessionAsync(bool returnOnline){
        stayOffline=!returnOnline;operation.Cancel();++generation;Status="Đang ngắt kết nối…";ReleaseInput();await CloseEngineAsync();IsActive=false;IsPending=false;ServerConnected=false;pendingSession="";SetControl(false);ConnectionPath="Đường truyền: chưa xác định";SharingChanged?.Invoke(false);Metrics="Chưa có phiên video";
        if(returnOnline && !disposing){Status="Đang trở lại trực tuyến…";Connecting("Đang trở lại trực tuyến…");Refresh();await ResumeAsync();}
        else{Status="Đã ngắt kết nối an toàn";ServerStatus="Đã ngắt";Refresh();}
    }
    private async Task CloseEngineAsync(bool keepOtherHosts=false){
        roleInvitePrompt.Close();
        var old=engine;engine=null;IsPending=false;Chat.SetReady(false);CloseChat?.Invoke();ServerConnected=false;
        if(keepOtherHosts){
            if(old is not null)primaryStop=RetirePrimaryAsync(old);
            await primaryStop;
            hostControl.Release(0);
            PasswordDecisionPending=false;PasswordAccessSupported=false;
            return;
        }
        var stopping=old?.StopAsync()??Task.CompletedTask;
        try{
            await Task.WhenAll(stopping,StopHostParticipantsAsync(),passwordDecision,primaryStop);
            PasswordDecisionPending=false;PasswordAccessSupported=false;
        }finally{if(old is not null)await old.DisposeAsync();}
    }
    private bool CopyText(string text,string message){
        if(text.Length==0)return false;
        try{
            Clipboard.SetText(text);
        }catch(System.Runtime.InteropServices.COMException){
            Status="Clipboard đang bận. Vui lòng thử lại.";
            return false;
        }
        if(message.Length>0)ShowCopyFeedback(message);
        return true;
    }
    internal DispatcherTimer ShowCopyFeedback(string message){
        copyTimer?.Stop();
        CopyFeedback=message;
        var timer=new DispatcherTimer(DispatcherPriority.Normal,dispatcher){Interval=TimeSpan.FromSeconds(30)};
        copyTimer=timer;
        timer.Tick+=(_,_)=>ExpireCopyFeedback(timer);
        timer.Start();
        return timer;
    }
    internal void ExpireCopyFeedback(DispatcherTimer timer){
        timer.Stop();
        if(timer!=copyTimer)return;
        copyTimer=null;
        CopyFeedback="";
    }
    public void ApplyRemoteCredential(RemoteCredential credential,bool autoConnect){
        RemoteId=credential.Id;RemotePassword=credential.Password;
        // Pasting, including labeled payloads, is never a connection gesture.
        Status="Đã điền ID và mật khẩu — kiểm tra rồi bấm Enter hoặc Kết nối.";
    }
    private void ReloadHistory(){History.Clear();foreach(var item in history?.Load()??[])History.Add(item);}
    private async Task RecordConnectionFailureAsync(Task previous,string code){
        await previous.ConfigureAwait(false);
        try{
            if(connectionDiagnostics is null){var directory=Path.Combine(root,"diagnostics",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);connectionDiagnostics=new(directory);}
            await connectionDiagnostics.RecordAsync(JsonSerializer.SerializeToElement(new{type="failure",code})).ConfigureAwait(false);
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException){ }
    }
    private void Failed(Exception e){
        bool networkFailure=e is HttpRequestException || e is TaskCanceledException && !operation.IsCancellationRequested;
        var code=ConnectionFailure.Classify(e,client?.CertificateFailure);
#if SUPPORT_SDK
        SupportFailure=ConnectionFailure.IsCode(code)?ConnectionFailure.Message(code):"Không khởi tạo được thiết bị ("+e.GetType().Name+").";
#endif
        if(networkFailure && store is not null){var previous=connectionDiagnosticWrite;connectionDiagnosticWrite=Task.Run(()=>RecordConnectionFailureAsync(previous,code));}
        Status=networkFailure && ConnectionFailure.IsCode(code)?ConnectionFailure.Message(code):e switch{
        TaskCanceledException=>"Máy chủ phản hồi quá lâu. Kiểm tra kết nối mạng và thử lại.",
        OperationCanceledException=>"Đã hủy thao tác.",
        InvalidOperationException or InvalidDataException or FileNotFoundException=>e.Message,
        HttpRequestException=>"Không kết nối được máy chủ. Kiểm tra mạng, địa chỉ WSS và chứng chỉ TLS.",
        IOException=>"Không thể trao đổi dữ liệu với máy chủ. Kiểm tra mạng và thử lại.",
        _=>"Không thể hoàn tất kết nối. Kiểm tra máy chủ, chứng chỉ và trạng thái mạng."};ServerStatus="Cần kiểm tra kết nối";ServerConnected=false;Busy=false;Refresh();}
    private void Refresh(){Changed(nameof(CanAddSession));Activate?.Refresh();Resume?.Refresh();Regenerate?.Refresh();Connect?.Refresh();Disconnect?.Refresh();DisconnectPrimary?.Refresh();Approve?.Refresh();ApproveControl?.Refresh();Reject?.Refresh();CopyId?.Refresh();CopyPassword?.Refresh();CopyCredentials?.Refresh();Settings?.Refresh();}
    public async ValueTask DisposeAsync(){disposing=true;expiryTimer.Stop();lifetime.Cancel();await enrollmentMaintenance;await CloseRemoteSessionsAsync();await StopSessionAsync(false);
        if(client is not null && enrollment is {ApplicationPassword:true} current){using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));try{await client.EndApplicationAsync(current,deadline.Token);}catch(Exception e) when(e is HttpRequestException or OperationCanceledException or ObjectDisposedException){}}
        await connectionDiagnosticWrite;operation.Dispose();lifetime.Dispose();client?.Dispose();identity?.Dispose();hostControl.Dispose();password="";RemotePassword="";}
    private sealed class LocalSettings{public bool PasswordAccessEnabled{get;set;}}
}
