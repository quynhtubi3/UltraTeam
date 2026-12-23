using System.IO;
using System.Windows;
using System.Windows.Controls;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using ThreeTView.Support;
using Line=ThreeTView.Support.ChatLine;

namespace ThreeTView.Desktop;

// The support request owns the conversation. A viewer only borrows its dock.
internal sealed class SupportConversation : IDisposable
{
    private readonly ChatWorkspaceViewModel workspace=new();
    private readonly SharingWindow dock;
    private readonly Button request=new(){Content="Yêu cầu chia sẻ màn hình",Margin=new Thickness(6,2,6,4),
        Padding=new Thickness(4,5,4,5),FontSize=12,FontWeight=FontWeights.SemiBold};
    private ChatInvitation? invite;
    private bool sharing;
    private readonly MenuItem queue=new(){Header="Hàng chờ"};
    private readonly bool staff;
    private Line[] previous=[];
    private bool initial=true;
    private bool disposed;
    internal ChatViewModel Chat {get;}
    internal Guid Id {get;}
    internal Action? ReleaseInput {get;set;}

    internal SupportConversation(Job job,bool staff,Func<string,Task> send,Action share,Action finish,Action showQueue)
    {
        agentName=job.StaffName;target=job.StaffId;
        Id=job.Id;
        this.staff=staff;
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "3TCloud","SupportSdk",staff?"staff":"customer");
        Directory.CreateDirectory(root);
        UiLanguage.Load(root);
        App.Theme(true,false);
        Chat=new ChatViewModel(send){TrimOutgoing=true,StartedAt=job.Started??job.Requested};
        Chat.RemoteName=staff?job.Requester:job.StaffName;
        Chat.SetReady(true);
        workspace.Upsert(this,staff?job.Requester:job.StaffName,Chat,new ActionCommand(finish),"Kết thúc hỗ trợ",incoming:!staff);
        workspace.Select(this);
        dock=new SharingWindow(this,releaseInput:()=>ReleaseInput?.Invoke(),workspace:workspace,preferencesRoot:root);
        dock.OpenSessionButton.Content="3TViewer • Hỗ trợ";
        panel=(ChatWorkspacePanel)dock.WorkspaceHost.Content;
        dock.ExpandSupport.Visibility=Visibility.Visible;
        dock.ExpandSupport.Click+=(_,_)=>Enlarge?.Invoke();
        panel.RecipientsLabel.Visibility=Visibility.Collapsed;
        panel.SetViewing(false);
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(dock);
        var menu=new ContextMenu();
        var expand=new MenuItem{Header="Mở chat lớn"};
        expand.Click+=(_,_)=>Enlarge?.Invoke();menu.Items.Add(expand);
        if(staff){queue.Click+=(_,_)=>showQueue();menu.Items.Add(queue);var move=new MenuItem{Header="Chuyển người hỗ trợ"};move.Click+=(_,_)=>Transfer?.Invoke();menu.Items.Add(move);}
        var end=new MenuItem{Header="Kết thúc hỗ trợ"};
        end.Click+=(_,_)=>finish();
        menu.Items.Add(end);
        panel.ContextMenu=menu;
        request.Template=(ControlTemplate)App.Current.FindResource("SessionToolButton");
        request.ContentTemplate=(DataTemplate)App.Current.FindResource("ChatScreenGlyph");request.Width=24;request.Height=24;
        request.Margin=new Thickness(1,0,2,0);request.Padding=new Thickness(0);
        ToggleScreen=()=>{if(!request.IsEnabled||disposed)return;if(sharing)StopScreen?.Invoke();else if(staff)share();else SendOffer(false);};
        request.Click+=(_,_)=>ToggleScreen();
        workspace.Selected!.InlineStatus=request;
        if(!staff)workspace.Selected.CustomerAudio=new ActionCommand(ToggleAudio);
        RefreshScreen(false);
        dock.SupportActions.Visibility=Visibility.Collapsed;
        dock.UseSupportLayout();
        Chat.AppendText(!staff,job.Content,1,job.Requested.LocalDateTime.ToString("HH:mm"),false);
    }

    internal void UpdateSession(string time,int waiting)
    {
        if(TimeSpan.TryParse(time,out var elapsed))Chat.StartedAt=DateTimeOffset.UtcNow-elapsed;
        queue.Header=$"Hàng chờ ({waiting})";
    }

    internal void SetStreaming(bool active)
    {
        if(disposed||sharing==active)return;
        sharing=active;RefreshScreen(false);

    }

    readonly ChatWorkspacePanel panel;
    internal Action? Enlarge;
    bool large;
    internal ChatWorkspacePanel TakePanel(){
        panel.PrivateChat.LayoutTransform=new System.Windows.Media.ScaleTransform(1.25,1.25);
        panel.PrivateChat.ComposerBox.MinHeight=40;
        panel.RecipientsLabel.Visibility=panel.RecipientStrip.Visibility=Visibility.Collapsed;
        large=true;dock.Hide();dock.WorkspaceHost.Content=null;
        panel.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed&&large){panel.MarkViewed();panel.FocusDraft();}}));
        return panel;
    }
    internal ChatRecipient Recipient=>workspace.Selected!;
    internal Action ToggleScreen {get;}
    internal Action<DeskCommand>? MediaCommand;
    int target;
    string agentName;
    MediaOffer? localOffer;
    ChatInvitation? mediaCard,confirmAudio;
    Guid shown;
    internal void ToggleAudio(){
        if(disposed)return;
        if(Chat.Tools.Available)Chat.Tools.Audio.Execute(null);
        else if(!staff&&!sharing&&!waitingForScreen&&LocalConsentInput.IsLocalGesture()){
            if(localOffer!=null)return;
            confirmAudio?.End();
            int recipient=target;
            confirmAudio=new ChatInvitation(Chat,"Âm thanh cần phiên màn hình. Cho phép "+agentName+" xem, điều khiển máy, nghe mic và tiếng thiết bị khi họ chấp nhận?",DateTimeOffset.UtcNow.AddSeconds(90),yes=>{
                if(yes&&recipient==target)SendOffer(true);
            });
        }
    }
    void SendOffer(bool audio){
        if(staff||disposed||target<=0||sharing||waitingForScreen||!LocalConsentInput.IsLocalGesture())return;
        if(localOffer!=null)return;
        var offer=new MediaOffer(Guid.NewGuid(),target,audio,DateTimeOffset.UtcNow.AddSeconds(90));
        localOffer=offer;shown=default;confirmAudio?.End();
        MediaCommand?.Invoke(new("media",Id,StaffId:target,OfferId:offer.Token,WithAudio:audio));
    }
    internal void ClearOffer(string status){
        mediaCard?.End(status);mediaCard=null;shown=default;localOffer=null;
    }
    internal void UpdateMedia(Job job,DeskView view){
        if(target!=job.StaffId){ClearOffer("Đã chuyển hỗ trợ viên");confirmAudio?.End();}
        target=job.StaffId;agentName=job.StaffName;
        var offer=view.Media;
        if(offer==null||offer.StaffId!=target||offer.Until<=view.Now){
            // A poll started before the click may finish while the send is queued.
            if(shown==default && localOffer!=null && localOffer.Until>DateTimeOffset.UtcNow)return;
            ClearOffer("Yêu cầu đã đóng");return;
        }
        if(offer.Token==shown||offer.Challenge!=null)return;
        if(staff?Self!=target:localOffer?.Token!=offer.Token)return;
        mediaCard?.End();shown=offer.Token;
        var scope=offer.Audio?"màn hình, quyền điều khiển, mic hai chiều và tiếng thiết bị":"màn hình và quyền điều khiển";
        string prompt=staff?"Khách muốn chia sẻ "+scope+". Kết nối ngay?":"Đã mời "+agentName+" nhận chia sẻ "+scope+".";
        mediaCard=new ChatInvitation(Chat,prompt,DateTimeOffset.UtcNow+(offer.Until-view.Now),yes=>{
            if(disposed||shown!=offer.Token||target!=offer.StaffId)return;
            if(!yes){localOffer=null;MediaCommand?.Invoke(new("cancel-media",Id,OfferId:offer.Token));}
            else if(staff&&!sharing&&!waitingForScreen)MediaCommand?.Invoke(new("share",Id,OfferId:offer.Token,WithAudio:offer.Audio));
        },outgoing:!staff);
    }
    internal MediaOffer? ConsumeOffer(DeskView view,string nonce){
        var issued=localOffer;
        if(staff||disposed||sharing||issued==null||issued.Until<=DateTimeOffset.UtcNow||
           view.Media is not {} offer||offer.Until<=view.Now||offer.Challenge!=nonce||offer.Token!=issued.Token||
           offer.StaffId!=target||offer.Audio!=issued.Audio||view.ShareNonce!=nonce)return null;
        ClearOffer("Đã chấp nhận");return issued;
    }
    bool waitingForScreen;

    internal Button ScreenState=>request;

    internal void RestorePanel(){
        if(!large||disposed)return;
        panel.PrivateChat.ClearValue(FrameworkElement.LayoutTransformProperty);
        panel.PrivateChat.ComposerBox.MinHeight=34;
        panel.RecipientStrip.Visibility=Visibility.Visible;
        large=false;dock.WorkspaceHost.Content=panel;
    }
    internal void Show(){if(large)Enlarge?.Invoke();else dock.ExpandChat();}
    internal nint VisibleOwner(){
        if(large && Window.GetWindow(panel) is {} host)return new System.Windows.Interop.WindowInteropHelper(host).Handle;
        if(!dock.IsVisible)Show();
        if(large && Window.GetWindow(panel) is {} hub)return new System.Windows.Interop.WindowInteropHelper(hub).Handle;
        return new System.Windows.Interop.WindowInteropHelper(dock).Handle;
    }

    internal SharingWindow Attach(ViewerWindow viewer)
    {
        if(disposed)throw new ObjectDisposedException(nameof(SupportConversation));
        dock.AttachViewer(viewer);
        return dock;
    }

    internal void Sharing(bool pending,bool connected)
    {
        RefreshScreen(pending||connected);
        if(!pending){invite?.End();invite=null;}
    }

    internal bool Group {get;set;}
    internal int Self {get;set;}
    internal Action? Transfer {get;set;}
    internal Action? StopScreen {get;set;}
    internal void AskScreen(string name,Action<bool> answer)
    {
        invite?.End();
        invite=new ChatInvitation(Chat,"Cho phép "+name+" xem và điều khiển màn hình của bạn?",DateTimeOffset.UtcNow.AddSeconds(90),answer);
        Show();
    }
    private void RefreshScreen(bool waiting)
    {
        waitingForScreen=waiting;
        request.IsEnabled=sharing || !waiting;
        request.ToolTip=sharing?"Dừng chia sẻ màn hình":waiting?"Chờ kết nối":staff?"Yêu cầu chia sẻ màn hình":"Cho phép hỗ trợ viên xem và điều khiển máy khi chấp nhận";
        request.Content=sharing;
    }

    private int lastSequence;
    internal int ReadThrough=>!disposed && panel.PrivateChat.ShowingLatest?lastSequence:0;
    internal void Sync(Line[] lines,int last,int peerReadThrough)
    {
        // Matching the overlap also handles the rolling 200-line server buffer,
        // repeated text and reconnects without replaying sounds or losing a draft.
        int overlap=last>0 && lastSequence>0
            ? Math.Clamp(lastSequence-(last-lines.Length),0,Math.Min(previous.Length,lines.Length))
            : Math.Min(previous.Length,lines.Length);
        while(overlap>0 && !previous.AsSpan(previous.Length-overlap).SequenceEqual(lines.AsSpan(0,overlap)))overlap--;
        for(int i=overlap;i<lines.Length;i++)
        {
            var line=lines[i];

            bool mine=staff?line.Staff&&(line.SenderId==0||line.SenderId==Self):!line.Staff;
            Chat.AppendText(mine,!mine && Group && line.Sender.Length>0?line.Sender+" · "+line.Text:line.Text,last>0?last-lines.Length+i+1:0,line.At.LocalDateTime.ToString("HH:mm"),!initial);
        }
        lastSequence=last;
        Chat.SupportReceipt(peerReadThrough);
        previous=lines;
        initial=false;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;invite?.End();StopScreen=null;
        ClearOffer("Đã kết thúc");confirmAudio?.End();MediaCommand=null;
        ReleaseInput=null;
        dock.CloseFromEngine();
        workspace.Dispose();
        Chat.Files=null;
        Chat.SetReady(false);
    }
}
