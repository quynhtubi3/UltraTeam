using System.Net.WebSockets;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using ThreeTView.Support;

namespace ThreeTView.Signaling;

public sealed record Customer(string Id,string Account,string Name,long Until);
public sealed record Actor(StaffIdentity? Staff,Customer? Client,string Address,string Session="");

public sealed class SupportDesk(IDeskStore store,TimeProvider clock)
{
    private readonly SemaphoreSlim gate=new(1,1);
    private Dictionary<Guid,Job>? jobs;
    private readonly Dictionary<Guid,List<ChatLine>> chats=[];
    private readonly Dictionary<Guid,(string Key,string Nonce,string? Box,DateTimeOffset Expires,string Owner)> shares=[];
    private readonly Dictionary<int,DateTimeOffset> last=[];
    private readonly Dictionary<int,List<Review>> reviews=[];

    private void Index(Job job)
    {
        if(job.Ended is {} end && !job.Cancelled && end>last.GetValueOrDefault(job.StaffId)) last[job.StaffId]=end;
        if(job.Stars is {} stars && job.Rated is {} date)
        {
            if(!reviews.TryGetValue(job.StaffId,out var list)) reviews[job.StaffId]=list=[];
            list.Add(new(stars,job.Comment,date));
        }
    }

    public async Task<DeskView> Execute(Actor who,StaffIdentity[] online,DeskCommand c,CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if(jobs==null)
            {
                jobs=(await store.Load(token)).ToDictionary(j=>j.Id);
                foreach(var item in jobs.Values) Index(item);
            }
            var now=clock.GetUtcNow();
            DeskView Error(string message)=>new(now,[],[],[],Error:message);
            if(who.Staff==null && who.Client==null) return Error("Phiên không hợp lệ.");
            if(c.Text==null || c.Machine==null || c.Nonce==null || c.Text.Length>2000 || c.Machine.Length>128 || c.Nonce.Length>64)
                return Error("Dữ liệu quá dài.");
            var staff=who.Staff;
            bool Mine(Job job)=>staff!=null ? job.StaffId==staff.Id : job.CustomerId==who.Client!.Id;
            async Task Save(Job value)
            {
                await store.Save(value,token);
                jobs[value.Id]=value;
                Index(value);
            }
            var current=jobs.Values.Where(j=>j.Ended==null).ToArray();
            Agent[] Agents()=>online.Select(a=>{
                var active=current.FirstOrDefault(j=>j.StaffId==a.Id && j.Started!=null);
                var ratings=reviews.GetValueOrDefault(a.Id);
                return new Agent(a.Id,a.Name,ratings?.Average(r=>r.Stars)??0,ratings?.Count??0,
                    staff?.Admin==true && active!=null ? active.Requester+" · "+active.Account:null,active?.Started,
                    current.Count(j=>j.StaffId==a.Id && j.Started==null));
            }).ToArray();
            Agent? Pick()=>Agents().OrderBy(a=>a.Started!=null)
                .ThenBy(a=>a.Started??last.GetValueOrDefault(a.Id)).ThenBy(a=>a.Waiting).ThenBy(a=>a.Id).FirstOrDefault();
            if(c.Action=="admin")
                return staff?.Admin==true ? new(now,Agents(),[],[]) : Error("Không có quyền quản trị.");
            if(c.Action=="reviews")
            {
                var values=reviews.GetValueOrDefault(c.StaffId)??[];
                return new(now,[],[],[],values.OrderByDescending(r=>r.Date).Take(500).ToArray());
            }
            foreach(var id in shares.Where(x=>x.Value.Expires<=now).Select(x=>x.Key).ToArray()) shares.Remove(id);
            if(c.Action=="create" && who.Client is {} customer)
            {
                if(string.IsNullOrWhiteSpace(c.Text)) return Error("Hãy nhập nội dung cần hỗ trợ.");
                if(current.Any(j=>Mine(j))) return Error("Bạn đang có yêu cầu chưa kết thúc.");
                var agent=c.StaffId==0 ? Pick():Agents().FirstOrDefault(a=>a.Id==c.StaffId);
                if(agent==null) return Error("Nhân viên chưa trực tuyến. Vui lòng chọn lại.");
                await Save(new(Guid.NewGuid(),customer.Id,customer.Account,customer.Name,c.Text.Trim(),c.Machine,who.Address,
                    agent.Id,agent.Name,c.StaffId==0,now));
            }
            else if(c.Action is not ("sync" or "admin"))
            {
                if(!jobs.TryGetValue(c.Id,out var job)||!Mine(job)) return Error("Yêu cầu không thuộc phiên này.");
                if(c.Action=="rate" && staff==null && job.Ended!=null && job.Started!=null && job.Stars==null &&
                    c.Stars is >=1 and <=5 && c.Text.Length<=1000)
                    await Save(job with {Stars=c.Stars,Comment=c.Text.Trim(),Rated=now});
                else if(job.Ended!=null) return Error("Yêu cầu đã kết thúc.");
                else if(c.Action=="accept" && staff!=null && job.Started==null)
                {
                    if(current.Any(j=>Mine(j)&&j.Started!=null)) return Error("Hãy kết thúc phiên hiện tại trước.");
                    await Save(job with {Started=now});
                }
                else if(c.Action=="end" && (job.Started!=null || staff==null))
                {
                    await Save(job with {Ended=now,Cancelled=job.Started==null});
                    chats.Remove(job.Id); shares.Remove(job.Id);
                }
                else if(job.Started==null) return Error("Chưa tiếp nhận yêu cầu.");
                else if(c.Action=="chat" && !string.IsNullOrWhiteSpace(c.Text))
                {
                    if(!chats.TryGetValue(job.Id,out var lines)) chats[job.Id]=lines=[];
                    lines.Add(new(staff!=null,c.Text.Trim(),now));
                    if(lines.Count>200) lines.RemoveAt(0);
                }
                else if(c.Action=="share" && staff!=null && c.Text.Length>0 && c.Nonce.Length==32 && !shares.ContainsKey(job.Id))
                    shares[job.Id]=(c.Text,c.Nonce,null,now.AddSeconds(90),who.Session);
                else if(c.Action=="answer" && staff==null && shares.TryGetValue(job.Id,out var q) && q.Nonce==c.Nonce && q.Box==null)
                {
                    if(c.Text.Length==0) shares.Remove(job.Id);
                    else shares[job.Id]=(q.Key,q.Nonce,c.Text,now.AddSeconds(20),q.Owner);
                }
                else return Error("Thao tác không còn phù hợp với phiên.");
            }
            current=jobs.Values.Where(j=>j.Ended==null).ToArray();
            // Redistribute only automatic jobs that have not been accepted.
            foreach(var stale in current.Where(j=>j.Automatic && j.Started==null && !online.Any(a=>a.Id==j.StaffId)).ToArray())
            {
                var replacement=Pick();
                if(replacement==null) break;
                await Save(stale with {StaffId=replacement.Id,StaffName=replacement.Name});
                current=jobs.Values.Where(j=>j.Ended==null).ToArray();
            }
            var mine=current.Where(Mine).OrderBy(j=>j.Requested).ToList();
            if(staff==null && mine.Count==0)
            {
                var recent=jobs.Values.Where(j=>Mine(j)&&j.Started!=null&&j.Ended!=null&&j.Stars==null).MaxBy(j=>j.Ended);
                if(recent!=null) mine.Add(recent);
            }
            var chat=mine.FirstOrDefault(j=>j.Started!=null && j.Ended==null);
            var activeId=chat?.Id??Guid.Empty;
            var share=shares.GetValueOrDefault(activeId);
            var deliver=staff!=null && share.Box!=null && c.Nonce==share.Nonce && share.Owner==who.Session;
            if(deliver) shares.Remove(activeId);
            return new(now,Agents(),mine.ToArray(),chats.GetValueOrDefault(activeId)?.ToArray()??[],
                ShareKey:staff==null&&share.Box==null?share.Key:null,ShareBox:deliver?share.Box:null,ShareNonce:share.Nonce);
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
            new SqlDeskStore(config.GetConnectionString("SupportHistory")??config.GetConnectionString("DefaultConnection")!);
        desk=new SupportDesk(storage,clock);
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
        cmd.CommandText=@"IF ISNULL(HAS_PERMS_BY_NAME('dbo.ThreeTSupportHistory','OBJECT','INSERT'),0)<>1 OR
            ISNULL(HAS_PERMS_BY_NAME('dbo.ThreeTSupportHistory','OBJECT','UPDATE'),0)<>1
            THROW 51000,'History permissions missing',1;
            SELECT TOP (0) RequestId,StaffId,RequestedUtc,StartedUtc,EndedUtc,DurationSeconds,Stars,Comment,Payload FROM dbo.ThreeTSupportHistory";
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
