using System.Drawing;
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
    private Form? indicator;
    private IncomingWindow? consent;
    private Task? startup;
    private bool streaming,disposed;

    internal SupportScreen(bool customer, string leaf, nint handle, Action stop, SupportConversation conversation)
    {
        this.customer=customer;
        this.stop=stop;
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "3TCloud","SupportSdk",customer?"customer":"staff");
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
            model.HostWindow=()=>handle;
            conversation.ReleaseInput=model.ReleaseInput;
            if(customer)conversation.Chat.Files=model.Chat.Files;
            else
            {
                var windows=new ViewerWindowSet(model,conversation.Attach);
                model.OpenViewer=session=>{
                    conversation.Chat.Files=session.Chat.Files;
                    return windows.OpenAsync(session);
                };
                model.RestoreViewer=windows.Focus;
                model.CloseViewer=session=>{
                    windows.Remove(session);
                    if(!disposed)Dispatcher.CurrentDispatcher.BeginInvoke(new Action(RequestStop));
                };
            }
            model.PropertyChanged+=(_,args)=>{
                if(disposed || args.PropertyName!=nameof(MainViewModel.IsPending))return;
                if(!model.IsPending){consent?.CloseFromEngine();consent=null;return;}
                if(!customer){Dispatcher.CurrentDispatcher.BeginInvoke(new Action(RequestStop));return;}
                if(!model.PasswordDecisionPending && consent==null){consent=new IncomingWindow(model);consent.Show();}
            };
            model.SharingChanged=active=>{
                if(disposed||!customer)return;
                if(active){streaming=true;timeout.Stop();if(indicator!=null)indicator.Text="Đang chia sẻ màn hình";}
                else if(streaming)Dispatcher.CurrentDispatcher.BeginInvoke(new Action(RequestStop));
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
        startup=model.InitializeAsync(receiveSupport:customer);
        await startup;
        for(int i=0;i<200;i++)
        {
            ct.ThrowIfCancellationRequested();
            if(model.ServerConnected && model.CanAddSession &&
                (!customer || (model.PasswordAccessEnabled && model.PasswordDisplay.Length==4)))return;
            await Task.Delay(100,ct);
        }
        throw new TimeoutException();
    }

    // Called only from the affirmative branch of the local consent dialog.
    internal async Task<string> ShareAsync(Guid job, string nonce, string publicKey, string staffName)
    {
        if(!customer || startup!=null)throw new InvalidOperationException();
        using var rsa=RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey),out _);
        var button=new Button{Text="Dừng chia sẻ",Dock=DockStyle.Right,Width=128,FlatStyle=FlatStyle.Flat,
            ForeColor=Color.White,BackColor=Color.FromArgb(170,38,46)};
        button.Click+=(_,_)=>RequestStop();
        indicator=new Form{Text="Đang chuẩn bị chia sẻ",TopMost=true,FormBorderStyle=FormBorderStyle.FixedToolWindow,
            ClientSize=new Size(405,50),StartPosition=FormStartPosition.Manual,Font=new Font("Segoe UI",10),
            BackColor=Color.White,Location=new Point(Screen.PrimaryScreen!.WorkingArea.Left+12,Screen.PrimaryScreen.WorkingArea.Top+12)};
        indicator.Controls.Add(new Label{Text="Hỗ trợ viên: "+staffName,UseMnemonic=false,AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft,Dock=DockStyle.Fill,Padding=new Padding(8,0,0,0)});
        indicator.Controls.Add(button);
        indicator.FormClosing+=(_,e)=>{if(!disposed){e.Cancel=true;indicator.BeginInvoke(new Action(RequestStop));}};
        indicator.Show();
        timeout.Start();
        await ReadyAsync();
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
        if(indicator!=null)indicator.Text="Đang dừng chia sẻ…";
        try
        {
            if(startup!=null)await startup;
            await model.DisposeAsync();
        }
        finally
        {
            indicator?.Dispose();
            reservation.Dispose();
            lifetime.Dispose();
        }
    }
}
