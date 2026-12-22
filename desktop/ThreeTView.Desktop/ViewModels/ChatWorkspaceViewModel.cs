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
    public string Name {get=>!IsAll&&Chat.PeerComputerName.Length>0?Chat.PeerComputerName:name;set=>Set(ref name,value);}
    public bool IsAll {get;}
    internal bool Incoming {get;set;}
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
    public ICommand? CustomerAudio {get;internal set;}
    public bool CanAskAudio=>CustomerAudio!=null;
    public ICommand? Stop {get;}
    public string StopLabel {get;}
    public ChatRecipient(object key,string name,ChatViewModel chat,ICommand? stop=null,string stopLabel="Ngắt phiên",bool all=false){Key=key;this.name=name;Chat=chat;Stop=stop;StopLabel=stopLabel;IsAll=all;}
    internal void Refresh(){Chat.RemoteName=Name;Changed(nameof(Name));Changed(nameof(State));Changed(nameof(Unread));Changed(nameof(Badge));}
}
public sealed class BroadcastDelivery(string name,ChatSendAttempt attempt) {
    public string Name {get;}=name;
    public ChatSendAttempt Attempt {get;}=attempt;
}
public sealed class BroadcastMessage(string text,string? sender=null) {
    public bool Local {get;}=sender==null;
    public string Sender {get;}=sender??Environment.MachineName+" (bạn)";
    public string Text {get;}=text;
    public string Time {get;}=DateTime.Now.ToString("HH:mm");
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
    private readonly Dictionary<ChatRecipient,ChatRecipient> incomingRooms=new();
    private ChatRecipient ActiveRoom=>Selected?.IsAll==true?Selected:all;
    public ObservableCollection<BroadcastMessage> Broadcasts=>ActiveRoom.Timeline;
    public ObservableCollection<object> RoomConversation=>ActiveRoom.Conversation;
    public bool HasGroup=>Recipients.Any(r=>r.IsAll);
    private IEnumerable<ChatRecipient> RoomPeers=>live.Values.Select(entry=>entry.Item).Where(item=>item.Chat.HasRoomConversation);
    private IEnumerable<ChatRecipient> Participants(ChatRecipient room)=>room==all
        ?RoomPeers.Where(item=>!item.Incoming)
        :RoomPeers.Where(item=>incomingRooms.GetValueOrDefault(item)==room);
    internal ChatRecipient[] MembersFor(ChatRecipient room) =>
        room.IsAll && Recipients.Contains(room) ? Participants(room).ToArray() : [];
    private ChatRecipient? RoomFor(ChatRecipient item)=>item.Incoming?incomingRooms.GetValueOrDefault(item):item.Chat.HasRoomConversation&&Recipients.Contains(all)?all:null;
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
    public ChatRecipient? Selected {get=>selected;set{if(value is not null&&!Recipients.Contains(value))return;if(Set(ref selected,value)){Changed(nameof(RoomConversation));Changed(nameof(Draft));Changed(nameof(Broadcasts));RefreshMembers();Changed(nameof(SelectedChat));Changed(nameof(IsAll));Changed(nameof(Stop));Changed(nameof(StopLabel));SendAll.Refresh();}}}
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
        void ReceiveGroup(string author,string text){
            if(RoomFor(item) is not {} room)return;
            if(room!=Selected || ViewingRoom?.Invoke()!=true)chat.RecordGroupAlert(author,text);
            Append(room,new(text,author));
        }
        live.Add(key,(item,changed,ReceiveGroup));chat.PropertyChanged+=changed;chat.GroupReceived+=ReceiveGroup;
        Refresh();
    }
    public void Remove(object key){
        if(!live.Remove(key,out var entry))return;
        entry.Item.Chat.InGroup=false;entry.Item.Chat.SnapshotGroup=null;entry.Item.Chat.PropertyChanged-=entry.Changed;entry.Item.Chat.GroupReceived-=entry.Group;entry.Item.Chat.ClearGroupAlerts();
        if(incomingRooms.Remove(entry.Item,out var room))RemoveRoom(room);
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
        room.Timeline.Add(message);room.Conversation.Add(message);
    }
    private void RemoveRoom(ChatRecipient room){
        if(Selected==room)Selected=Recipients.FirstOrDefault(item=>!item.IsAll);
        Recipients.Remove(room);room.RoomDraft="";room.Timeline.Clear();room.Conversation.Clear();room.SetGroupUnread(0);
    }
    private void Refresh(){
        var previous=Selected;
        var outgoing=RoomPeers.Where(r=>!r.Incoming).ToArray();
        if(outgoing.Length>=2){if(!Recipients.Contains(all))Recipients.Insert(0,all);}
        else if(Recipients.Contains(all))RemoveRoom(all);
        foreach(var peer in outgoing)
            peer.Chat.AdvertiseMembers(outgoing.Where(other=>other!=peer).Select(other=>other.Chat.PeerComputerName.Length>0?other.Chat.PeerComputerName:"Máy-đối-tác"));
        foreach(var entry in live.Values.Where(entry=>entry.Item.Incoming)){
            var peer=entry.Item;
            if(peer.Chat.HasRoomConversation && peer.Chat.OtherMembers.Count>0){
                if(!incomingRooms.TryGetValue(peer,out var room)){
                    room=CreateRoom("");
                    incomingRooms.Add(peer,room);Recipients.Insert(0,room);
                }
                room.Name="Nhóm chat · "+peer.Name;
            }else if(incomingRooms.Remove(peer,out var oldRoom))RemoveRoom(oldRoom);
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
            var names=Participants(room).SelectMany(member=>member.Chat.OtherMembers.Prepend(member.Name));
            room.SetGroupUnread(Participants(room).Sum(member=>member.Chat.GroupUnread));
            room.MemberNames=string.Join("  |  ",names.Prepend(Environment.MachineName).Distinct(StringComparer.OrdinalIgnoreCase));
        }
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
    public void Dispose(){foreach(var entry in live.Values){entry.Item.Chat.InGroup=false;entry.Item.Chat.SnapshotGroup=null;entry.Item.Chat.PropertyChanged-=entry.Changed;entry.Item.Chat.GroupReceived-=entry.Group;entry.Item.Chat.ClearGroupAlerts();}live.Clear();members=[];Recipients.Clear();Broadcasts.Clear();selected=null;all.Conversation.Clear();all.RoomDraft="";incomingRooms.Clear();}
}
