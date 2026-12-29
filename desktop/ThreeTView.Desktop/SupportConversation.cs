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
    private bool disposed,reviewing;
    internal ChatViewModel Chat {get;}
    internal Guid Id {get;}
    internal Action? ReleaseInput {get;set;}

    internal SupportConversation(Job job,bool staff,Func<string,Task> send,Action share,Action finish,Action showQueue)
    {
        requester=job.Requester;agentName=job.StaffName;target=job.StaffId;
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
        workspace.Selected!.Calls=Calls=new(Chat,Id);
        Calls.SelectAudio(true);
        Calls.DisconnectRequested=_=>{
            if(!disposed&&Group)StopScreen?.Invoke();
        };
        dock=new SharingWindow(this,releaseInput:()=>ReleaseInput?.Invoke(),workspace:workspace,preferencesRoot:root);
        dock.Activated+=(_,_)=>{if(!large&&!disposed&&!reviewing)Calls.SelectAudio(true);};
        dock.OpenSessionButton.Content="3TViewer • Hỗ trợ";
        panel=(ChatWorkspacePanel)dock.WorkspaceHost.Content;
        dock.ExpandSupport.Visibility=Visibility.Visible;
        dock.ExpandSupport.Click+=(_,_)=>Enlarge?.Invoke();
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
        request.Margin=default;request.Padding=new Thickness(0);
        ToggleScreen=()=>{if(!request.IsEnabled||disposed)return;if(sharing)StopScreen?.Invoke();else if(staff)share();else SendOffer(false);};
        request.Click+=(_,_)=>ToggleScreen();
        workspace.Selected!.InlineStatus=request;
        RefreshScreen(false);
        dock.SupportActions.Visibility=Visibility.Collapsed;
        dock.UseSupportLayout();
        reactionSender=send;
        Chat.AppendText(!staff,job.Content,1,null,false,job.Requested);
        Chat.Messages.Last().AlwaysTime=true;
        Track(1);
        foreach(var decision in job.PickupHistory??[])
            _=new ChatInvitation(Chat,decision.Name.Split(" · ")[0]+" muốn được tiếp nhận yêu cầu của bạn?",
                decision.At,_=>{},resolved:decision.Accepted?"Đã chấp nhận":"Đã từ chối");
    }

    internal void UpdateSession(string time,int waiting)
    {
        if(TimeSpan.TryParse(time,out var elapsed))Chat.StartedAt=DateTimeOffset.UtcNow-elapsed;
        queue.Header=$"Hàng chờ ({waiting})";
    }

    internal bool Streaming=>sharing;
    internal void SetStreaming(bool active)
    {
        if(disposed||sharing==active)return;
        if(active&&localOffer is {StaffId:0} batch)Extension=batch.Token;
        sharing=active;if(!active&&Extension!=default){ClearOffer("Đã dừng chia sẻ");Extension=default;}RefreshScreen(false);

    }

    readonly ChatWorkspacePanel panel;
    internal Action? Enlarge;
    bool large;
    internal void AttachMemberButton(Button button)=>panel.AttachMemberButton(button);
    internal ChatWorkspacePanel TakePanel(){
        panel.PrivateChat.LayoutTransform=new System.Windows.Media.ScaleTransform(ChatHub.LargeChatScale,ChatHub.LargeChatScale);
        panel.PrivateChat.ComposerBox.Height=ChatHub.LargeComposerHeight;
        panel.RecipientStrip.Visibility=Visibility.Collapsed;
        panel.MemberButton.Visibility=Visibility.Collapsed;
        panel.Margin=new Thickness(0,6,0,0);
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
    internal ChatCalls Calls {get;}
    ChatInvitation? mediaCard;
    Guid shown;
    void SendOffer(bool audio){
        if(staff||disposed||target<=0||sharing||waitingForScreen||!LocalConsentInput.IsLocalGesture())return;
        if(localOffer!=null)return;
        var offer=new MediaOffer(Guid.NewGuid(),Group?0:target,audio,DateTimeOffset.UtcNow.AddSeconds(90));
        localOffer=offer;shown=default;
        MediaCommand?.Invoke(new("media",Id,StaffId:offer.StaffId,OfferId:offer.Token,WithAudio:audio));
    }
    internal void ClearOffer(string status){
        mediaCard?.End(status);mediaCard=null;shown=default;localOffer=null;
    }
    internal Guid Extension {get;private set;}
    internal bool Joining;
    internal void UpdateMedia(Job job,DeskView view){
        var members=job.Members??[];
        Group=members.Length>1;
        if(Group){
            senderColors.ForSupport(false,0,requester);
            foreach(var member in members)senderColors.ForSupport(true,member.Id,member.Name);
        }
        if(workspace.Selected is {} selected){
            var slots=new[]{0}.Concat(Enumerable.Range(1,members.Length))
                .Where(i=>i==0?staff:!staff||members[i-1].Id!=Self).ToArray();
            selected.RequestDisconnect=i=>{if(i>=0&&i<slots.Length)Calls.RequestDisconnect(slots[i]);};
        }
        workspace.Selected?.SetSupportNames(Group?
            (staff?new[]{job.Requester}:Array.Empty<string>()).Concat(members.Where(m=>!staff||m.Id!=Self).Select(m=>m.Name)).ToArray():[]);
        bool extend=!staff&&sharing&&Group&&target!=job.StaffId&&members[^1].Id==job.StaffId&&members.Any(m=>m.Id==target);
        if(target!=job.StaffId){ClearOffer("Đã chuyển hỗ trợ viên");}
        target=job.StaffId;agentName=job.StaffName;
        if(extend&&view.Media==null&&view.ShareNonce==null){
            Extension=Guid.NewGuid();
            localOffer=new MediaOffer(Extension,target,false,DateTimeOffset.UtcNow.AddSeconds(45));
            shown=Extension;
            MediaCommand?.Invoke(new("media",Id,StaffId:target,OfferId:Extension));
            return;
        }
        var offer=view.Media;
        if(offer==null||offer.StaffId!=(staff?Self:target)&&!(Group&&members.Any(m=>m.Id==offer.StaffId))||offer.Until<=view.Now){
            // A poll started before the click may finish while the send is queued.
            if(shown==default && localOffer!=null && localOffer.Until>DateTimeOffset.UtcNow)return;
            ClearOffer("Yêu cầu đã đóng");return;
        }
        if(offer.Token==shown||offer.Challenge!=null)return;
        if(staff&&Joining&&!offer.GroupInvite&&Group&&Self==target&&!offer.Audio&&view.Now-members[^1].Joined<TimeSpan.FromSeconds(45)){
            Joining=false;shown=offer.Token;
            MediaCommand?.Invoke(new("share",Id,OfferId:offer.Token));
            return;
        }
        if(staff?Self!=offer.StaffId:localOffer?.Token!=offer.Token)return;
        mediaCard?.End();shown=offer.Token;
        var scope=offer.Audio?"màn hình, quyền điều khiển, mic hai chiều và tiếng thiết bị":"màn hình và quyền điều khiển";
        string prompt=staff?"Khách muốn chia sẻ "+scope+". Kết nối ngay?":"Đã mời "+(localOffer?.StaffId==0?"tất cả hỗ trợ viên trong nhóm":agentName)+" nhận chia sẻ "+scope+".";
        mediaCard=new ChatInvitation(Chat,prompt,DateTimeOffset.UtcNow+(offer.Until-view.Now),yes=>{
            if(disposed||shown!=offer.Token||staff&&Self!=offer.StaffId)return;
            if(!yes){localOffer=null;MediaCommand?.Invoke(new("cancel-media",Id,OfferId:offer.Token));}
            else if(staff&&!sharing&&!waitingForScreen)MediaCommand?.Invoke(new("share",Id,OfferId:offer.Token,WithAudio:offer.Audio));
        },outgoing:!staff);
    }
    internal MediaOffer? ConsumeOffer(DeskView view,string nonce){
        var issued=localOffer;
        if(staff||disposed||issued==null||sharing!=(Extension==issued.Token)||issued.Until<=DateTimeOffset.UtcNow||
           view.Media is not {} offer||offer.Until<=view.Now||offer.Challenge!=nonce||offer.Token!=issued.Token||
           issued.StaffId!=0&&offer.StaffId!=target||offer.Audio!=issued.Audio||view.ShareNonce!=nonce)return null;
        if(issued.StaffId==0){
            mediaCard?.End("Đã chấp nhận");mediaCard=null;shown=issued.Token;
            return issued with {StaffId=offer.StaffId};
        }
        ClearOffer("Đã chấp nhận");return issued;
    }
    bool waitingForScreen;

    internal Button ScreenState=>request;

    internal void Park(){
        Calls.SelectAudio(false);
        ReleaseInput?.Invoke();
        if(dock.IsVisible)dock.Hide();
    }
    internal void RestorePanel(){
        if(!large||disposed)return;
        panel.PrivateChat.ClearValue(FrameworkElement.LayoutTransformProperty);
        panel.PrivateChat.ComposerBox.ClearValue(FrameworkElement.HeightProperty);
        panel.RecipientStrip.Visibility=Visibility.Visible;
        panel.MemberButton.Visibility=Visibility.Visible;
        panel.Margin=default;
        large=false;dock.WorkspaceHost.Content=panel;
    }
    internal void Show(){if(large)Enlarge?.Invoke();else {Calls.SelectAudio(true);dock.ExpandChat();}}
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

    readonly Func<string,Task> reactionSender;
    readonly Dictionary<long,ViewModels.ChatLine> tracked=[];
    void Track(long sequence){
        if(sequence<=0)return;
        var line=Chat.Messages.Last();
        tracked[sequence]=line;
        line.SendReaction=choice=>disposed?Task.CompletedTask:reactionSender(ReactionLog.Encode(sequence,choice));
        if(tracked.Count>200)tracked.Remove(tracked.Keys.Min());
    }
    readonly ViewModels.SenderPalette senderColors=new();
    readonly string requester;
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
            int sequence=last>0?last-lines.Length+i+1:0;
            if(ReactionLog.Apply(line,tracked,staff,Self))continue;

            bool mine=staff?line.Staff&&(line.SenderId==0||line.SenderId==Self):!line.Staff;
            Chat.AppendText(mine,line.Text,sequence,null,!initial,line.At,!mine && line.Staff?line.SenderId.ToString():"");
            Track(sequence);
        }
        if(Group){
            if(tracked.TryGetValue(1,out var subject)){
                subject.SenderColor=senderColors.ForSupport(false,0,requester);
                subject.ArchiveSender=requester;
            }
            for(int i=0;i<lines.Length;i++){
                if(!tracked.TryGetValue(last-lines.Length+i+1,out var bubble))continue;
                var line=lines[i];
                bubble.SenderColor=senderColors.ForSupport(line.Staff,line.SenderId,line.Sender);
                bubble.ArchiveSender=line.Sender;
            }
        }
        lastSequence=last;
        Chat.SupportReceipt(peerReadThrough);
        previous=lines;
        initial=false;
    }

    internal void ShowReview(FrameworkElement card,Action close){
        reviewing=true;Enlarge=null;Transfer=null;StopScreen=null;ReleaseInput=null;MediaCommand=null;
        invite?.End();ClearOffer("Đã kết thúc");Calls.Dispose();
        panel.ContextMenu=null;
        panel.RecipientStrip.Visibility=Visibility.Collapsed;
        panel.MemberButton.Visibility=Visibility.Collapsed;
        panel.PrivateChat.ComposerBox.Visibility=Visibility.Collapsed;
        panel.PrivateChat.Archive=true;
        panel.IsEnabled=false;
        dock.ExpandSupport.Visibility=Visibility.Collapsed;
        dock.SupportActions.Content=card;
        dock.SupportActions.Visibility=Visibility.Visible;
        dock.CloseDockButton.Click+=(_,_)=>close();
        dock.ExpandChat();
        dock.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
            var lines=panel.PrivateChat.Lines;
            if(!disposed && lines.Items.Count>0)lines.ScrollIntoView(lines.Items[^1]);
        }));
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;invite?.End();StopScreen=null;
        ClearOffer("Đã kết thúc");if(!reviewing)Calls.Dispose();MediaCommand=null;
        ReleaseInput=null;
        dock.CloseFromEngine();
        workspace.Dispose();
        Chat.Files=null;
        Chat.SetReady(false);
    }
}