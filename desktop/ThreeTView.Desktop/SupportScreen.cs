using System.Drawing;
using ThreeTView.SupportUI;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;

namespace ThreeTView.Desktop;

// One SDK session per approved request. No desktop shell, saved partners or editable credentials.
internal sealed class SupportScreen : IAsyncDisposable
{
    private readonly MainViewModel model;
    private readonly Mutex reservation;
    private readonly bool customer;
    private readonly Action stop;
    private readonly CancellationTokenSource lifetime=new();
    private readonly System.Windows.Forms.Timer timeout=new(){Interval=60000};

    private IncomingWindow? consent;
    private Task? startup;
    private bool streaming,disposed;
    internal string? Failure=>model.SupportFailure;
    internal string Stage {get;private set;}="khởi tạo";

    internal SupportScreen(bool customer, string leaf, Action stop, SupportConversation conversation,Guid audio)
    {
        this.customer=customer;
        this.stop=stop;
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "3TCloud","SupportSdk",customer?"customer":Path.Combine("staff",conversation.Id.ToString("N")));
        Directory.CreateDirectory(root);
        reservation=new Mutex(false,App.InstanceName(root),out var free);
        try
        {
            if(!free)throw new InvalidOperationException("Phiên hỗ trợ đã mở.");
            var profile=new ServiceProfile("wss://3tview.ezsoft.vn/ws",leaf);
            profile.Validate();
            File.WriteAllText(Path.Combine(root,"service-profile.json"),System.Text.Json.JsonSerializer.Serialize(profile));
            UiLanguage.Load(root);
            App.Theme(true,false);
            model=new MainViewModel(root,Dispatcher.CurrentDispatcher);
            model.HostWindow=()=>conversation.VisibleOwner();
            conversation.ReleaseInput=model.ReleaseInput;
            bool hosting=customer;
            RemoteSession? viewer=null;
            var windows=new ViewerWindowSet(model,conversation.Attach);
            void BindHost(){
                conversation.Chat.Files=model.Chat.Files;
                conversation.Chat.BindTools(model.Chat);
            }
            if(hosting){BindHost();model.Chat.Tools.PrepareAudio(audio);audio=default;}
            model.OpenViewer=session=>{
                if(disposed)throw new ObjectDisposedException(nameof(SupportScreen));
                hosting=false;viewer=session;
                if(!session.FromRoleSwap)session.Chat.Tools.PrepareAudio(audio);
                audio=default;
                if(session.FromRoleSwap){timeout.Stop();timeout.Start();}
                conversation.Chat.Files=session.Chat.Files;conversation.Chat.BindTools(session.Chat);
                void UpdateLink(){
                    if(disposed||viewer!=session)return;
                    var live=session.LinkState==RemoteLinkState.Live;
                    if(live)timeout.Stop();
                    conversation.SetStreaming(live);
                }
                session.PropertyChanged+=(_,change)=>{
                    if(change.PropertyName==nameof(RemoteSession.LinkState))UpdateLink();
                };
                session.ReverseHostRequested+=_=>{
                    if(disposed||viewer!=session)return;
                    viewer=null;hosting=true;streaming=false;
                    conversation.SetStreaming(false);
                    BindHost();
                    conversation.Show();
                    timeout.Stop();timeout.Start();
                };
                UpdateLink();
                return windows.OpenWhenApprovedAsync(session);
            };
            model.RestoreViewer=windows.Focus;
            model.CloseViewer=session=>{
                windows.Remove(session);
                if(!disposed && viewer==session)Dispatcher.CurrentDispatcher.BeginInvoke(new Action(()=>{
                    if(viewer==session)RequestStop();
                }));
            };
            model.PropertyChanged+=(_,args)=>{
                if(disposed || args.PropertyName!=nameof(MainViewModel.IsPending))return;
                if(!model.IsPending){consent?.CloseFromEngine();consent=null;return;}
                if(!hosting || !customer){Dispatcher.CurrentDispatcher.BeginInvoke(new Action(RequestStop));return;}
                if(!model.PasswordDecisionPending && consent==null){consent=new IncomingWindow(model);consent.Show();}
            };
            void StopIfEmpty(){
                if(disposed||!hosting||!streaming||model.IsActive||model.IsPending||model.HasAdditionalHostSessions)return;
                RequestStop();
            }
            model.PropertyChanged+=(_,change)=>{
                if(change.PropertyName==nameof(MainViewModel.HasAdditionalHostSessions)&&streaming)
                    Dispatcher.CurrentDispatcher.BeginInvoke(new Action(StopIfEmpty));
            };
            model.SharingChanged=active=>{
                if(disposed||!hosting)return;
                if(!active&&model.HasAdditionalHostSessions)return;
                conversation.SetStreaming(active);
                if(active){
                    if(streaming)return;
                    streaming=true;timeout.Stop();
                    foreach(var previous in model.Sessions.ToArray())
                        if(previous!=viewer && !previous.IsClosed)_=previous.CloseAsync();

                }
                else if(streaming)Dispatcher.CurrentDispatcher.BeginInvoke(new Action(StopIfEmpty));
            };
            timeout.Tick+=(_,_)=>RequestStop();
        }
        catch {reservation.Dispose();throw;}
    }

    private void RequestStop()
    {
        if(!disposed)stop();
    }

    private async Task ReadyAsync()
    {
        var ct=lifetime.Token;
        model.SupportLifetime=ct;
        Stage="đăng ký thiết bị";
        startup=model.InitializeAsync(receiveSupport:customer);
        await startup;
        if(model.SupportFailure!=null && !model.CanAddSession)throw new InvalidOperationException();
        Stage="chờ máy chủ xác nhận thiết bị";
        for(int i=0;i<200;i++)
        {
            ct.ThrowIfCancellationRequested();
            if(model.ServerConnected && model.CanAddSession &&
                (!customer || (model.PasswordAccessEnabled && model.PasswordDisplay.Length==4)))return;
            await Task.Delay(100,ct);
        }
        throw new TimeoutException();
    }

    // Caller validates either local approval or the one-use customer invitation.
    internal async Task<string> ShareAsync(Guid job, string nonce, string publicKey, string staffName)
    {
        if(!customer || startup!=null)throw new InvalidOperationException();
        using var rsa=RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey),out _);

        timeout.Start();
        await ReadyAsync();
        Stage="chuẩn bị thông tin kết nối";
        var bytes=Encoding.UTF8.GetBytes(job.ToString("N")+"|"+nonce+"|"+MainViewModel.NormalizeId(model.DeviceId)+"|"+model.PasswordDisplay);
        try{return Convert.ToBase64String(rsa.Encrypt(bytes,RSAEncryptionPadding.OaepSHA256));}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }

    internal async Task<string> InviteMore(Guid job,string nonce,string key){
        if(!customer||!streaming||disposed)throw new InvalidOperationException();
        Stage="mở thêm kết nối (kiểm tra MaxViewersPerHost và ConcurrentControl)";
        await model.PrepareAdditionalViewerAsync();
        lifetime.Token.ThrowIfCancellationRequested();
        if(!EnrollmentClient.NumericPassword(model.PasswordDisplay))throw new InvalidOperationException();
        using var rsa=RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key),out _);
        var bytes=Encoding.UTF8.GetBytes(job.ToString("N")+"|"+nonce+"|"+MainViewModel.NormalizeId(model.DeviceId)+"|"+model.PasswordDisplay);
        try{return Convert.ToBase64String(rsa.Encrypt(bytes,RSAEncryptionPadding.OaepSHA256));}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }

    internal async Task ConnectAsync(Guid job,string nonce,RSA key,string box,Func<Task<bool>> stillActive)
    {
        if(customer || startup!=null)throw new InvalidOperationException();
        var bytes=key.Decrypt(Convert.FromBase64String(box),RSAEncryptionPadding.OaepSHA256);
        try
        {
            var parts=Encoding.UTF8.GetString(bytes).Split('|');
            if(parts.Length!=4 || parts[0]!=job.ToString("N") || parts[1]!=nonce)throw new InvalidDataException();
            await ReadyAsync();
            if(!await stillActive() || disposed)throw new OperationCanceledException();
            await model.ConnectSupportAsync(parts[2],parts[3]);
        }
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }

    public async ValueTask DisposeAsync()
    {
        if(disposed)return;
        disposed=true;
        lifetime.Cancel();
        timeout.Dispose();
        consent?.CloseFromEngine();
        try
        {
            if(startup!=null)await startup;
            await model.DisposeAsync();
        }
        finally
        {
            reservation.Dispose();
            lifetime.Dispose();
        }
    }
}

