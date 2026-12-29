using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
namespace ThreeTView.Desktop.ViewModels;

public sealed record GroupFileMessage(ChatRecipient Peer,PrivateFileMessage Batch);

public sealed class ChatRecipient:Observable {
    public object Key {get;}
    public object? InlineStatus {get;internal set;}
    public ChatViewModel Chat {get;}
    private string name;
    internal Action<int>? RequestDisconnect {get;set;}
    internal string[] SupportNames {get;set;}=[];
    public string Name {get=>SupportNames.Length>0?"Nhóm hỗ trợ · "+(SupportNames.Length+1):!IsAll&&Chat.PeerComputerName.Length>0?Chat.PeerComputerName:name;set=>Set(ref name,value);}
    public bool GroupHeader=>IsAll||SupportNames.Length>0;
    public bool IsAll {get;}
    internal bool Incoming {get;set;}
    internal bool[] Sharing=>Chat.MediaIntent;
    internal SenderPalette Palette {get;}=new();
    internal string MemberKey {get;}=Guid.NewGuid().ToString("N");
    internal ObservableCollection<BroadcastMessage> Timeline {get;}=[];
    internal ObservableCollection<object> Conversation {get;}=[];
    internal string RoomDraft {get;set;}="";
    public string State=>IsAll||Chat.Ready?"":"Chưa sẵn sàng";
    private string memberNames="";
    public string MemberNames {get=>memberNames;internal set=>Set(ref memberNames,value);}
    private int groupUnread;
    public int Unread=>IsAll?groupUnread:Chat.BadgeCount;
    public string Badge=>Unread>9?"9+":Unread.ToString();
    internal void SetGroupUnread(int count){groupUnread=Math.Min(count,200);Changed(nameof(Unread));Changed(nameof(Badge));}
    public object? Calls {get;internal set;}
    public bool HasCalls=>Calls!=null;
    public ICommand? Stop {get;}
    public string StopLabel {get;}
    public ChatRecipient(object key,string name,ChatViewModel chat,ICommand? stop=null,string stopLabel="Ngắt phiên",bool all=false){Key=key;this.name=name;Chat=chat;Stop=stop;StopLabel=stopLabel;IsAll=all;}
    internal void SetSupportNames(string[] names){
        if(SupportNames.SequenceEqual(names))return;
        SupportNames=names;MemberNames=Name+"  |  "+string.Join("  |  ",names.Prepend("Bạn"));Changed(nameof(GroupHeader));Changed(nameof(Name));Changed(nameof(SupportNames));
    }
    internal void Refresh(){Chat.RemoteName=Name;Changed(nameof(Name));Changed(nameof(State));Changed(nameof(Unread));Changed(nameof(Badge));}
}
public sealed class BroadcastDelivery(string name,ChatSendAttempt attempt) {
    public string Name {get;}=name;
    public ChatSendAttempt Attempt {get;}=attempt;
}
public sealed class BroadcastMessage:ChatLine {
    public BroadcastMessage(string text,string? sender=null):base(sender??Environment.MachineName+" (bạn)",text,sender==null){ArchiveSender=sender??"";}
    internal string ReactionKey="";
    public bool Local=>IsLocal;
    public ObservableCollection<BroadcastDelivery> Deliveries {get;}=[];
}
// UI-only routing. Every target retains its existing authorized ChatViewModel.
// Choosing a chat never selects a video tab or grants any input/file permission.
public sealed class ChatWorkspaceViewModel:Observable,IDisposable {
    public const int MaximumBroadcastHistory=50;
    private readonly Dictionary<object,(ChatRecipient Item,PropertyChangedEventHandler Changed,Action<string,string> Group)> live=new();
    private ChatRecipient? selected;
    private string status="";
    private readonly ChatRecipient all;
    public ObservableCollection<ChatRecipient> Recipients {get;}=[];
    private readonly Dictionary<ChatRecipient,ChatRecipient> remoteRooms=new();
    private ChatRecipient ActiveRoom=>Selected?.IsAll==true?Selected:all;
    public ObservableCollection<BroadcastMessage> Broadcasts=>ActiveRoom.Timeline;
    public ObservableCollection<object> RoomConversation=>ActiveRoom.Conversation;
    public bool HasGroup=>Recipients.Any(r=>r.IsAll);
    private IEnumerable<ChatRecipient> RoomPeers=>live.Values.Select(entry=>entry.Item).Where(item=>item.Chat.HasRoomConversation);
    private IEnumerable<ChatRecipient> Participants(ChatRecipient room)=>room==all
        ?RoomPeers.Where(item=>item.Incoming)
        :RoomPeers.Where(item=>remoteRooms.GetValueOrDefault(item)==room);
    internal ChatRecipient[] MembersFor(ChatRecipient room) =>
        !Recipients.Contains(room)?[]:room.IsAll?Participants(room).ToArray():[room];
    private ChatRecipient? RoomFor(ChatRecipient item)=>!item.Incoming?remoteRooms.GetValueOrDefault(item):item.Chat.HasRoomConversation&&Recipients.Contains(all)?all:null;
    private ChatRecipient[] members=[];
    public IReadOnlyList<ChatRecipient> Members=>members;
    private void RefreshMembers(){
        var current=Participants(ActiveRoom).ToArray();
        if(members.SequenceEqual(current))return;
        members=current;Changed(nameof(Members));
    }
    public string Title=>UiLanguage.Count("3TViewer ({0} máy)",live.Values.Count(value=>value.Item.Chat.Ready));
    public string BadgeLabel=>BadgeCount>9?"9+":BadgeCount.ToString();
    public int BadgeCount=>live.Values.Sum(value=>value.Item.Chat.BadgeCount);
    public ChatRecipient All=>all;
    public ChatRecipient? Selected {get=>selected;set{if(value is not null&&!Recipients.Contains(value))return;if(selected==value)return;
        (selected?.Calls as LocalMedia)?.SelectAudio(false);
        if(Set(ref selected,value)){
            (selected?.Calls as LocalMedia)?.SelectAudio(true);
            Changed(nameof(RoomConversation));Changed(nameof(Draft));Changed(nameof(Broadcasts));RefreshMembers();Changed(nameof(SelectedChat));Changed(nameof(IsAll));Changed(nameof(Stop));Changed(nameof(StopLabel));SendAll.Refresh();}}}
    public ChatViewModel? SelectedChat=>Selected?.IsAll==false?Selected.Chat:null;
    public bool IsAll=>Selected?.IsAll==true;
    public ICommand? Stop=>Selected?.Stop;
    public string StopLabel=>Selected?.StopLabel??"Ngắt phiên";
    public string Draft {get=>ActiveRoom.RoomDraft;set{if(ActiveRoom.RoomDraft==value)return;ActiveRoom.RoomDraft=value;Changed(nameof(Draft));SendAll.Refresh();}}
    public string Status {get=>status;private set=>Set(ref status,value);}
    public AsyncCommand SendAll {get;}
    public AsyncCommand SendLike {get;}
    private ChatRecipient CreateRoom(string name){
        ChatRecipient room=null!;
        var stop=new ActionCommand(()=>{
            var members=Participants(room).ToArray();
            foreach(var member in members){
                if(live.TryGetValue(member.Key,out var current) && current.Item==member && member.Stop?.CanExecute(null)==true)
                    member.Stop.Execute(null);
            }
        });
        room=new ChatRecipient(new object(),name,new(_=>Task.CompletedTask),stop,"Ngắt tất cả phiên trong nhóm trên máy này",all:true);
#if !SUPPORT_SDK
        room.Calls=new LocalMedia();
#endif
        return room;
    }
    public ChatWorkspaceViewModel(){
        all=CreateRoom("Nhóm chat");
        SendAll=new(SendAllAsync,_=>Status="Không hoàn tất yêu cầu gửi.",()=>IsAll&&ChatViewModel.ValidText(Draft)&&live.Values.Any(value=>value.Item.Chat.GroupReady));
        SendLike=new(()=>SendRoomTextAsync(ChatViewModel.LikeText),_=>Status="Không hoàn tất yêu cầu gửi.",
            ()=>IsAll&&Draft==""&&Participants(ActiveRoom).Any(item=>item.Chat.GroupReady));
        SendAll.CanExecuteChanged+=(_,_)=>SendLike.Refresh();
    }
    internal Func<bool>? ViewingRoom {get;set;}
    public void Upsert(object key,string name,ChatViewModel chat,ICommand? stop=null,string stopLabel="Ngắt phiên",bool incoming=false){
        if(live.TryGetValue(key,out var old)){old.Item.Name=name;old.Item.Refresh();return;}
        chat.RemoteName=name;
        var item=new ChatRecipient(key,name,chat,stop,stopLabel){Incoming=incoming};
        PropertyChangedEventHandler changed=(_,_)=>{item.Refresh();Refresh();};
        if(incoming)chat.DisconnectPeer=(slot,name)=>{
            if(RoomFor(item)!=all||!Participants(all).Contains(item))return;
            var target=Participants(all).Where(p=>p!=item).ElementAtOrDefault(slot);
            if(target==null)return;
            var expected=target.Chat.PeerComputerName.Length>0?target.Chat.PeerComputerName:"Máy-đối-tác";
            if(name==expected&&target.Stop?.CanExecute(null)==true)target.Stop.Execute(null);
        };
        void ReceiveGroup(string author,string text){
            if(RoomFor(item) is not {} room)return;
            if(text.StartsWith("⟦3TVG1:",StringComparison.Ordinal)&&text.EndsWith('⟧')){
                var parts=text[7..^1].Split(':');
                if(parts.Length==2&&int.TryParse(parts[1],out int face)&&face is >=0 and <=6){
                    var matches=room.Timeline.Where(m=>m.ReactionKey==parts[0]).Take(2).ToArray();
                    if(matches.Length==1)matches[0].React(StringComparer.Ordinal.GetHashCode(author),author,face,false);
                    return;
                }
            }
            if(room!=Selected || ViewingRoom?.Invoke()!=true)chat.RecordGroupAlert(author,text);
            // Direct peers have a connection identity even if two computers use the same name.
            var key=item.Incoming || author==item.Chat.RemoteName?item.MemberKey:"relay:"+author;
            Append(room,new(text,author){SenderColor=room.Palette.For(key)});
        }
        if(incoming)chat.RoomMessage=(local,text)=>{
            if(RoomFor(item)!=all)return;
            var author=Services.PeerDisplayName.Valid(item.Name)?item.Name:"Thành-viên";
            foreach(var peer in Participants(all).Where(p=>p!=item).ToArray())
                _=peer.Chat.CopyRoomMessageAsync(text,author);
        };
#if !SUPPORT_SDK
        item.Calls=new LocalMedia();
        chat.Tools.MediaReceived=packet=>ForwardMedia(item,packet);
#endif
        live.Add(key,(item,changed,ReceiveGroup));chat.PropertyChanged+=changed;chat.GroupReceived+=ReceiveGroup;
        Refresh();
    }
    public void Remove(object key){
        if(!live.Remove(key,out var entry))return;
        entry.Item.Chat.DisconnectPeer=null;entry.Item.Chat.RoomMessage=null;
#if !SUPPORT_SDK
        entry.Item.Chat.Tools.MediaReceived=null;
        (entry.Item.Calls as LocalMedia)?.Dispose();
        entry.Item.Chat.DetachMediaIntent();
#endif
        entry.Item.Chat.InGroup=false;entry.Item.Chat.SnapshotGroup=null;entry.Item.Chat.PropertyChanged-=entry.Changed;entry.Item.Chat.GroupReceived-=entry.Group;entry.Item.Chat.ClearGroupAlerts();
        if(remoteRooms.Remove(entry.Item,out var room))RemoveRoom(room);
        Recipients.Remove(entry.Item);
        if(live.Count==0){Recipients.Remove(all);all.SetGroupUnread(0);Broadcasts.Clear();all.Conversation.Clear();Draft="";}
        if(Selected==null || ReferenceEquals(Selected,entry.Item))Selected=Recipients.FirstOrDefault(item=>!item.IsAll)??Recipients.FirstOrDefault();
        Refresh();
    }
    internal void MarkRoomViewed(ChatRecipient room){
        if(room!=Selected || !room.IsAll)return;
        foreach(var member in Participants(room).ToArray())member.Chat.ClearGroupAlerts();
    }
    public void Select(object key){if(live.TryGetValue(key,out var entry))Selected=RoomFor(entry.Item)??entry.Item;}
    private void Append(ChatRecipient room,BroadcastMessage message){
        foreach(var peer in Participants(room))peer.Chat.Files?.BreakFileRun(true);
        while(room.Timeline.Count>=MaximumBroadcastHistory){room.Conversation.Remove(room.Timeline[0]);room.Timeline.RemoveAt(0); }
        room.Timeline.FirstOrDefault()?.ClearDivider();
        message.MarkLatest(room.Timeline);
        message.Follow(room.Timeline.LastOrDefault());
        var occurrence=room.Timeline.Count(m=>m.Text==message.Text);
        message.ReactionKey=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(message.Text))).Substring(0,24)+"-"+occurrence;
        message.SendReaction=async face=>{
            if(Selected!=room||!room.Timeline.Contains(message))return;
            var targets=Participants(room).Where(p=>p.Chat.GroupReady).ToArray();
            if(targets.Length==0)return;
            var packet=$"⟦3TVG1:{message.ReactionKey}:{face}⟧";
            await Task.WhenAll(targets.Select(p=>p.Chat.CopyRoomMessageAsync(packet,"")));
            message.React(1,"Bạn",face,true);
        };
        room.Timeline.Add(message);room.Conversation.Add(message);
    }
    private void RemoveRoom(ChatRecipient room){
#if !SUPPORT_SDK
        (room.Calls as LocalMedia)?.Bind([]);
#endif
        if(Selected==room)Selected=Recipients.FirstOrDefault(item=>!item.IsAll);
        Recipients.Remove(room);room.RoomDraft="";room.Timeline.Clear();room.Palette.Clear();room.Conversation.Clear();room.SetGroupUnread(0);
    }
    private void Refresh(){
        var previous=Selected;
        var controllers=RoomPeers.Where(r=>r.Incoming).ToArray();
        bool continuing=Recipients.Contains(all);
        if(controllers.Length>=2){if(!continuing)Recipients.Insert(0,all);}
        else if(Recipients.Contains(all))RemoveRoom(all);
        var first=controllers.Length==0?DateTimeOffset.UtcNow:controllers.Min(p=>p.Chat.StartedAt);
        if(continuing&&all.Chat.StartedAt<first)first=all.Chat.StartedAt;
        foreach(var peer in controllers)
            peer.Chat.AdvertiseMembers(controllers.Where(other=>other!=peer).Select(other=>other.Chat.PeerComputerName.Length>0?other.Chat.PeerComputerName:"Máy-đối-tác"),first);
        foreach(var entry in live.Values.Where(entry=>!entry.Item.Incoming)){
            var peer=entry.Item;
            if(peer.Chat.HasRoomConversation && peer.Chat.OtherMembers.Count>0){
                if(!remoteRooms.TryGetValue(peer,out var room)){
                    room=CreateRoom("");
                    remoteRooms.Add(peer,room);Recipients.Insert(0,room);
                }
                room.Name="Nhóm chat · "+peer.Name;
            }else if(remoteRooms.Remove(peer,out var oldRoom))RemoveRoom(oldRoom);
        }
        foreach(var entry in live.Values){
            var item=entry.Item;
            item.Chat.InGroup=RoomFor(item)!=null;
            if(item.Chat.InGroup)Recipients.Remove(item);
            else {if(!Recipients.Contains(item))Recipients.Add(item);item.Chat.ClearGroupAlerts();}
        }
        foreach(var room in Recipients.Where(r=>r.IsAll)){
            var membersWithFiles=Participants(room).Where(member=>member.Chat.Files!=null).ToArray();
            foreach(var old in room.Conversation.OfType<GroupFileMessage>().ToArray())
                if(!membersWithFiles.Contains(old.Peer) || !old.Peer.Chat.Files!.Bubbles.Contains(old.Batch))
                    room.Conversation.Remove(old);
            foreach(var peer in membersWithFiles)
                foreach(var batch in peer.Chat.Files!.Bubbles.Where(batch=>batch.InGroup)){
                    var entry=new GroupFileMessage(peer,batch);
                    if(!room.Conversation.Contains(entry))room.Conversation.Add(entry);
                }
            var peers=Participants(room).ToArray();
            foreach(var peer in peers){
                room.Palette.For(peer.MemberKey);
                if(!peer.Incoming)foreach(var name in peer.Chat.OtherMembers)room.Palette.For("relay:"+name);
            }
            if(peers.Length>0)room.Chat.StartedAt=room==all?first:peers[0].Chat.GroupStart??peers[0].Chat.StartedAt;
            var names=peers.SelectMany(member=>member.Incoming?new[]{member.Name}.AsEnumerable():member.Chat.OtherMembers.Prepend(member.Name));
            room.SetGroupUnread(Participants(room).Sum(member=>member.Chat.GroupUnread));
            room.MemberNames=string.Join("  |  ",names.Prepend(Environment.MachineName).Distinct(StringComparer.OrdinalIgnoreCase));
        }
#if !SUPPORT_SDK
        foreach(var peer in live.Values.Select(e=>e.Item))
            ((LocalMedia)peer.Calls!).Bind(peer.Chat.InGroup?[]:[peer]);
        foreach(var room in Recipients.Where(r=>r.IsAll))
            ((LocalMedia)room.Calls!).Bind(Participants(room).ToArray());
#endif
        if(previous is {IsAll:false} && RoomFor(previous) is {} replacement)Selected=replacement;
        else if(Selected==null || !Recipients.Contains(Selected))Selected=Recipients.FirstOrDefault();
        RefreshMembers();Changed(nameof(HasGroup));Changed(nameof(Title));Changed(nameof(BadgeCount));Changed(nameof(BadgeLabel));SendAll.Refresh();
    }
    internal (ChatRecipient Peer,FileTransferViewModel Files,long Generation)[] FileRecipients()=>
        IsAll?Members.Where(r=>r.Chat.GroupReady && r.Chat.Files?.CanSend==true).Select(r=>(r,r.Chat.Files!,r.Chat.Files!.Generation)).ToArray():[];
    internal async Task OfferGroupFiles(ChatRecipient room,(ChatRecipient Peer,FileTransferViewModel Files,long Generation)[] targets,IReadOnlyList<string> paths){
        foreach(var target in targets)
            foreach(var path in paths){
                if(!Recipients.Contains(room) || !Participants(room).Contains(target.Peer) || target.Peer.Chat.Files!=target.Files ||
                   !target.Files.Ready || target.Generation!=target.Files.Generation)break;
                await target.Files.OfferAsync(path,inGroup:true);
            }
    }
    public Task SendAllAsync()=>SendRoomTextAsync(Draft);
    private async Task SendRoomTextAsync(string text){
        if(!IsAll||!ChatViewModel.ValidText(text))return;
        // Capture target AND generation before the first await. A replacement
        // session can never inherit an old broadcast, even if it reuses a slot.
        var room=ActiveRoom;
        var targets=Participants(room).Where(item=>item.Chat.GroupReady).Select(item=>(item,item.Chat.Generation)).ToArray();
        if(targets.Length==0){Status="Không có kênh chat sẵn sàng.";return;}
        var message=new BroadcastMessage(text);Append(room,message);
        Draft="";
        foreach(var (item,generation) in targets){
            var attempt=new ChatSendAttempt();
            if(Recipients.Contains(room) && Participants(room).Contains(item))
                attempt=await item.Chat.SendGroupAsync(text,generation);
            else attempt.Fail();
            message.Deliveries.Add(new(item.Name,attempt));
        }
        Status="";
    }
#if !SUPPORT_SDK
    void ForwardMedia(ChatRecipient sender,string packet){
        var destination=RoomFor(sender)??sender;
        if(destination.Calls is LocalMedia media)media.Receive(sender,packet,destination==all,destination==all?Participants(all).ToArray():null);
    }
#endif
    public void Dispose(){
#if !SUPPORT_SDK
        foreach(var peer in Recipients.Concat(live.Values.Select(e=>e.Item)).Distinct()){
            (peer.Calls as LocalMedia)?.Dispose();peer.Chat.Tools.MediaReceived=null;
        }
#endif
        foreach(var entry in live.Values){entry.Item.Chat.DisconnectPeer=null;entry.Item.Chat.RoomMessage=null;entry.Item.Chat.InGroup=false;entry.Item.Chat.SnapshotGroup=null;entry.Item.Chat.PropertyChanged-=entry.Changed;entry.Item.Chat.GroupReceived-=entry.Group;entry.Item.Chat.ClearGroupAlerts();}live.Clear();members=[];Recipients.Clear();Broadcasts.Clear();selected=null;all.Conversation.Clear();all.RoomDraft="";remoteRooms.Clear();}
}