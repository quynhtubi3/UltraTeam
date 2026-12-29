using System.Net.WebSockets;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using ThreeTView.Support;

namespace ThreeTView.Signaling;

public sealed record Customer(string Id,string Account,string Name,long Until,string Source="3TCloud",string? AccountCode=null,string? CloudDatabase=null);
public sealed record Actor(StaffIdentity? Staff,Customer? Client,string Address,string Session="");

public sealed partial class SupportDesk(IDeskStore store,TimeProvider clock,string? avatarRoot=null)
{
    private readonly Dictionary<int,string?> avatars=[];
    private string? Avatar(int id){
        if(avatars.TryGetValue(id,out var image))return image;
        if(avatarRoot!=null && File.Exists(Path.Combine(avatarRoot,id+".jpg")))image=Convert.ToBase64String(File.ReadAllBytes(Path.Combine(avatarRoot,id+".jpg")));
        return avatars[id]=image;
    }
    private readonly SemaphoreSlim gate=new(1,1);
    private Dictionary<Guid,Job>? jobs;
    private readonly Dictionary<(Guid Job,int Staff),int> staffReads=[];
    private readonly HashSet<int> multi=[];
    private readonly Dictionary<Guid,PickupOffer> pickups=[];
    private readonly Dictionary<(Guid Job,int Staff),MediaOffer> media=[];
    private readonly Dictionary<Guid,List<ChatLine>> chats=[];
    // Position 1 is the request, followed by the full transcript, not the 200-line window.
    private readonly Dictionary<Guid,(int Customer,int Staff)> seen=[];
    private readonly Dictionary<(Guid Job,int Staff),(string Key,string Nonce,string? Box,DateTimeOffset Expires,string Owner,string Sender)> shares=[];
    private readonly Dictionary<int,List<Review>> reviews=[];
    private long ratingRevision;

    private void Index(Job job)
    {
        if(job.Stars is {} stars && job.Rated is {} date)
        {
            if(!reviews.TryGetValue(job.StaffId,out var list)) reviews[job.StaffId]=list=[];
            list.Add(new(stars,job.Comment,date));
            ratingRevision++;
        }
    }

    public async Task<DeskView> Execute(Actor who,StaffIdentity[] online,DeskCommand c,CancellationToken token)
    {
        if(c.Action is "history" or "transcript" or "reports" or "classify")
        {
            var time=clock.GetUtcNow();
            DeskView Fail(string error)=>new(time,[],[],[],Error:error);
            if(store is not SqlDeskStore sql || (who.Staff==null && who.Client==null))
                return Fail("Lịch sử chưa khả dụng.");
            try
            {
                if(c.Action=="classify"){
                    if(who.Staff==null || c.Id==Guid.Empty || c.CategoryId is <=0)return Fail("Không có quyền phân loại.");
                    return await sql.Classify(who.Staff.Id,c,time,token);
                }
                if(c.Action!="reports"){
                    var page=await sql.History(who,c,time,token);
                    if(who.Client==null || page.History is not {Length:>0} history)return page;
                    // Only send a photo once per staff member on this authorized page.
                    await gate.WaitAsync(token);
                    try{
                        return page with {Agents=history.Select(r=>r.FinalStaffId).Where(id=>id>0).Distinct()
                            .Select(id=>new Agent(id,"",0,0,null,null,0,Avatar(id))).ToArray()};
                    }finally{gate.Release();}
                }
                if(who.Staff==null)return Fail("Không có quyền truy cập.");
                var people=await sql.Reports(who.Staff.Id,c.StaffId,token);
                await gate.WaitAsync(token);
                try
                {
                    return new(time,people.Select(p=>{
                        var scores=reviews.GetValueOrDefault(p.Id);
                        return p with {Avatar=Avatar(p.Id),Votes=scores?.Count??0,Average=scores?.Average(r=>r.Stars)??0};
                    }).ToArray(),[],[]);
                }
                finally{gate.Release();}
            }
            catch(Exception e) when(e is Microsoft.Data.SqlClient.SqlException or JsonException or InvalidDataException)
            {return Fail("Không tải được dữ liệu trò chuyện.");}
        }
        await gate.WaitAsync(token);
        try
        {
            if(jobs==null)
            {
                jobs=(await store.Load(token)).ToDictionary(j=>j.Id);
                foreach(var item in jobs.Values){Index(item);if(item.Ended==null && item.Transcript!=null)chats[item.Id]=item.Transcript.TakeLast(200).ToList();}
            }
            var now=clock.GetUtcNow();
            DeskView Error(string message)=>new(now,[],[],[],Error:message);
            if(who.Staff==null && who.Client==null) return Error("Phiên không hợp lệ.");
            if(c.Action=="avatar" && who.Staff is {} owner && avatarRoot!=null){
                if(c.Text==null||c.Text.Length>24000)return Error("Ảnh quá lớn.");
                byte[] photo;
                try{photo=Convert.FromBase64String(c.Text);}catch(FormatException){return Error("Ảnh không hợp lệ.");}
                if(photo.Length<4||photo[0]!=255||photo[1]!=216||photo[^2]!=255||photo[^1]!=217)return Error("Ảnh không hợp lệ.");
                Directory.CreateDirectory(avatarRoot);
                var path=Path.Combine(avatarRoot,owner.Id+".jpg");
                await File.WriteAllBytesAsync(path+".tmp",photo,token);
                File.Move(path+".tmp",path,true);avatars[owner.Id]=c.Text;
                return new(now,[],[],[]);
            }
            if(c.Text==null || c.Machine==null || c.Nonce==null || c.Text.Length>2000 || c.Machine.Length>128 || c.Nonce.Length>64)
                return Error("Dữ liệu quá dài.");
            var staff=who.Staff;
            static bool SharedWaiting(Job j)=>j.Automatic && j.Started==null && j.Ended==null;
            static bool Eligible(Job j,int id)=>SharedWaiting(j)
                ? j.Declines?.Any(d=>d.StaffId==id)!=true
                : j.StaffId==id || j.Members?.Any(m=>m.Id==id)==true;
            bool Mine(Job job)=>staff!=null ? Eligible(job,staff.Id) : job.CustomerId==who.Client!.Id;
            async Task Save(Job value)
            {
                await store.Save(value,token);
                if(value.Ended!=null && store is SqlDeskStore sql && sql.AwaitingLicense(value.Id)){
                    jobs.Remove(value.Id);
                    return;
                }
                jobs[value.Id]=store is SqlDeskStore && value.Ended!=null?value with {Transcript=null}:value;
                Index(value);
            }
            var current=jobs.Values.Where(j=>j.Ended==null).ToArray();
            multi.RemoveWhere(id=>!online.Any(a=>a.Id==id));
            if(staff!=null && c.FocusJob.HasValue)multi.Add(staff.Id);
            bool Available(int id)=>online.Any(a=>a.Id==id)&&(multi.Contains(id)||!current.Any(j=>j.Started!=null&&Eligible(j,id)));
            // Revoke a pending transfer as soon as the roster observes an unavailable recipient.
            // Persist the revocation so reconnecting or restarting cannot revive the invitation.
            async Task CleanTransfers(){
                for(int i=0;i<current.Length;i++){
                    var item=current[i];
                    if(item.Invite==0||Available(item.Invite))continue;
                    var cleared=item with {Invite=0,Inviter=0};
                    await Save(cleared);
                    current[i]=cleared;
                }
            }
            await CleanTransfers();
            void CleanPickups(){
                foreach(var p in pickups.Values.ToArray())
                    if(!Available(p.StaffId)||!jobs.TryGetValue(p.RequestId,out var item)||item.Started!=null||item.Ended!=null)
                        pickups.Remove(p.RequestId);
            }
            CleanPickups();
            Agent[] Agents()=>online.Select(a=>{
                var active=current.FirstOrDefault(j=>Eligible(j,a.Id) && j.Started!=null);
                var ratings=reviews.GetValueOrDefault(a.Id);
                return new Agent(a.Id,a.Name,ratings?.Average(r=>r.Stars)??0,ratings?.Count??0,
                    staff?.Admin==true && active!=null ? active.Requester+" · "+active.Account:null,active?.Members?.FirstOrDefault(m=>m.Id==a.Id)?.Joined??active?.Started,
                    current.Count(j=>!j.Automatic && j.StaffId==a.Id && j.Started==null),Avatar(a.Id));
            }).ToArray();

            if(c.Action=="admin")
                return staff?.Admin==true ? new(now,Agents(),[],[]) : Error("Không có quyền quản trị.");
            if(c.Action=="reviews")
            {
                var values=reviews.GetValueOrDefault(c.StaffId)??[];
                return new(now,[],[],[],values.OrderByDescending(r=>r.Date).Take(500).ToArray());
            }
            foreach(var id in media.Where(x=>x.Value.Until<=now).Select(x=>x.Key).ToArray()){
                if(media[id].Challenge!=null)shares.Remove(id);
                media.Remove(id);
            }
            foreach(var id in shares.Where(x=>x.Value.Expires<=now).Select(x=>x.Key).ToArray()) shares.Remove(id);
            if(c.Action=="pickup"){
                if(staff==null||!jobs.TryGetValue(c.Id,out var waiting)||waiting.Started!=null||waiting.Ended!=null||
                    waiting.Cancelled||waiting.Automatic||Mine(waiting)||!Available(staff.Id))
                    return Error("Không thể yêu cầu tiếp nhận lúc này.");
                if(!pickups.TryAdd(c.Id,new(c.Id,staff.Id,Guid.NewGuid(),now)))
                    return Error("Đang đợi tiếp nhận từ nhân viên khác");
            }
            else if(c.Action is "approvePickup" or "rejectPickup"){
                if(staff!=null||!jobs.TryGetValue(c.Id,out var pending)||!Mine(pending)||
                    !pickups.TryGetValue(c.Id,out var offer)||offer.Token!=c.OfferId)
                    return Error("Đề nghị tiếp nhận không còn hiệu lực.");
                var applicant=online.First(a=>a.Id==offer.StaffId);
                var approved=c.Action=="approvePickup";
                pending=pending with {PickupHistory=[..pending.PickupHistory??[],new PickupDecision(applicant.Id,applicant.Name,approved,now)]};
                if(approved)pending=pending with {Started=now,StaffId=applicant.Id,StaffName=applicant.Name,
                    Members=[new Member(applicant.Id,applicant.Name,now)]};
                await Save(pending);
                pickups.Remove(c.Id);
            }
            else if(c.Action=="create" && who.Client is {} customer)
            {
                if(string.IsNullOrWhiteSpace(c.Text)) return Error("Hãy nhập nội dung cần hỗ trợ.");
                if(current.Any(j=>Mine(j))) return Error("Bạn đang có yêu cầu chưa kết thúc.");
                bool shared=c.StaffId==0;
                var agent=shared?null:online.FirstOrDefault(a=>a.Id==c.StaffId);
                if(online.Length==0 || (!shared && agent==null))return Error("Nhân viên chưa trực tuyến. Vui lòng chọn lại.");
                await Save(new(Guid.NewGuid(),customer.Id,customer.Account,customer.Name,c.Text.Trim(),c.Machine,who.Address,
                    c.StaffId,agent?.Name??"hỗ trợ viên",shared,now,Source:customer.Source=="3TSoft"?"3TSoft":"3TCloud",
                    AccountCode:customer.AccountCode?.Trim()??"",CloudDatabase:customer.CloudDatabase?.Trim()??""));
            }
            else if(c.Action is not ("sync" or "admin"))
            {
                if(!jobs.TryGetValue(c.Id,out var job)||(!Mine(job)&&!(staff!=null&&job.Invite==staff.Id&&c.Action is "accept" or "decline")))
                    return Error(staff!=null && c.Action is "accept" or "decline"
                        ?"Yêu cầu không còn trong hàng chờ của bạn.":"Yêu cầu không thuộc phiên này.");
                if(c.Action=="rate")
                {
                    if(staff!=null || job.Ended==null || job.Started==null || job.Cancelled ||
                        c.Stars is <1 or >5 || c.Text.Length>1000)
                        return Error("Không thể đánh giá phiên này.");
                    var comment=c.Text.Trim();
                    // A reply can get lost after commit. A retry must never add a second vote.
                    if(job.Stars!=null){
                        if(job.Stars!=c.Stars || job.Comment!=comment)return Error("Phiên đã có đánh giá khác.");
                    }else{
                        try{await Save(job with {Stars=c.Stars,Comment=comment,Rated=now});}
                        catch(Microsoft.Data.SqlClient.SqlException ex){
                            return Error($"Không thể lưu đánh giá (SQL {ex.Number}). Vui lòng thử lại.");
                        }
                        catch(InvalidOperationException){
                            return Error("Chưa xác nhận được bản ghi đánh giá của phiên này.");
                        }
                        if(!jobs.ContainsKey(job.Id))return Error("Phiên đang chờ đối soát bản quyền.");
                    }
                }
                else if(job.Ended!=null) return Error("Yêu cầu đã kết thúc.");
                else if(c.Action=="transfer" && staff!=null && job.Started!=null){
                    if(job.Members?.Length>=4||Eligible(job,c.StaffId)||!Available(c.StaffId))return Error("Nhân viên không sẵn sàng hoặc nhóm đã đủ 4 người.");
                    if(job.Invite!=0 && online.Any(a=>a.Id==job.Invite))return Error("Đang chờ phản hồi lời mời trước.");
                    await Save(job with {Invite=c.StaffId,Inviter=staff.Id});
                }
                else if(staff!=null && job.Invite==staff.Id && job.Started!=null && c.Action is "accept" or "decline"){
                    if(c.Action=="decline")await Save(job with {Invite=0,Inviter=0});
                    else{
                        var next=online.FirstOrDefault(a=>a.Id==staff.Id);
                        if(next==null||!c.FocusJob.HasValue&&current.Any(j=>Mine(j)&&j.Started!=null))return Error("Nhân viên đang bận.");
                        var members=job.Members??[new Member(job.StaffId,job.StaffName,job.Started.Value)];
                        var from=members.First(m=>m.Id==job.Inviter);
                        await Save(job with {Invite=0,Inviter=0,StaffId=next.Id,StaffName=next.Name,
                            Members=[..members,new Member(next.Id,next.Name,now,from.Name)]});
                        foreach(var k in media.Keys.Where(k=>k.Job==job.Id).ToArray())if(media.Remove(k,out var oldOffer)&&oldOffer.Challenge!=null)shares.Remove(k);
                    }
                }
                else if(c.Action=="decline")
                {
                    if(staff==null || job.Started!=null) return Error("Chỉ có thể từ chối yêu cầu đang chờ.");
                    var reason=c.Text.Trim();
                    if(reason.Length is 0 or >1000) return Error("Vui lòng nhập lý do từ chối từ 1 đến 1000 ký tự.");
                    string note="Từ chối hỗ trợ với lý do: "+reason;
                    if(SharedWaiting(job))
                    {
                        // Dismiss only this staff member's copy, keeping the original request open.
                        await Save(job with {StaffId=0,StaffName="hỗ trợ viên",
                            Declines=[..job.Declines??[],new StaffDecline(staff.Id,now,note)]});
                    }
                    else await Save(job with {Ended=now,Cancelled=true,OriginalContent=job.Content,Content=note});
                }
                else if(c.Action=="accept" && staff!=null && job.Started==null)
                {
                    if(!c.FocusJob.HasValue&&current.Any(j=>Mine(j)&&j.Started!=null)) return Error("Hãy kết thúc phiên hiện tại trước.");
                    var assignee=online.FirstOrDefault(a=>a.Id==staff.Id);
                    if(assignee==null)return Error("Phiên nhân viên không còn trực tuyến.");
                    await Save(job with {Started=now,StaffId=staff.Id,StaffName=assignee.Name,Members=[new Member(staff.Id,assignee.Name,now)]});
                }
                else if(c.Action=="end" && (job.Started!=null || staff==null))
                {
                    await Save(job with {Ended=now,Invite=0,Inviter=0,Cancelled=job.Started==null});
                    foreach(var k in media.Keys.Where(k=>k.Job==job.Id).ToArray())media.Remove(k);
                    foreach(var k in shares.Keys.Where(k=>k.Job==job.Id).ToArray())shares.Remove(k);
                    chats.Remove(job.Id);seen.Remove(job.Id);
                    foreach(var k in staffReads.Keys.Where(k=>k.Job==job.Id).ToArray())staffReads.Remove(k);
                }
                else if(job.Started==null) return Error("Chưa tiếp nhận yêu cầu.");
                else if(c.Action=="chat" && !string.IsNullOrWhiteSpace(c.Text))
                {
                    if(!chats.TryGetValue(job.Id,out var lines)) chats[job.Id]=lines=[];
                    var line=new ChatLine(staff!=null,c.Text.Trim(),now,staff?.Id??0,staff?.Name??job.Requester);
                    await Save(job with {Transcript=[..job.Transcript??[],line]});
                    lines.Add(line);
                    if(lines.Count>200) lines.RemoveAt(0);
                }
                else if(c.Action=="media" && staff==null && c.OfferId!=Guid.Empty &&
                    (c.StaffId==job.StaffId || c.StaffId==0 && job.Members is {Length:>1}) &&
                    !shares.Any(p=>p.Key.Job==job.Id&&p.Value.Box==null)&&!media.Keys.Any(k=>k.Job==job.Id)){
                    var ids=c.StaffId==0?job.Members!.Select(m=>m.Id).Distinct().ToArray():new[]{job.StaffId};
                    foreach(var id in ids)media[(job.Id,id)]=new(c.OfferId,id,c.WithAudio,now.AddSeconds(90),GroupInvite:c.StaffId==0);
                }
                else if(c.Action=="cancel-media"){
                    foreach(var k in media.Where(p=>p.Key.Job==job.Id&&p.Value.Token==c.OfferId&&
                        (staff==null||staff.Id==p.Key.Staff)).Select(p=>p.Key).ToArray()){
                        if(media[k].Challenge!=null)shares.Remove(k);
                        media.Remove(k);
                    }
                }
                else if(c.Action=="share" && staff!=null && c.Text.Length>0 && c.Nonce.Length==32 &&
                    !shares.ContainsKey((job.Id,staff.Id))&&!shares.Any(p=>p.Key.Job==job.Id&&p.Value.Nonce==c.Nonce)){
                    var k=(job.Id,staff.Id);
                    if(c.OfferId!=Guid.Empty){
                        if(!media.TryGetValue(k,out var offer)||offer.Token!=c.OfferId||offer.Challenge!=null||
                            !Eligible(job,staff.Id))return Error("Lời mời không còn hiệu lực.");
                        media[k]=offer with {Challenge=c.Nonce};
                    }else if(media.Keys.Any(m=>m.Job==job.Id)||shares.Keys.Any(m=>m.Job==job.Id))
                        return Error("Vui lòng trả lời lời mời trong chat.");
                    shares[k]=(c.Text,c.Nonce,null,now.AddSeconds(90),who.Session,staff.Name);
                }
                else if(c.Action=="answer" && staff==null){
                    var k=shares.FirstOrDefault(p=>p.Key.Job==job.Id&&p.Value.Nonce==c.Nonce&&p.Value.Box==null).Key;
                    if(k.Job!=job.Id||!shares.TryGetValue(k,out var q))return Error("Lời mời không còn hiệu lực.");
                    media.Remove(k);
                    if(c.Text.Length==0)shares.Remove(k);
                    else shares[k]=(q.Key,q.Nonce,c.Text,now.AddSeconds(20),q.Owner,q.Sender);
                }
                else return Error("Thao tác không còn phù hợp với phiên.");
            }
            current=jobs.Values.Where(j=>j.Ended==null).ToArray();
            await CleanTransfers();
            CleanPickups();
            var mine=current.Where(Mine).OrderBy(j=>j.Automatic).ThenBy(j=>j.Requested).ToList();
            // Only signal the outcome to the requesting customer, never the staff's internal notes.
            if(staff==null && mine.Count==0 && c.Action=="sync" && jobs.TryGetValue(c.Id,out var previous)
                && Mine(previous) && previous.Cancelled && previous.OriginalContent!=null)
                return new(now,Agents(),[],[],Declined:true);
            if(staff==null && mine.Count==0)
            {
                var recent=jobs.Values.Where(j=>Mine(j)&&j.Started!=null&&j.Ended!=null&&j.Stars==null).MaxBy(j=>j.Ended);
                if(recent!=null) mine.Add(recent);
            }
            var open=mine.Where(j=>j.Started!=null && j.Ended==null);
            var chat=(staff!=null && c.FocusJob is Guid focus?open.FirstOrDefault(j=>j.Id==focus):null)??open.FirstOrDefault();
            var activeId=chat?.Id??Guid.Empty;
            var last=chat==null?0:1+(chat.Transcript?.Length??0);
            // A switch may acknowledge the old pane while requesting the next pane.
            var viewed=staff!=null&&c.FocusJob.HasValue?open.FirstOrDefault(j=>j.Id==c.ReadJob):chat;
            if(c.Action=="sync" && viewed!=null && c.ReadJob==viewed.Id && c.ReadThrough>0 &&
                c.ReadThrough<=1+(viewed.Transcript?.Length??0)){
                var receipt=seen.GetValueOrDefault(viewed.Id);
                if(staff==null)receipt.Customer=Math.Max(receipt.Customer,c.ReadThrough);
                else {
                    receipt.Staff=Math.Max(receipt.Staff,c.ReadThrough);
                    var reader=(viewed.Id,staff.Id);
                    staffReads[reader]=Math.Max(staffReads.GetValueOrDefault(reader),c.ReadThrough);
                }
                seen[viewed.Id]=receipt;
            }
            var read=seen.GetValueOrDefault(activeId);
            // Serialize customer handshakes by arrival. Replies remain private to each accepting session.
            var route=staff!=null?(activeId,staff.Id):shares.Where(p=>p.Key.Job==activeId&&p.Value.Box==null)
                .OrderBy(p=>p.Value.Expires).Select(p=>p.Key).FirstOrDefault();
            var pendingMedia=media.GetValueOrDefault(route);
            if(staff==null&&route==default)pendingMedia=media.FirstOrDefault(p=>p.Key.Job==activeId).Value;
            var share=shares.GetValueOrDefault(route);
            var deliver=staff!=null && share.Box!=null && c.Nonce==share.Nonce && share.Owner==who.Session;
            if(deliver) shares.Remove(route);
            // Never expose decline notes or machine details to the shared queue.
            var visible=mine.Select(j=>staff!=null && SharedWaiting(j)
                ? j with {StaffId=0,StaffName="",CustomerId="",Machine="",Address="",Declines=null}
                : j with {Declines=null}).ToArray();
            if(staff!=null)visible=[..visible,..current.Where(j=>j.Invite==staff.Id).Select(j=>j with {Started=null,Automatic=false,Machine="",Address="",Declines=null,Transcript=null})];
            int Unread(Job item){
                if(staff==null||item.Started==null||item.Ended!=null||item.Transcript==null)return 0;
                var start=Math.Max(0,staffReads.GetValueOrDefault((item.Id,staff.Id))-1);
                return item.Transcript.Skip(start).Count(l=>l.SenderId!=staff.Id&&!l.Text.StartsWith("⟦3TVR1:",StringComparison.Ordinal));
            }
            visible=visible.Select(j=>j with {Unread=Unread(j),PickupHistory=staff!=null&&j.Started==null?null:j.PickupHistory,Transcript=null,CloudDatabase="",AccountCode=""}).ToArray();
            // Read-only cards are separate from actionable jobs and notifications.
            Job[]? others=staff==null?null:current
                .Where(j=>!j.Automatic && j.Started==null && !j.Cancelled && !Mine(j) && j.Invite!=staff.Id)
                .Select(j=>new Job(j.Id,"","",j.Requester,j.Content,"","",j.StaffId,j.StaffName,false,j.Requested,Source:j.Source))
                .ToArray();
            return new(now,Agents(),visible,chats.GetValueOrDefault(activeId)?.ToArray()??[],
                ShareKey:staff==null&&share.Box==null?share.Key:null,ShareBox:deliver?share.Box:null,ShareNonce:share.Nonce,Self:staff?.Id??0,ShareBy:share.Sender,RatingRevision:ratingRevision,RatedRequest:c.Action=="rate"?c.Id:null,
                Pickups:staff==null?mine.Where(j=>pickups.ContainsKey(j.Id)).Select(j=>pickups[j.Id]).ToArray()
                    :pickups.Values.Select(p=>p with {Token=Guid.Empty}).ToArray(),
                FocusJob:staff!=null&&c.FocusJob.HasValue?activeId:null,OtherWaiting:others,Media:pendingMedia,LastSequence:last,PeerReadThrough:staff==null?read.Staff:read.Customer);
        }
        finally { gate.Release(); }
    }
}

public sealed partial class SupportDirectory
{
    private SupportDesk? desk;
    private byte[]? signingKey;
    internal void ConfigureDesk(string file)
    {
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file)).Build();
        if(config["SupportDesk:SigningKey"] is not {Length:>0} key) return;
        signingKey=Convert.FromBase64String(key);
        if(signingKey.Length<32) throw new InvalidDataException("SupportDesk key length");
        IDeskStore storage=config["SupportDesk:Folder"] is {Length:>0} folder ?
            new FileDeskStore(Path.GetFullPath(folder)) :
            new SqlDeskStore(config.GetConnectionString("SupportHistory")??config.GetConnectionString("DefaultConnection")!,Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!,"desk-pending"));
        desk=new SupportDesk(storage,clock,Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!,"staff-avatars"));
    }
    internal static async Task CheckDesk(string file,CancellationToken ct)
    {
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file)).Build();
        if(Convert.FromBase64String(config["SupportDesk:SigningKey"]??"").Length<32)
            throw new InvalidDataException("Missing signing key");
        if(config["SupportDesk:Folder"] is {Length:>0} folder)
        {
            await new FileDeskStore(folder).Load(ct);
            using var probe=new FileStream(Path.Combine(folder,Path.GetRandomFileName()),FileMode.CreateNew,
                FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose);
            return;
        }
        using var db=new Microsoft.Data.SqlClient.SqlConnection(config.GetConnectionString("SupportHistory")??config.GetConnectionString("DefaultConnection"));
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        var pending=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!,"desk-pending");
        Directory.CreateDirectory(pending);
        using var writable=new FileStream(Path.Combine(pending,Path.GetRandomFileName()),FileMode.CreateNew,
            FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose);
        cmd.CommandText=@"SELECT TOP (0) UserID,Parent,Fullname,Username,IsBanned FROM dbo.Users;
            SELECT TOP (0) CustomerCommentID,Transcript FROM dbo.CustomerCommentChats;
            SELECT TOP (0) Id,AccountCode FROM dbo.Customers;
            SELECT TOP (0) CustomerID,AccountCode,CloudDatabaseName FROM dbo.Licenses;
            SELECT TOP (0) Id,CustomerID,UserID,Subject,Detail,CommentDate,SupportClientId,SupportStaffName,SupportFinal,SupportRated,SupportRequestId,SupportSource,SupportRequester,SupportLogin,
            SupportRequested,SupportStarted,SupportEnded,SupportSeconds,SupportStars,SupportComment,SupportFrom,SupportMachine,SupportAddress FROM dbo.CustomerComments;
            IF ISNULL(HAS_PERMS_BY_NAME('dbo.CustomerCommentChats','OBJECT','INSERT'),0)<>1
            THROW 51002,'CustomerCommentChats insert permission missing',1;
            IF ISNULL(HAS_PERMS_BY_NAME('dbo.CustomerComments','OBJECT','INSERT'),0)<>1 OR ISNULL(HAS_PERMS_BY_NAME('dbo.CustomerComments','OBJECT','UPDATE'),0)<>1
            THROW 51001,'CustomerComments permissions missing',1;";
        await cmd.ExecuteNonQueryAsync(ct);
    }
    internal bool DeskEnabled=>desk!=null;

    private Actor? Resolve(string proof,string ip)
    {
        if(proof.StartsWith("staff:",StringComparison.Ordinal))
        {
            lock(sync)
            {
                Expire();
                if(proof.Length!=70)return null;
                var hash=Convert.FromHexString(proof[6..]);
                var item=sessions.FirstOrDefault(p=>p.Value.Owner!=null &&
                    CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes("desk:"+p.Key)),
                        hash));
                return item.Value==null?null:new(item.Value.User,null,ip,proof);
            }
        }
        var pair=proof.Split('.');
        if(pair.Length!=2 || !CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(signingKey!,
            Encoding.ASCII.GetBytes(pair[0])),Convert.FromBase64String(pair[1]))) return null;
        var customer=JsonSerializer.Deserialize<Customer>(Convert.FromBase64String(pair[0]));
        if(customer==null || string.IsNullOrWhiteSpace(customer.Id) || customer.Until<=clock.GetUtcNow().ToUnixTimeSeconds())return null;
        return new(null,customer,ip);
    }

    private async Task RunDesk(WebSocket ws,string ip,CancellationToken token)
    {
        if(desk==null) {await Send(ws,new {error="Máy chủ chưa cấu hình yêu cầu hỗ trợ."},token);return;}
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(10000);
        var proof=Json.Text(await Json.Receive(ws,timeout.Token),"proof",4096);
        while(true)
        {
            timeout.CancelAfter(60000);
            var request=(await Json.Receive(ws,timeout.Token)).Deserialize<DeskCommand>(Json.Options);
            var actor=Resolve(proof,ip);
            if(actor==null || request==null){await Send(ws,new {error="Phiên đã hết hạn. Vui lòng mở lại từ ứng dụng."},token);return;}
            StaffIdentity[] roster;
            lock(sync)
            {
                Expire();
                roster=sessions.Values.Where(e=>e.Owner!=null).Select(e=>e.User).DistinctBy(u=>u.Id)
                    .Select(u=>u with {Name=u.Name+" · "+aliases[u.Id]}).ToArray();
            }
            await Send(ws,await desk.Execute(actor,roster,request,timeout.Token),token);
            await Task.Delay(100,token);
        }
    }
}
