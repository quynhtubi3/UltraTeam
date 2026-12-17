using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
namespace ThreeTView.Desktop.ViewModels;
// One session-scoped transfer card. Read-only memory archives strip paths and
// commands. Nothing reports success before the native SHA-256 check.
public sealed class TransferCard:Observable {
    private long transferred,size;private double rate;private string status="",path="",code="";private bool awaitingAccept,active=true,done,failed,cancelled,incoming;
    public string Id {get;}= "";
    public string Name {get;}= "";
    public string Time {get;private set;}=DateTime.Now.ToString("HH:mm");
    private bool inGroup;
    public bool InGroup {get=>inGroup;internal set=>Set(ref inGroup,value);}
    private bool queuedReceipt;
    public bool QueuedReceipt {get=>queuedReceipt;internal set{if(Set(ref queuedReceipt,value)){Changed(nameof(RowStatus));Changed(nameof(Detail));}}}
    public bool CanCancelActive=>Active&&!AwaitingAccept;
    public string RowStatus => Done ? "Đã nhận" : Cancelled ? "Hủy nhận" : Failed ? "Lỗi"
        : AwaitingAccept ? "Chờ nhận" : QueuedReceipt ? "Đã chọn" : Incoming ? "Đang nhận" : "Đã gửi";
    public string Sender=>Incoming?"Đối tác · nhận tệp":"Bạn · gửi tệp";
    public long Size {get=>size;set{if(Set(ref size,value)){Changed(nameof(SizeText));Changed(nameof(Percent));Changed(nameof(Detail));}}}
    public bool Incoming {get=>incoming;set{if(Set(ref incoming,value))Changed(nameof(RowStatus));RefreshCommands();}}
    public bool AwaitingAccept {get=>awaitingAccept;set{if(Set(ref awaitingAccept,value)){Changed(nameof(Detail));Changed(nameof(RowStatus));Changed(nameof(CanCancelActive));RefreshCommands();}}}
    public bool Active {get=>active;set{if(Set(ref active,value)){Changed(nameof(CanCancelActive));Changed(nameof(Detail));}}}
    public bool Done {get=>done;set{if(Set(ref done,value))Changed(nameof(RowStatus));}}
    public bool Failed {get=>failed;set{if(Set(ref failed,value))Changed(nameof(RowStatus));}}
    public bool Cancelled {get=>cancelled;set{if(Set(ref cancelled,value))Changed(nameof(RowStatus));}}
    public string Status {get=>status;set=>Set(ref status,value);}
    public string Path {get=>path;set{Set(ref path,value);RefreshCommands();}}
    public string Code {get=>code;set=>Set(ref code,value);}
    public string Warning=>FileTransferViewModel.IsExecutable(Name)?"Tệp thực thi — chỉ mở nếu bạn tin cậy nguồn gửi.":"";
    public int Percent=>size<=0?(done?100:0):(int)Math.Clamp(transferred*100/size,0,100);
    public string SizeText=>FormatSize(size);
    public string Detail{
        get{
            if(!Active || AwaitingAccept || QueuedReceipt || size<=0)return SizeText;
            var progress=FormatSize(transferred)+" / "+SizeText;
            if(rate<=0)return progress;
            var eta=rate>1?(size-transferred)/rate:0;
            var remaining=eta>=60?$"còn {eta/60:0} phút {eta%60:00} giây":$"còn {eta:0} giây";
            return $"{progress}  ·  {FormatSize((long)rate)}/s  ·  {remaining}";
        }
    }
    public ActionCommand? AcceptCommand {get;set;}
    public ActionCommand? RejectCommand {get;set;}
    public ActionCommand? CancelCommand {get;set;}
    public ActionCommand? OpenFolderCommand {get;set;}
    public TransferCard(string id,string name,bool incoming,long size){Id=id;Name=name;this.incoming=incoming;this.size=size;}
    public TransferCard Snapshot(){var copy=new TransferCard(Id,Name,Incoming,Size){Time=Time,Active=false,Done=Done,Failed=Failed,Cancelled=Cancelled||Active,Status=Active?"Phiên đã dừng · chưa hoàn tất":Status};copy.Progress(transferred,Size,0);return copy;}
    public void Progress(long value,long total,double bytesPerSecond){
        transferred=Math.Max(0,value);if(total>0 && total!=size)Size=total;rate=Math.Max(0,bytesPerSecond);
        if(Active){cancelled=false;failed=false;done=false;}
        Changed(nameof(Percent));Changed(nameof(Detail));
    }
    public void RefreshCommands(){AcceptCommand?.Refresh();RejectCommand?.Refresh();CancelCommand?.Refresh();OpenFolderCommand?.Refresh();}
    public static string FormatSize(long bytes){
        if(bytes<1024)return bytes+" B";
        if(bytes<1048576)return (bytes/1024.0).ToString("0.0",CultureInfo.InvariantCulture)+" KB";
        if(bytes<1073741824)return (bytes/1048576.0).ToString("0.0",CultureInfo.InvariantCulture)+" MB";
        return (bytes/1073741824.0).ToString("0.00",CultureInfo.InvariantCulture)+" GB";
    }
}
public sealed class FileTransferViewModel:Observable {
    public const long MaximumBytes=8L*1024*1024*1024;
    public const int MaximumQueuedFiles=32;
    private readonly Func<string,Task> offer;private readonly Func<string,string,bool,Task> accept;private readonly Func<string,Task> reject;private readonly Func<string,Task> cancel;
    private bool ready,permitted,slotBusy,multiOffer;private string status="Chưa mở kênh truyền tệp trong phiên.";
    // Keep the bubble chosen at submission even when its native ID arrives
    // after a chat message. A filename is not a unique transfer identity.
    private sealed record Submission(string Path,bool InGroup,PrivateFileMessage Bubble);
    private readonly Queue<Submission> queue=new();
    private Submission? dispatching;
    private PrivateFileMessage? currentPrivate,currentGroup;
    internal List<PrivateFileMessage> Bubbles {get;}=[];
    internal void BreakFileRun(bool group){
        if(group)currentGroup=null;
        else currentPrivate=null;
    }
    private PrivateFileMessage BubbleFor(bool group){
        var bubble=group ? (currentGroup??=new()) : (currentPrivate??=new());
        if(!Bubbles.Contains(bubble)){
            bubble.InGroup=group;
            Bubbles.Add(bubble);
        }
        return bubble;
    }
    private void RefreshBubbles(){
        var pending=dispatching==null?queue.AsEnumerable():queue.Prepend(dispatching);
        foreach(var bubble in Bubbles.ToArray()){
            var names=pending.Where(item=>item.Bubble==bubble).Select(item=>System.IO.Path.GetFileName(item.Path)).ToArray();
            if(!bubble.Pending.SequenceEqual(names))bubble.Pending=names;
            if(bubble.Count==0)Bubbles.Remove(bubble);
        }
        Changed(nameof(Bubbles));
    }
    public string[] PrivatePendingNames=>PendingNames(false);
    public string[] GroupPendingNames=>PendingNames(true);
    private string[] PendingNames(bool group){
        var waiting=queue.Where(item=>item.InGroup==group).Select(item=>System.IO.Path.GetFileName(item.Path));
        return (dispatching is {} first && first.InGroup==group
            ? waiting.Prepend(System.IO.Path.GetFileName(first.Path)) : waiting).ToArray();
    }
    private int groupFileCount;
    private bool groupFilesActive;
    public int GroupFileCount {get=>groupFileCount;private set=>Set(ref groupFileCount,value);}
    public bool GroupFilesActive {get=>groupFilesActive;private set=>Set(ref groupFilesActive,value);}
    private void UpdateGroupFiles(){
        var waiting=queue.Count(item=>item.InGroup)+(dispatching?.InGroup==true?1:0);
        GroupFileCount=waiting+Transfers.Count(card=>card.InGroup);
        GroupFilesActive=waiting>0 || Transfers.Any(card=>card.InGroup && card.Active);
    }
    private void PendingChanged(){
        RefreshBubbles();UpdateGroupFiles();
        Changed(nameof(PrivatePendingNames));Changed(nameof(GroupPendingNames));Changed(nameof(QueuedCount));
    }
    internal Func<string,Task>? OfferInGroup {get;set;}
    public ObservableCollection<TransferCard> Transfers {get;}=[];
    public int AwaitingCount=>Transfers.Count(card=>card.AwaitingAccept);
    public int QueuedCount=>queue.Count;
    public long Generation {get;private set;}
    public event Action<TransferCard>? AcceptRequested;
    public event Action<string>? OpenFolderRequested;
    public bool Ready {get=>ready;private set{Set(ref ready,value);Changed(nameof(CanSend));Status=value?"":permitted?"Đang mở kênh truyền tệp của phiên…":"Phiên chưa được cấp quyền nhắn tin/tệp.";}}
    public string Status {get=>status;private set=>Set(ref status,value);}
    public bool CanSend=>ready;
    public void Note(string message)=>Status=message;
    public static bool IsExecutable(string name){
        var extension=System.IO.Path.GetExtension(name);
        return extension.ToLowerInvariant() is ".exe" or ".com" or ".bat" or ".cmd" or ".msi" or ".ps1" or ".vbs" or ".js" or ".scr" or ".pif" or ".cpl" or ".hta" or ".jar";
    }
    public FileTransferViewModel(Func<string,Task> offer,Func<string,string,bool,Task> accept,Func<string,Task> reject,Func<string,Task> cancel){
        this.offer=offer;this.accept=accept;this.reject=reject;this.cancel=cancel;
    }
    public void SetPermission(bool allowed){permitted=allowed;SetReady(false);}
    public void SetReady(bool value){
        if(!value){multiOffer=false;++Generation;Transfers.Clear();Bubbles.Clear();currentPrivate=currentGroup=null;queue.Clear();dispatching=null;slotBusy=false;PendingChanged();}
        Ready=value;
        Changed(nameof(AwaitingCount));
    }
    public async Task OfferAsync(string path,bool inGroup=false){
        if(!ready || string.IsNullOrWhiteSpace(path))return;
        if(!System.IO.File.Exists(path)){Status="Không tìm thấy tệp đã chọn.";return;}
        var size=new System.IO.FileInfo(path).Length;
        if(size>MaximumBytes){Status="Tệp vượt quá giới hạn 8 GiB.";return;}
        if(slotBusy || queue.Count>0 || AtOfferLimit){
            // Wait for the local offer ID, or for completion on a legacy peer.
            if(queue.Count>=MaximumQueuedFiles){Status="Hàng đợi đã đầy (32 tệp). Hãy chờ hoặc hủy tệp đang gửi.";return;}
            queue.Enqueue(new(path,inGroup,BubbleFor(inGroup)));PendingChanged();
            Status="";
            return;
        }
        await DispatchAsync(new(path,inGroup,BubbleFor(inGroup)));
    }
    private async Task DispatchAsync(Submission item){
        var generation=Generation;slotBusy=true;dispatching=item;PendingChanged();
        try{await (item.InGroup && OfferInGroup!=null?OfferInGroup:offer)(item.Path);}
        catch(Exception error) when(error is InvalidOperationException or TimeoutException or System.IO.IOException or ObjectDisposedException or OperationCanceledException){if(generation!=Generation)return;slotBusy=false;Status="Không gửi được yêu cầu truyền tệp. Kênh có thể đã đóng.";PumpQueue();}
    }
    private bool AtOfferLimit=>multiOffer && Transfers.Count(card=>!card.Incoming && card.Active)>=MaximumQueuedFiles;
    private void OutgoingEnded(){
        // An older offer may finish while the engine is assigning the next ID.
        if(multiOffer && dispatching!=null)return;
        slotBusy=false;PumpQueue();
    }
    private void PumpQueue(){
        if(!ready || slotBusy || AtOfferLimit)return;
        dispatching=null;PendingChanged();
        if(queue.Count==0)return;
        var next=queue.Dequeue();
        if(!System.IO.File.Exists(next.Path)){Status="Một tệp trong hàng đợi không còn tồn tại.";PumpQueue();return;}
        _=DispatchAsync(next);
    }
    public async Task AcceptAsync(TransferCard card,string directory,bool overwrite){
        if(!ready || !card.AwaitingAccept || !Transfers.Contains(card))return;
        card.AwaitingAccept=false;
        card.QueuedReceipt=multiOffer;
        if(multiOffer)card.Status="Đã chọn thư mục · chờ truyền tệp.";
        Changed(nameof(AwaitingCount));
        try{await accept(card.Id,directory,overwrite);}
        catch(Exception error) when(error is InvalidOperationException or TimeoutException or System.IO.IOException or ObjectDisposedException or OperationCanceledException){if(ready && Transfers.Contains(card) && card.Active){
                card.QueuedReceipt=false;card.AwaitingAccept=true;
                card.Status="Chưa gửi được xác nhận. Bấm Nhận để thử lại.";
                Changed(nameof(AwaitingCount));
            }}
    }
    public async Task RejectAsync(TransferCard card){
        if(!ready||!card.AwaitingAccept||!Transfers.Contains(card))return;
        card.AwaitingAccept=false;card.Active=false;card.Cancelled=true;card.Status="Đã từ chối nhận tệp.";
        Changed(nameof(AwaitingCount));UpdateGroupFiles();
        try{await reject(card.Id);}catch(Exception error) when(error is InvalidOperationException or TimeoutException or System.IO.IOException or ObjectDisposedException or OperationCanceledException){}
    }
    public async Task CancelAsync(TransferCard card){
        if(!ready||!card.Active||!Transfers.Contains(card))return;
        card.Status="Đang hủy…";
        try{await cancel(card.Id);}catch(Exception error) when(error is InvalidOperationException or TimeoutException or System.IO.IOException or ObjectDisposedException or OperationCanceledException){card.Status="Không hủy được — kênh đã đóng.";}
    }
    public void Apply(JsonElement value){
        var type=value.GetProperty("type").GetString();
        if(type=="file-state"){multiOffer=value.TryGetProperty("multiOffer",out var flag) && flag.ValueKind==JsonValueKind.True;SetReady(value.GetProperty("ready").GetBoolean());return;}
        if(!value.TryGetProperty("transferId",out var idValue) || idValue.ValueKind!=JsonValueKind.String)return;
        var id=idValue.GetString()??"";
        if(id.Length==0){
            // Errors that never had a transfer (bad source file, closed channel)
            // still need to reach the compact panel.
            if(type=="file-error"){
                Status=Message(value.TryGetProperty("code",out var errorCode)&&errorCode.ValueKind==JsonValueKind.String?errorCode.GetString()??"":"");
                slotBusy=false;PumpQueue();
            }
            return;
        }
        var direction=value.TryGetProperty("direction",out var dir)&&dir.ValueKind==JsonValueKind.String?dir.GetString():"out";
        var incoming=direction=="in";
        switch(type){
            case "file-offer":{
                var name=value.GetProperty("name").GetString()??"tệp";
                var size=value.GetProperty("size").GetInt64();
                var inGroup=value.TryGetProperty("inGroup",out var groupFlag) && groupFlag.ValueKind==JsonValueKind.True;
                if(multiOffer && (Find(id)!=null || Transfers.Count(item=>item.Incoming==incoming && item.Active)>=MaximumQueuedFiles))return;
                var card=Find(id)??Add(id,name,incoming,size,inGroup);
                card.InGroup=inGroup;
                if(!incoming){dispatching=null;PendingChanged();}
                card.Size=size;card.Active=true;card.Done=false;card.Failed=false;card.Cancelled=false;
                card.AwaitingAccept=incoming;
                card.Status=incoming?(IsExecutable(card.Name)?"⚠ Tệp thực thi — chỉ nhận nếu bạn tin cậy nguồn gửi.":"Yêu cầu nhận tệp — chọn thư mục để lưu."):"Đang chờ máy bên kia chấp nhận…";
                if(incoming)Status="Có yêu cầu nhận tệp mới.";
                else if(multiOffer){slotBusy=false;PumpQueue();}
                break;}
            case "file-status":{
                var card=Find(id);if(card is null)return;
                var stage=value.TryGetProperty("status",out var stageValue)?stageValue.GetString():"";
                card.QueuedReceipt=false;card.Active=true;card.AwaitingAccept=false;
                card.Status=stage switch{"offering"=>"Đang chờ máy bên kia chấp nhận…","sending"=>"Đang gửi tệp…","verifying"=>"Đang xác minh SHA-256…","receiving"=>"Đang nhận tệp…",_=>card.Status};
                break;}
            case "file-progress":{
                var card=Find(id);if(card is null)return;
                card.QueuedReceipt=false;card.Active=true;card.AwaitingAccept=false;
                var transferred=value.GetProperty("transferred").GetInt64();
                var size=value.TryGetProperty("size",out var total)&&total.ValueKind==JsonValueKind.Number?total.GetInt64():0;
                var rate=value.TryGetProperty("rate",out var speed)&&speed.ValueKind==JsonValueKind.Number?speed.GetDouble():0;
                card.Progress(transferred,size,rate);
                if(card.Status.Length==0)card.Status=incoming?"Đang nhận tệp…":"Đang gửi tệp…";
                break;}
            case "file-complete":{
                var card=Find(id);if(card is null)return;
                card.QueuedReceipt=false;card.Active=false;card.Done=true;card.Failed=false;card.AwaitingAccept=false;
                card.Progress(card.Size,card.Size,0);
                if(incoming){card.Path=value.TryGetProperty("path",out var saved)?saved.GetString()??"":"";card.Status="Đã nhận và xác minh SHA-256.";Status="Đã nhận tệp "+card.Name+".";}
                else{card.Status="Đã gửi và được máy nhận xác minh SHA-256.";Status="Đã gửi tệp "+card.Name+".";OutgoingEnded();}
                card.RefreshCommands();break;}
            case "file-error":{
                var code=value.TryGetProperty("code",out var codeValue)?codeValue.GetString()??"":"";
                var card=Find(id);
                if(card is null){Status=Message(code);if(!incoming)OutgoingEnded();return;}
                card.QueuedReceipt=false;card.Active=false;card.Failed=true;card.AwaitingAccept=false;card.Code=code;
                if(code=="declined" && !incoming){card.Cancelled=true;card.Failed=false;card.Status="Máy bên kia đã từ chối nhận tệp.";}
                else card.Status=Message(code);
                if(!incoming)OutgoingEnded();
                card.RefreshCommands();break;}
            case "file-cancelled":{
                var card=Find(id);if(card is null)return;
                card.QueuedReceipt=false;card.Active=false;card.AwaitingAccept=false;card.Cancelled=true;
                card.Status=incoming?"Tệp đã bị hủy; phần dữ liệu tạm đã xóa.":"Đã hủy gửi tệp.";
                if(!incoming)OutgoingEnded();
                card.RefreshCommands();break;}
        }
        if(type!="file-progress")UpdateGroupFiles();
        Changed(nameof(AwaitingCount));
    }
    public static string Message(string code)=>code switch{
        "invalid-file" or "invalid-name" or "invalid-offer" or "invalid-destination" or "path-too-long"=>"Tên hoặc đường dẫn tệp không hợp lệ.",
        "exists"=>"Tệp cùng tên đã tồn tại. Hãy chọn thư mục khác.",
        "checksum"=>"Sai mã kiểm tra SHA-256 — tệp đã bị hủy.",
        "write" or "read" or "hash" or "staging" or "finalize"=>"Không ghi được tệp trên máy nhận.",
        "busy"=>"Đang có một tệp khác theo chiều này.",
        "channel-closed" or "not-ready"=>"Kênh truyền tệp đã đóng.",
        "offer-timeout"=>"Hết thời gian chờ máy bên kia chấp nhận.",
        "transfer-stalled"=>"Truyền tệp không tiến triển quá lâu — đã hủy để an toàn.",
        "peer-limit"=>"Máy nhận dùng bản cũ chỉ nhận tệp nhỏ hơn — hãy cập nhật 3TViewer trên máy đó.",
        "verify-timeout"=>"Máy nhận không xác minh kịp tệp.",
        "authorization-expired"=>"Phiên đã hết hạn.",
        "receiver-rejected"=>"Máy nhận không xác minh được tệp.",
        "incomplete-body" or "invalid-chunk" or "invalid-offset" or "unexpected-chunk" or "invalid-complete"=>"Dữ liệu tệp không hợp lệ; đã hủy để an toàn.",
        _=>"Truyền tệp không thành công."};
    private TransferCard Add(string id,string name,bool incoming,long size,bool inGroup){
        var card=new TransferCard(id,name,incoming,size){InGroup=inGroup};
        card.AcceptCommand=new(()=>AcceptRequested?.Invoke(card),()=>card.AwaitingAccept && ready);
        card.RejectCommand=new(()=>_=RejectAsync(card),()=>card.AwaitingAccept && ready);
        card.CancelCommand=new(()=>_=CancelAsync(card),()=>card.Active && !card.AwaitingAccept && ready);
        card.OpenFolderCommand=new(()=>{var path=card.Path;if(path.Length>0)OpenFolderRequested?.Invoke(path);},()=>card.Path.Length>0);
        var bubble=!incoming && dispatching?.InGroup==inGroup ? dispatching.Bubble : BubbleFor(inGroup);
        bubble.Cards.Add(card);
        Transfers.Insert(0,card);
        // A full two-way batch can have 32 live rows in each direction.
        // Evict completed history first, never a pending decision.
        var limit=multiOffer?MaximumQueuedFiles*2:30;
        while(Transfers.Count>limit){
            var oldest=Transfers.LastOrDefault(item=>!item.Active);
            if(oldest==null && multiOffer)break;
            var removed=oldest??Transfers[^1];
            Transfers.Remove(removed);
            foreach(var batch in Bubbles)if(batch.Cards.Remove(removed))break;
        }
        if(incoming)RefreshBubbles();
        return card;
    }
    private TransferCard? Find(string id)=>Transfers.FirstOrDefault(card=>card.Id==id);
}
