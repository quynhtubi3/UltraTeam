using System.Collections.ObjectModel;
using System.Text;
namespace ThreeTView.Desktop.ViewModels;
// Each arrival keeps its own identity, even for repeated "OK" messages, so
// virtualized ScrollIntoView cannot match an earlier equal-valued item.
public abstract class TimedMessage:Observable {
    public DateTimeOffset At {get;}
    public string Time {get;}
    bool tail=true;
    string divider="";
    internal bool AlwaysTime {get;set;}
    public bool ShowTime=>(tail||AlwaysTime)&&Time.Length!=0;
    public string Divider {get=>divider;private set=>Set(ref divider,value);}
    protected TimedMessage(DateTimeOffset? at=null,string? time=null){
        At=at??DateTimeOffset.Now;
        Time=time??At.LocalDateTime.ToString("HH:mm");
    }
    internal void ClearDivider()=>Divider="";
    internal void Follow(TimedMessage? previous){
        var start=previous!=null&&previous.Time.Length>0&&At-previous.At>=TimeSpan.FromMinutes(10);
        if(previous!=null)previous.Set(ref previous.tail,start,nameof(ShowTime));
        Set(ref tail,true,nameof(ShowTime));
        var local=At.LocalDateTime;
        Divider=start?local.ToString("HH:mm ")+(local.Date==DateTime.Today?"Hôm nay":local.ToString("dd/MM/yyyy")):"";
    }
}
public class ChatLine:TimedMessage {
    internal static readonly string[] Emojis=["👍","❤️","😂","😮","😢","😡"];
    readonly Dictionary<int,(string Name,int Index)> reactions=[];
    internal int MyReaction {get;private set;}
    Func<int,Task>? sendReaction;
    internal Func<int,Task>? SendReaction {get=>sendReaction;set{sendReaction=value;Changed(nameof(CanReact));}}
    bool lastBySender,lastReceived,lastMessage;
    public bool LastMessage{get=>lastMessage;private set=>Set(ref lastMessage,value);}
    public bool LastReceived{get=>lastReceived;private set=>Set(ref lastReceived,value);}
    public bool LastBySender{get=>lastBySender;internal set=>Set(ref lastBySender,value);}
    internal string AuthorKey {get;set;}="";
    internal void MarkLatest(IEnumerable<ChatLine> earlier){
        var last=earlier.LastOrDefault(m=>m!=this);
        if(last!=null)last.LastMessage=false;
        LastMessage=true;
        var prior=earlier.LastOrDefault(m=>m!=this && m.IsLocal==IsLocal && m.AuthorKey==AuthorKey && m.Sender==Sender);
        if(prior!=null)prior.LastBySender=false;
        LastBySender=true;
        if(!IsLocal){
            var previous=earlier.LastOrDefault(m=>m!=this&&!m.IsLocal);
            if(previous!=null)previous.LastReceived=false;
            LastReceived=true;
        }
    }
    public bool CanReact=>SendReaction!=null;
    public bool HasReactions=>reactions.Count>0;
    public int SelectedFace=>MyReaction>0?MyReaction:reactions.Values
        .GroupBy(x=>x.Index).OrderByDescending(g=>g.Count()).Select(g=>g.Key).FirstOrDefault(1);
    public string ReactionHint=>string.Join(Environment.NewLine,reactions.Values.Select(v=>Emojis[v.Index-1]+"  "+v.Name));
    internal void React(int id,string name,int index,bool mine){
        if(index==0)reactions.Remove(id);else reactions[id]=(name,index);
        if(mine)MyReaction=index;
        Changed(nameof(SelectedFace));Changed(nameof(HasReactions));Changed(nameof(ReactionHint));
    }
    private int senderColor;
    public int SenderColor {get=>senderColor;internal set=>Set(ref senderColor,value);}
    string archiveSender="";
    public string ArchiveSender {get=>archiveSender;set=>Set(ref archiveSender,value);}
    private bool delivered;
    private static long nextArrival;
    public long ArrivalOrder {get;}=Interlocked.Increment(ref nextArrival);
    public long Sequence {get;private set;}
    public bool TrackReceipt=>IsLocal && Sequence>0;
    internal void EndDeliveryTracking(){Sequence=0;Changed(nameof(TrackReceipt));SendReaction=null;}
    public string Sender {get;}
    public string Text {get;}
    public bool IsLocal {get;}
    // Only a real chat-ack from the peer sets this; a queued send is not "read".
    public bool Delivered {get=>delivered;private set{Set(ref delivered,value);Changed(nameof(State));}}
    public string State=>!IsLocal?"":Delivered?"✓✓":"✓";
    public ChatLine(string sender,string text,bool isLocal,long sequence=0,string? time=null,DateTimeOffset? at=null):base(at,time){Sender=sender;Text=text;IsLocal=isLocal;Sequence=sequence;}
    public void MarkDelivered(){if(IsLocal)Delivered=true;}
}
// Ephemeral text only; neither history store nor diagnostic reports receive it.
public sealed class PrivateFileMessage:Observable {
    public ObservableCollection<TransferCard> Cards {get;}=[];
    internal bool InGroup {get;set;}
    public int Count=>Pending.Length+Cards.Count;
    public PrivateFileMessage(){
        Cards.CollectionChanged+=(_,_)=>{Changed(nameof(IncomingSummary));Changed(nameof(Count));};
    }
    public string IncomingSummary {
        get {
            var count=Cards.Count(card=>card.Incoming);
            return count>1 ? $"{count} tệp đến" : "";
        }
    }
    private string[] pending=[];
    public string[] Pending {get=>pending;internal set{if(Set(ref pending,value))Changed(nameof(Count));}}
}

public sealed class ChatViewModel:Observable {
    public const int MaximumTextBytes=2048,MaximumHistory=200;
    private bool ready,pending;private int unread;private string draft="",pendingText="",status="Chờ Host chấp thuận phiên để mở chat.";
    // Set by the view while a panel showing this chat is visible and active, so a
    // new peer message only rings when the conversation is not already on screen.
    public bool ActivelyViewed {get;set;}
    private readonly Action notifyIncoming;
    public string ButtonText=>BadgeCount>0?$"Nhắn tin ({BadgeCount})":"Nhắn tin";
    public int UnreadCount=>unread;
    public string BadgeLabel=>BadgeCount>9?"9+":BadgeCount.ToString();
    private readonly ObservableCollection<ChatLine> groupAlerts=[];
    internal int GroupUnread=>groupAlerts.Count;
    public ObservableCollection<ChatLine> PreviewMessages=>GroupUnread>0?groupAlerts:Messages;
    internal void RecordGroupAlert(string author,string text){
        if(groupAlerts.Count>=MaximumHistory)groupAlerts.RemoveAt(0);
        groupAlerts.Add(new ChatLine(author,text,false));
        NotifyGroupBadge();
    }
    internal void ClearGroupAlerts(){
        if(GroupUnread==0)return;
        groupAlerts.Clear();NotifyGroupBadge();
    }
    private void NotifyGroupBadge(){
        Changed(nameof(PreviewMessages));Changed(nameof(BadgeCount));Changed(nameof(BadgeLabel));Changed(nameof(ButtonText));
    }
    public int BadgeCount=>unread+GroupUnread+(files?.AwaitingCount??0);
    public void MarkViewed(){if(unread==0)return;unread=0;Changed(nameof(ButtonText));Changed(nameof(UnreadCount));Changed(nameof(BadgeCount));Changed(nameof(BadgeLabel));}
    public ObservableCollection<ChatLine> Messages {get;}=[];
    // Arrival order shared by text and attachments; no content is journalled.
    public ObservableCollection<object> History {get;}=[];
    public long Generation {get;private set;}
    private string remoteName="Đối tác";
    public string RemoteName {get=>remoteName;set{if(Set(ref remoteName,value))Changed(nameof(ConversationTitle));}}
    private string peerComputerName="";
    public string PeerComputerName=>peerComputerName;
    public void SetPeerComputerName(string? name){if(ThreeTView.Desktop.Services.PeerDisplayName.Valid(name))Set(ref peerComputerName,name!,nameof(PeerComputerName));}
    private long roomEpoch;
    private int sendingCopies;
    private ChatSendAttempt? groupAttempt;
    private string groupText="";
    internal async Task<ChatSendAttempt> SendGroupAsync(string text,long generation){
        var result=new ChatSendAttempt();
        if(!GroupReady || generation!=Generation || groupAttempt!=null || !ValidText(text)){result.Fail();return result;}
        groupAttempt=result;groupText=text;
        try{await SendRoomCopy!(text,"",roomEpoch);}
        catch(Exception){if(groupAttempt==result)ClearGroupAttempt();else result.Fail();}
        return result;
    }
    private void ClearGroupAttempt(){groupAttempt?.Fail();groupAttempt=null;groupText="";}

    // This reserved label contains spaces, which a validated computer name cannot contain.
    internal Action<int,string>? DisconnectPeer;
    internal Task DisconnectPeerAsync(int slot,string peer)=>CopyRoomMessageAsync(
        System.Text.Json.JsonSerializer.Serialize(new {disconnect=slot,peer}),RosterLabel);
    private const string RosterLabel=" /members/ ";
    private string? advertisedRoster;
    internal IReadOnlyList<string> OtherMembers {get;private set;}=[];
    internal DateTimeOffset? GroupStart {get;private set;}
    internal void AdvertiseMembers(IEnumerable<string> names,DateTimeOffset? start=null){
        if(!GroupReady)return;
        var people=names.Where(Services.PeerDisplayName.Valid).Take(12).ToArray();
        var roster=people.Length==0?"[]":System.Text.Json.JsonSerializer.Serialize(new{people,start});
        if(roster==advertisedRoster || (advertisedRoster==null && roster=="[]") || !ValidText(roster))return;
        advertisedRoster=roster;
        _=CopyRoomMessageAsync(roster,RosterLabel);
    }
    internal event Action<string,string>? GroupReceived;
    internal bool GroupReady=>Ready && roomEpoch>0 && SendRoomCopy!=null;
    internal Action<bool,string>? RoomMessage;
    internal Func<string,string,long,Task>? SendRoomCopy;
    public string ConversationTitle=>PeerComputerName.Length>0?PeerComputerName:RemoteName;
    internal bool[] MediaIntent {get;private set;}=new bool[3];
    internal void DetachMediaIntent()=>MediaIntent=new bool[3];
    private sealed record Conversation(string Invitation,DateTimeOffset Until,ChatLine[] Lines,BroadcastMessage[] Group,DateTimeOffset Start,bool[] Intent);
    internal bool InGroup {get;set;}
    internal Func<BroadcastMessage[]>? SnapshotGroup;
    internal BroadcastMessage[] RestoredGroup {get;set;}=[];
    private Conversation? pendingSwap;
    internal void RememberSwap(System.Text.Json.JsonElement invitation){
        pendingSwap=new(invitation.GetProperty("inviteId").GetString()!,invitation.GetProperty("expires").GetDateTimeOffset(),
            Messages.Select(line=>{
                var copy=new ChatLine(line.Sender,line.Text,line.IsLocal,0,line.Time,line.At);
                if(line.Delivered)copy.MarkDelivered();
                return copy;
            }).ToArray(),SnapshotGroup?.Invoke()??[],StartedAt,MediaIntent);
    }
    internal void TransferSwap(ChatViewModel destination,System.Text.Json.JsonElement offer){
        var saved=pendingSwap;
        if(saved==null || saved.Invitation!=offer.GetProperty("inviteId").GetString())return;
        pendingSwap=null;
        destination.pendingSwap=saved with {Until=offer.GetProperty("expires").GetDateTimeOffset().AddSeconds(30)};
    }
    internal void ObserveChannel(System.Text.Json.JsonElement value){
        var ready=value.GetProperty("ready").GetBoolean();
        if(!ready){PauseChannel();return;}
        roomEpoch=ready && value.TryGetProperty("viewerRoom",out var room) && room.GetBoolean()
            && value.TryGetProperty("chatEpoch",out var epoch)?epoch.GetInt64():0;
        if(!Ready && !roomPaused)StartedAt=DateTimeOffset.UtcNow;
        roomPaused=false;SetReady(true);
        if(ready && pendingSwap is {} saved){
            pendingSwap=null;
            if(saved.Until>DateTimeOffset.UtcNow && value.TryGetProperty("reverseInvitation",out var id) && id.GetString()==saved.Invitation)
            {
                StartedAt=saved.Start;
                Array.Copy(saved.Intent,MediaIntent,3);
                Changed(nameof(MediaIntent));
                foreach(var line in saved.Lines)Messages.Add(line);
                RestoredGroup=saved.Group;
            }
        }
        Changed(nameof(ConversationTitle));
    }
    internal void ObserveMessage(System.Text.Json.JsonElement value){
        var text=value.GetProperty("text").GetString()??"";
        if(!Ready||!ValidText(text))return;
        var local=value.GetProperty("local").GetBoolean();
        var sequence=value.TryGetProperty("sequence",out var seq)?seq.GetInt64():0;
        var group=roomEpoch>0 && value.TryGetProperty("chatEpoch",out var epoch) && epoch.GetInt64()==roomEpoch;
        if(roomEpoch>0 && !group)return;
        if(value.TryGetProperty("roomSender",out var sender)){
            if(!group)return;
            var name=sender.GetString();
            if(name==RosterLabel){
                if(local)return;
                try{
                    using var doc=System.Text.Json.JsonDocument.Parse(text);
                    var roster=doc.RootElement;
                    DateTimeOffset? first=null;
                    if(roster.ValueKind==System.Text.Json.JsonValueKind.Object){
                        if(roster.TryGetProperty("disconnect",out var index)&&index.ValueKind==System.Text.Json.JsonValueKind.Number&&
                            index.TryGetInt32(out var slot)&&slot>=0&&slot<12&&roster.TryGetProperty("peer",out var peer)&&
                            peer.ValueKind==System.Text.Json.JsonValueKind.String){
                            DisconnectPeer?.Invoke(slot,peer.GetString()!);return;
                        }
                        if(roster.TryGetProperty("start",out var start)&&start.ValueKind==System.Text.Json.JsonValueKind.String&&
                            start.TryGetDateTimeOffset(out var when)&&when<=DateTimeOffset.UtcNow)first=when;
                        if(!roster.TryGetProperty("people",out roster))return;
                    }
                    var names=System.Text.Json.JsonSerializer.Deserialize<string[]>(roster.GetRawText());
                    if(names is {Length:<=12} && names.All(Services.PeerDisplayName.Valid)){
                        GroupStart=first;OtherMembers=names;Changed(nameof(OtherMembers));
                    }
                }catch(System.Text.Json.JsonException){ }
                return;
            }
            var own=local && name=="";
            var label=own?"Bạn":name==""?RemoteName:ThreeTView.Desktop.Services.PeerDisplayName.Valid(name)?name!:"Thành viên";
            if(own && groupAttempt!=null && groupText==text && sequence>0){
                groupAttempt.Sent(sequence);
                TrackAck(sequence,groupAttempt);
                groupAttempt=null;groupText="";
            }
            if(!local){
                GroupReceived?.Invoke(label,text);
                if(name=="")RoomMessage?.Invoke(false,text);
                notifyIncoming();
            }
            return;
        }
#if !SUPPORT_SDK
        if(text.StartsWith("⟦3TVP1:",StringComparison.Ordinal)&&text.EndsWith('⟧')){
            var parts=text[7..^1].Split(':');
            if(parts.Length==3 && parts[0] is "0" or "1" && long.TryParse(parts[1],out var target) && target>0 &&
                int.TryParse(parts[2],out var emoji) && emoji is >=0 and <=6){
                var line=Messages.LastOrDefault(m=>m.Sequence==target && m.IsLocal==(local==(parts[0]=="1")));
                line?.React(local?1:2,local?"Bạn":RemoteName,emoji,local);
                return;
            }
        }
#endif
        Add(local,text,sequence);
#if !SUPPORT_SDK
        if(sequence>0 && Messages.LastOrDefault() is {} added){
            var generation=Generation;
            added.SendReaction=async emoji=>{
                if(!Ready||Generation!=generation||!Messages.Contains(added))return;
                await send($"⟦3TVP1:{(local?1:0)}:{sequence}:{emoji}⟧");
            };
        }
#endif
    }
    internal async Task CopyRoomMessageAsync(string text,string sender){
        var epoch=roomEpoch;
        var transport=SendRoomCopy;
        if(!Ready || epoch<=0 || transport is null)return;
        if(sendingCopies>=16){ReportRoomFailure();return;}
        ++sendingCopies;
        try{await transport(text,sender,epoch);}
        catch(Exception){if(roomEpoch==epoch)ReportRoomFailure();}
        finally{--sendingCopies;}
    }
    private void ReportRoomFailure()=>Status="Một tin nhắn nhóm chưa gửi được đến máy này.";
    internal void ObserveError(System.Text.Json.JsonElement value){
        if(value.TryGetProperty("roomCopy",out var copy)&&copy.GetBoolean()){ClearGroupAttempt();ReportRoomFailure();}
        else Rejected();
    }
    private readonly Func<string,Task> send;
    private ChatSendAttempt? attempt;
    private readonly Dictionary<long,ChatSendAttempt> acknowledgements=new();
    // Session-scoped attachment channel; MainViewModel owns its lifetime and
    // clears it whenever the chat permission is revoked.
    private FileTransferViewModel? files;
    public FileTransferViewModel? Files{
        get=>files;
        set{
            if(ReferenceEquals(files,value))return;
            if(files is not null){files.PropertyChanged-=FilesChanged;files.Transfers.CollectionChanged-=TransfersChanged;}
            ArchivePrivateFiles();
            files=value;
            if(files is not null){files.PropertyChanged+=FilesChanged;files.Transfers.CollectionChanged+=TransfersChanged;}
            Changed(nameof(Files));Changed(nameof(BadgeCount));Changed(nameof(BadgeLabel));Changed(nameof(ButtonText));
        }
    }
    private void FilesChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
        if(e.PropertyName==nameof(FileTransferViewModel.Bubbles) && files is not null){
            foreach(var old in liveBubbles.Except(files.Bubbles).ToArray()){
                History.Remove(old);liveBubbles.Remove(old);
            }
            foreach(var bubble in files.Bubbles)
                if(!bubble.InGroup && liveBubbles.Add(bubble))AppendHistory(bubble);
            Changed(nameof(Files));
        }
        if(e.PropertyName==nameof(FileTransferViewModel.GroupFileCount)){Changed(nameof(Files));return;}
        if(e.PropertyName!=nameof(FileTransferViewModel.AwaitingCount))return;
        Changed(nameof(BadgeCount));Changed(nameof(BadgeLabel));Changed(nameof(ButtonText));
    }
    private bool expanded;
    public bool Expanded=>expanded;
    public void SetExpanded(bool value)=>Set(ref expanded,value);
    public bool Ready {get=>ready;private set{Set(ref ready,value);Send?.Refresh();}}
    public string Draft {get=>draft;set{Set(ref draft,value);Send?.Refresh();}}
    public string Status {get=>status;private set=>Set(ref status,value);}
    public AsyncCommand Send {get;}
    public AsyncCommand SendLike {get;}
    internal const string LikeText="👍";
    public void SetPermission(bool allowed){if(allowed)PauseChannel();else SetReady(false);Status=allowed?"Đang mở kênh nhắn tin của phiên…":"Phiên chưa có quyền chat hoặc máy bên kia chưa hỗ trợ. Hãy cập nhật cả hai máy và tạo phiên mới.";}
    public ChatViewModel(Func<string,Task> send, Action? notifyIncoming=null){
        this.notifyIncoming=notifyIncoming??ThreeTView.Desktop.Services.NotificationSound.Play;
        this.send=send;
        History.CollectionChanged+=(_,e)=>{
            if(e.NewItems!=null&&e.NewItems[0] is ChatLine current){
                int i=e.NewStartingIndex-1;
                while(i>=0&&History[i] is not ChatLine)i--;
                current.MarkLatest(History.OfType<ChatLine>());
                current.Follow(i>=0?(ChatLine)History[i]:null);
            }else if(e.OldStartingIndex==0&&History.FirstOrDefault() is ChatLine first){
                first.ClearDivider();
            }
        };
        Messages.CollectionChanged+=(_,e)=>{
            if(e.OldItems is not null)foreach(var item in e.OldItems.OfType<object>())History.Remove(item);
            if(e.Action==System.Collections.Specialized.NotifyCollectionChangedAction.Reset){foreach(var item in History.OfType<ChatLine>().ToArray())History.Remove(item);}
            if(e.NewItems is not null)foreach(var item in e.NewItems.OfType<object>())AppendHistory(item);
        };
        Send=new(async()=>{await SendTextAsync(Draft,Generation);},_=>Rejected(),()=>Ready&&!pending&&ValidText(Draft));
        SendLike=new(()=>SendTextAsync(LikeText,Generation),_=>Rejected(),()=>Ready&&!pending&&Draft=="");
        Send.CanExecuteChanged+=(_,_)=>SendLike.Refresh();
    }
    private readonly HashSet<PrivateFileMessage> liveBubbles=[];
    private SessionTools tools=new();
    public SessionTools Tools {get=>tools;private set=>Set(ref tools,value);}
    internal void BindTools(ChatViewModel? source)
    {
        if(Tools.Target==this){if(Tools!=source?.Tools)Tools.StopCamera(true);Tools.Target=null;}
        Tools=source?.Tools??new SessionTools();
        if(source!=null)Tools.Target=this;
    }
    internal DateTimeOffset StartedAt {get;set;}=DateTimeOffset.UtcNow;
    internal void ShowInvitation(object item){AppendHistory(item);NotifyArrival();}
    private void AppendHistory(object item){
        if(item is ChatLine)files?.BreakFileRun(false);
        while(History.Count>=MaximumHistory){
            // Keep outstanding decisions reachable even in a busy conversation.
            var oldest=History.FirstOrDefault(entry=>entry is not PrivateFileMessage batch ||
                (batch.Pending.Length==0 && !batch.Cards.Any(card=>card.Active)));
            History.Remove(oldest??History[0]);
        }
        History.Add(item);
    }
    private void ArchivePrivateFiles(){
        foreach(var message in liveBubbles){
            message.Pending=[];
            for(var i=0;i<message.Cards.Count;i++)message.Cards[i]=message.Cards[i].Snapshot();
            if(message.Cards.Count==0)History.Remove(message);
        }
        liveBubbles.Clear();
    }
    private void TransfersChanged(object? sender,System.Collections.Specialized.NotifyCollectionChangedEventArgs e){
        if(e.Action==System.Collections.Specialized.NotifyCollectionChangedAction.Reset)ArchivePrivateFiles();
    }
    internal bool TrimOutgoing {get;init;}
    public async Task<ChatSendAttempt> SendTextAsync(string text,long generation,bool broadcast=false){
        var result=new ChatSendAttempt();
        if(!Ready||pending||generation!=Generation||!ValidText(text)){result.Fail();return result;}
        if(TrimOutgoing){
            var trimmed=text.Trim();
            if(Draft==text)Draft=trimmed;
            text=trimmed;
        }
        pending=true;pendingText=text;attempt=result;Send.Refresh();
        try{await send(text);if(generation==Generation&&ReferenceEquals(attempt,result)&&pending)Status="Đang chờ kênh gửi nhận tin…";}
        catch(Exception){if(generation==Generation&&ReferenceEquals(attempt,result))Rejected();else result.Fail();}
        return result;
    }
    public static bool ValidText(string text){
        if(string.IsNullOrWhiteSpace(text))return false;
        foreach(var c in text)if((c<32&&c!='\n'&&c!='\t')||c==127)return false;
        try{return new UTF8Encoding(false,true).GetByteCount(text)<=MaximumTextBytes;}catch(EncoderFallbackException){return false;}
    }
    private bool roomPaused;
    internal bool HasRoomConversation=>GroupReady||roomPaused;
    internal void PauseChannel()=>ChangeReady(false,true);
    public void SetReady(bool value)=>ChangeReady(value,false);
    private void ChangeReady(bool value,bool preserveHistory){
        if(!value){
            Tools.StopCamera(true);
            roomPaused=preserveHistory && HasRoomConversation;
            roomEpoch=0;Ready=false;
            ClearGroupAttempt();advertisedRoster=null;++Generation;
            attempt?.Fail();attempt=null;
            foreach(var result in acknowledgements.Values)result.Fail();
            acknowledgements.Clear();pending=false;pendingText="";
            files?.SetReady(false);
            if(preserveHistory){
                foreach(var line in Messages)line.EndDeliveryTracking();
            }else{
                RestoredGroup=[];GroupStart=null;OtherMembers=[];Set(ref peerComputerName,"",nameof(PeerComputerName));
                Messages.Clear();History.Clear();Draft="";MarkViewed();ClearGroupAlerts();
            }
            Changed(nameof(ConversationTitle));
        }else Ready=true;
        Send.Refresh();Status=value?"":"Chat chưa sẵn sàng hoặc phiên đã tạm dừng.";
    }
    public void Add(bool local,string text,long sequence=0){
        if(!Ready||!ValidText(text))return;
        AppendText(local,text,sequence,null,true);
    }
    internal void AppendText(bool local,string text,long sequence,string? time,bool notify,DateTimeOffset? at=null,string authorKey=""){while(Messages.Count>=MaximumHistory)Messages.RemoveAt(0);Messages.Add(new ChatLine(local?"Bạn":RemoteName,text,local,sequence,time,at){AuthorKey=authorKey});if(local){if(pending&&pendingText==text){attempt?.Sent(sequence);if(attempt is not null&&sequence>0){TrackAck(sequence,attempt);}pending=false;pendingText="";if(Draft==text)Draft="";Send.Refresh();}Status="Đã gửi · chưa xác nhận đã đọc.";}else if(notify)NotifyArrival();}
    private void TrackAck(long sequence,ChatSendAttempt attempt){while(acknowledgements.Count>=MaximumHistory){var old=acknowledgements.Keys.First();acknowledgements[old].Fail();acknowledgements.Remove(old);}acknowledgements[sequence]=attempt;}
    private void NotifyArrival(){if(ActivelyViewed){notifyIncoming();return;}unread=Math.Min(MaximumHistory,unread+1);Changed(nameof(ButtonText));Changed(nameof(UnreadCount));Changed(nameof(BadgeCount));Changed(nameof(BadgeLabel));notifyIncoming();}
    // A chat-ack acknowledges one received sequence; only that local bubble gains
    // the double tick and only then is the status text truthful.
#if SUPPORT_SDK
    internal void SupportReceipt(int through){
        var last=Messages.LastOrDefault(m=>m.IsLocal);
        if(last==null)return;
        foreach(var item in Messages.Where(m=>m.IsLocal&&!m.Delivered&&m.Sequence>0&&m.Sequence<=through))
            Delivered(item.Sequence);
        if(Status is "" or "Đã gửi · chưa xác nhận đã đọc." or "Đã gửi" or "Đã đọc")
            Status=last.Delivered?"Đã đọc":"Đã gửi";
    }
#endif
    public void Delivered(long sequence){
        if(sequence<=0)return;
        if(acknowledgements.Remove(sequence,out var result))result.Acknowledge();
        var line=Messages.FirstOrDefault(item=>item.IsLocal && item.Sequence==sequence);
        if(line is null||line.Delivered)return;
        line.MarkDelivered();
        if(Status=="Đã gửi · chưa xác nhận đã đọc." && !Messages.Any(item=>item.IsLocal && !item.Delivered))Status=string.Empty;
    }
    public void Rejected(){attempt?.Fail();pending=false;pendingText="";Send.Refresh();Status="Tin chưa được gửi: kênh bận, gửi quá nhanh hoặc quyền chat đã hết. Vui lòng thử lại.";}
}
public sealed class ChatSendAttempt:Observable {
    private string status="Đang chờ kênh gửi…";
    private bool acknowledged;
    public long Sequence {get;private set;}
    public string Status {get=>status;private set=>Set(ref status,value);}
    public void Sent(long sequence){Sequence=sequence;Status="Đã gửi · chờ đối tác xác nhận";}
    public void Acknowledge(){acknowledged=true;Status="Đối tác đã nhận";}
    public void Fail(){if(!acknowledged)Status=Sequence>0?"Đã gửi · chưa có xác nhận": "Chưa gửi được / phiên đã đóng";}
}