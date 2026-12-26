using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
public partial class ChatWorkspacePanel:UserControl {
    private ChatWorkspaceViewModel? subscribed;private ScrollViewer? scroll;private bool followTail=true,scrolling;
    public ChatWorkspacePanel(){
        PreviewGotKeyboardFocus+=(_,args)=>{
            if(args.NewFocus is System.Windows.Controls.Primitives.ButtonBase button)button.FocusVisualStyle=null;
        };
        InitializeComponent();
        BroadcastHistory.Resources[new DataTemplateKey(typeof(BroadcastMessage))]=PrivateChat.Resources[new DataTemplateKey(typeof(ChatLine))];
        memberDelay.Tick+=(_,_)=>HideMembers();
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)HideMembers();};
        PreviewMouseDown+=(_,_)=>{
            if(!MemberCard.IsMouseOver && memberAnchor?.IsMouseOver!=true)HideMembers();
        };
        PreviewKeyDown+=(_,e)=>{
            if(DataContext is ChatWorkspaceViewModel {Selected.IsAll:true} && e.OriginalSource is TextBox && DirectFiles.Paste(e) is {} paths){
                _=OfferGroupSelection(paths);return;
            }
            if(e.Key==Key.Escape && MemberCard.IsVisible){HideMembers();e.Handled=true;}
        };
        Loaded+=(_,_)=>Subscribe();Unloaded+=(_,_)=>Unsubscribe();DataContextChanged+=(_,_)=>{if(IsLoaded)Subscribe();};}
    private void OpenGroupFileFolder(object sender,RoutedEventArgs e){
        if(sender is TransferBubble{DataContext:TransferCard {InGroup:true,Done:true} card} && DataContext is ChatWorkspaceViewModel workspace &&
           workspace.IsAll && workspace.Members.Any(member=>member.Chat.Files?.Transfers.Contains(card)==true))
            ChatPanel.ShowFileInFolder(card.Path);
    }
    private void ReceiveGroupFile(object sender,RoutedEventArgs e){
        if(sender is not TransferBubble{DataContext:TransferCard card} || DataContext is not ChatWorkspaceViewModel workspace || !card.InGroup)return;
        var room=workspace.Selected;
        var peer=workspace.Members.FirstOrDefault(member=>member.Chat.Files?.Transfers.Contains(card)==true);
        if(peer?.Chat.Files is {} files)
            ChatPanel.ConfirmReceipt(Window.GetWindow(this),files,card,()=>workspace.Selected==room && workspace.Members.Contains(peer));
    }
    private async void AttachGroupFile(object sender,RoutedEventArgs e)=>await OfferGroupSelection(null);
    private async Task OfferGroupSelection(string[]? paths){
        if(DataContext is not ChatWorkspaceViewModel workspace || workspace.Selected is not {IsAll:true} room)return;
        var owner=Window.GetWindow(this);
        var targets=workspace.FileRecipients();
        if(targets.Length==0){ViewerDialog.Show(owner,UiLanguage.Text("Chưa có kênh truyền tệp sẵn sàng."));return;}
        var picker=new Microsoft.Win32.OpenFileDialog{Multiselect=true,CheckFileExists=true,Title=UiLanguage.Text("Chọn tệp gửi trong nhóm")};
        if(paths is null){
            if(picker.ShowDialog(owner)!=true)return;
            paths=picker.FileNames;
        }
        var names=targets.Select(target=>target.Peer.Name).ToArray();
        var confirmed=ChatPanel.ConfirmFiles(owner,paths,names);
        if(confirmed.Paths.Length>0 && ReferenceEquals(workspace.Selected,room) && ReferenceEquals(DataContext,workspace)){
            // Resolve indices against the original snapshot only, even if names repeat or peers leave.
            var recipients=confirmed.Indices.Select(index=>targets[index]).ToArray();
            try{await workspace.OfferGroupFiles(room,recipients,confirmed.Paths);}
            catch(Exception error) when(error is System.IO.IOException or UnauthorizedAccessException){ViewerDialog.Show(owner,UiLanguage.Text("Không đọc được tệp. Hãy kiểm tra lại tệp đã chọn."));}
        }
    }
    private sealed record MemberRow(string Name,ChatRecipient? Peer,int Slot=-1);
    private readonly DispatcherTimer memberDelay=new(){Interval=TimeSpan.FromMilliseconds(360)};
    private Button? memberAnchor;
    private bool memberPinned;
    internal void AttachMemberButton(Button button){
        button.MouseEnter+=HoverMembers;
        button.MouseLeave+=LeaveMembers;
        button.Click+=ShowMembers;
        button.Unloaded+=(_,_)=>{if(memberAnchor==button)HideMembers();};
    }
    private void HoverMembers(object sender,MouseEventArgs e)=>DisplayMembers((Button)sender,false);
    private void ShowMembers(object sender,RoutedEventArgs e)=>DisplayMembers((Button)sender,true);
    private void EnterCard(object sender,MouseEventArgs e)=>memberDelay.Stop();
    private void LeaveMembers(object sender,MouseEventArgs e){
        if(!memberPinned && MemberCard.IsVisible)memberDelay.Start();
    }
    private void HideMembers(){
        memberDelay.Stop();
        memberAnchor=null;
        memberPinned=false;
        MemberCard.Visibility=Visibility.Collapsed;
        MemberCard.Tag=null;
        MemberCard.Content=null;
    }
    private void DisplayMembers(Button anchor,bool click){
        if(DataContext is not ChatWorkspaceViewModel workspace)return;
        var room=anchor==MemberButton?workspace.Selected:anchor.DataContext as ChatRecipient;
        if(room==null || !workspace.Recipients.Contains(room))return;
        memberDelay.Stop();
        if(memberPinned && anchor==memberAnchor && room==MemberCard.Tag){
            if(click)HideMembers();
            return;
        }
        memberAnchor=anchor;
        memberPinned=click;
        MemberCard.HorizontalAlignment=anchor==MemberButton||MemberButton.Visibility==Visibility.Collapsed?HorizontalAlignment.Right:HorizontalAlignment.Left;
        MemberCard.Tag=room;
        RefreshCard(workspace,room);
        MemberCard.Visibility=Visibility.Visible;
    }
    private void RefreshCard(ChatWorkspaceViewModel workspace,ChatRecipient room){
        var peers=workspace.MembersFor(room);
        var rows=new List<MemberRow>{new(Environment.MachineName+UiLanguage.Text(" (bạn)"),null)};
        foreach(var peer in peers){
            if(peer.SupportNames.Length>0){
                for(int i=0;i<peer.SupportNames.Length;i++)rows.Add(new(peer.SupportNames[i],peer,i));
            }else rows.Add(new(peer.Name,peer.Stop is null?null:peer));
        }
        foreach(var peer in peers.Where(peer=>room.IsAll&&!peer.Incoming))
            for(int i=0;i<peer.Chat.OtherMembers.Count;i++)rows.Add(new(peer.Chat.OtherMembers[i],peer,i));
        if(MemberCard.Content is not List<MemberRow> old || !old.SequenceEqual(rows))MemberCard.Content=rows;
    }
    private void WorkspaceChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
        if(MemberCard.Tag is not ChatRecipient room || subscribed is null)return;
        if(e.PropertyName==nameof(ChatWorkspaceViewModel.Selected) || !subscribed.Recipients.Contains(room)){
            HideMembers();
            return;
        }
        if(e.PropertyName is nameof(ChatWorkspaceViewModel.HasGroup) or nameof(ChatWorkspaceViewModel.Members))
            RefreshCard(subscribed,room);
    }
    private void DisconnectMember(object sender,RoutedEventArgs e){
        if(sender is not Button{DataContext:MemberRow {Peer:{} peer} member} ||
           DataContext is not ChatWorkspaceViewModel workspace || MemberCard.Tag is not ChatRecipient room ||
           !workspace.MembersFor(room).Contains(peer))return;
        HideMembers();
        if(member.Slot>=0){
            if(peer.SupportNames.Length>0){
                if(peer.SupportNames.ElementAtOrDefault(member.Slot)==member.Name)peer.RequestDisconnect?.Invoke(member.Slot);
            }else if(room.IsAll&&!peer.Incoming&&peer.Chat.OtherMembers.ElementAtOrDefault(member.Slot)==member.Name)
                _=peer.Chat.DisconnectPeerAsync(member.Slot,member.Name);
            return;
        }
        if(peer.Stop?.CanExecute(null)==true)peer.Stop.Execute(null);
    }
    private void Subscribe(){Unsubscribe();subscribed=DataContext as ChatWorkspaceViewModel;if(subscribed is not null){subscribed.PropertyChanged+=WorkspaceChanged;subscribed.ViewingRoom=IsReadingRoom;}((INotifyCollectionChanged)BroadcastHistory.Items).CollectionChanged+=Appended;BroadcastHistory.ApplyTemplate();scroll=FindScroll(BroadcastHistory);if(scroll is not null)scroll.ScrollChanged+=Scrolled;}
    private void Unsubscribe(){HideMembers();if(subscribed is not null){subscribed.PropertyChanged-=WorkspaceChanged;if(subscribed.ViewingRoom==IsReadingRoom)subscribed.ViewingRoom=null;}((INotifyCollectionChanged)BroadcastHistory.Items).CollectionChanged-=Appended;subscribed=null;if(scroll is not null)scroll.ScrollChanged-=Scrolled;scroll=null;}
    private static ScrollViewer? FindScroll(DependencyObject root){if(root is ScrollViewer found)return found;for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);++i){var result=FindScroll(VisualTreeHelper.GetChild(root,i));if(result is not null)return result;}return null;}
    private void Appended(object? sender,NotifyCollectionChangedEventArgs e){if(e.NewItems is not null || e.Action==NotifyCollectionChangedAction.Reset){followTail=true;ScrollToTail();}}
    private void Scrolled(object sender,ScrollChangedEventArgs e){if(scrolling)return;if(e.ExtentHeightChange==0&&e.ViewportHeightChange==0)followTail=(scroll?.ScrollableHeight??0)-(scroll?.VerticalOffset??0)<=2;else if(followTail)ScrollToTail();if(followTail)MarkViewed();}
    private void ScrollToTail(){if(scrolling||!BroadcastHistory.IsVisible)return;scrolling=true;Dispatcher.BeginInvoke(new Action(()=>{try{if(subscribed is null||!followTail)return;if(BroadcastHistory.Items.Count>0)BroadcastHistory.ScrollIntoView(BroadcastHistory.Items[BroadcastHistory.Items.Count-1]);BroadcastHistory.UpdateLayout();scroll?.ScrollToEnd();MarkViewed();}finally{scrolling=false;}}),DispatcherPriority.ContextIdle);}
    private bool IsReadingRoom()=>BroadcastHistory.IsVisible && Window.GetWindow(this)?.IsActive==true && followTail;
    public void MarkViewed(){
        if(subscribed?.Selected is {IsAll:true} room){
            if(IsReadingRoom())
                subscribed.MarkRoomViewed(room);
        }else PrivateChat.MarkViewed();
    }
    public void FocusDraft(){if(DataContext is ChatWorkspaceViewModel{IsAll:true})BroadcastEditor.Focus();else PrivateChat.FocusDraft();}
    private void DraftKeyDown(object sender,KeyEventArgs e){if(e.Key!=Key.Enter||DataContext is not ChatWorkspaceViewModel model)return;if(model.SendAll.CanExecute(null))model.SendAll.Execute(null);e.Handled=true;}
}
