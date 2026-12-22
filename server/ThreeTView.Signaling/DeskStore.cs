using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using ThreeTView.Support;

namespace ThreeTView.Signaling;

public interface IDeskStore
{
    Task<List<Job>> Load(CancellationToken ct);
    Task Save(Job job,CancellationToken ct);
}

public sealed class FileDeskStore(string folder) : IDeskStore
{
    public async Task<List<Job>> Load(CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var jobs = new List<Job>();
        foreach(var path in Directory.EnumerateFiles(folder,"*.json"))
            jobs.Add(JsonSerializer.Deserialize<Job>(await File.ReadAllTextAsync(path,ct)) ?? throw new InvalidDataException());
        return jobs;
    }

    public async Task Save(Job j,CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,j.Id.ToString("N")+".json");
        await File.WriteAllTextAsync(path+".tmp",JsonSerializer.Serialize(j),ct);
        File.Move(path+".tmp",path,true);
    }
}

internal sealed partial class SqlDeskStore(string cs,string pendingFolder) : IDeskStore
{
    private readonly FileDeskStore pending=new(pendingFolder);
    private string PathFor(Guid id)=>Path.Combine(pendingFolder,id.ToString("N")+".json");
    internal bool AwaitingLicense(Guid id)=>File.Exists(PathFor(id));
    private void Forget(Guid id){
        try{File.Delete(PathFor(id));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            Console.Error.WriteLine("Pending desk cleanup failed.");
        }
    }
    internal static string ShortSubject(string value){
        if(value.Length<=300)return value;
        var length=char.IsHighSurrogate(value[298])?298:299;
        return value[..length]+"…";
    }
    public async Task<List<Job>> Load(CancellationToken ct)
    {
        using var db=new SqlConnection(cs);
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        // A completed request has one final staff member. Never load transcripts for statistics.
        cmd.CommandText=@"SELECT SupportRequestId,UserID,SupportStars,SupportComment,
            COALESCE(SupportRated,SupportEnded,TODATETIMEOFFSET(CommentDate,'+07:00')),
            SupportClientId,SupportStaffName,SupportRequested,SupportStarted,SupportEnded,SupportLogin,SupportRequester,Subject
            FROM dbo.CustomerComments WHERE SupportRequestId IS NOT NULL
            AND (SupportStars BETWEEN 1 AND 5 OR (SupportFinal=1 AND SupportStars IS NULL AND SupportClientId IS NOT NULL))";
        var result=new Dictionary<Guid,Job>();
        using(var rows=await cmd.ExecuteReaderAsync(ct)){
            while(await rows.ReadAsync(ct)){
                var id=rows.GetGuid(0);
                string Text(int n)=>rows.IsDBNull(n)?"":rows.GetString(n);
                var date=rows.GetDateTimeOffset(4);
                int? stars=rows.IsDBNull(2)?null:Convert.ToInt32(rows[2]);
                var client=Text(5);
                if(stars==null && (client.Length==0||rows.IsDBNull(8)))continue;
                result[id]=new(id,client,Text(10),Text(11),Text(12),"","",rows.GetInt32(1),Text(6),false,
                    rows.IsDBNull(7)?date:rows.GetDateTimeOffset(7),rows.IsDBNull(8)?null:rows.GetDateTimeOffset(8),
                    rows.IsDBNull(9)?date:rows.GetDateTimeOffset(9),stars,Text(3),stars==null?null:date);
            }
        }
        foreach(var active in await pending.Load(ct)){
            using var check=db.CreateCommand();
            check.CommandText="SELECT TOP 1 1 FROM dbo.CustomerComments WHERE SupportRequestId=@id";
            check.Parameters.AddWithValue("@id",active.Id);
            if(result.ContainsKey(active.Id)||await check.ExecuteScalarAsync(ct)!=null){Forget(active.Id);continue;}
            if(active.Ended!=null){
                await Save(active,ct);
                if(AwaitingLicense(active.Id)||active.Started==null)continue;
            }
            result[active.Id]=active;
        }
        return result.Values.ToList();
    }

    public async Task Save(Job j,CancellationToken ct)
    {
        if(j.Ended==null){await pending.Save(j,ct);return;}
        if(j.StaffId<=0){Forget(j.Id);return;}
        using var db=new SqlConnection(cs);
        await db.OpenAsync(ct);
        if(j.Stars is {} rating){
            using var rate=db.CreateCommand();
            rate.CommandText=@"UPDATE dbo.CustomerComments SET SupportStars=@stars,SupportComment=@comment,
                SupportRated=@rated,Detail=COALESCE(CONVERT(nvarchar(max),Detail),N'')+@note
                WHERE SupportRequestId=@id AND UserID=@staff AND SupportClientId=@client AND SupportFinal=1 AND SupportStars IS NULL;
                SELECT COUNT(*) FROM dbo.CustomerComments
                WHERE SupportRequestId=@id AND UserID=@staff AND SupportClientId=@client AND SupportFinal=1
                  AND SupportStars=@stars AND CONVERT(varbinary(max),SupportComment)=CONVERT(varbinary(max),@comment)
                  AND SupportRated IS NOT NULL;";
            rate.Parameters.AddWithValue("@id",j.Id);
            rate.Parameters.AddWithValue("@staff",j.StaffId);
            rate.Parameters.AddWithValue("@client",j.CustomerId);
            rate.Parameters.AddWithValue("@stars",rating);
            rate.Parameters.AddWithValue("@comment",j.Comment);
            rate.Parameters.AddWithValue("@rated",j.Rated??DateTimeOffset.UtcNow);
            rate.Parameters.AddWithValue("@note","<p>"+System.Net.WebUtility.HtmlEncode($"Đánh giá: {rating}/5 · {j.Comment}")+"</p>");
            if(await rate.ExecuteScalarAsync(ct) is not 1)throw new InvalidOperationException("Rating target unavailable");
            return;
        }
        using var transaction=db.BeginTransaction();
        if(j.Ended is {} ended && j.StaffId>0 && j.Source=="3TCloud" && !string.IsNullOrWhiteSpace(j.AccountCode) && !string.IsNullOrWhiteSpace(j.CloudDatabase)){
            using var resolve=db.CreateCommand();
            resolve.Transaction=transaction;
            resolve.CommandText=@"SELECT MIN(c.Id) FROM dbo.Customers c
                JOIN dbo.Licenses l ON l.CustomerID=c.Id
                WHERE c.AccountCode=@code AND l.CloudDatabaseName=@db
                  AND (l.AccountCode IS NULL OR l.AccountCode='' OR l.AccountCode=@code)
                HAVING COUNT(DISTINCT c.Id)=1";
            resolve.Parameters.AddWithValue("@code",j.AccountCode);
            resolve.Parameters.AddWithValue("@db",j.CloudDatabase);
            if(await resolve.ExecuteScalarAsync(ct) is not int customerId){
                transaction.Rollback();
                await pending.Save(j,ct);
                return;
            }
            var members=j.Members??[new Member(j.StaffId,j.StaffName,j.Started??ended)];
            var transcript=j.Transcript??[];
            foreach(var person in members){
                using var history=db.CreateCommand();
                history.Transaction=transaction;
                history.CommandText=@"IF NOT EXISTS(SELECT 1 FROM dbo.CustomerComments WITH (UPDLOCK,HOLDLOCK)
                        WHERE SupportRequestId=@request AND UserID=@user) BEGIN
                        INSERT dbo.CustomerComments
                        (CustomerID,UserID,Subject,Detail,CommentDate,SupportRequestId,SupportSource,SupportRequester,SupportLogin,
                        SupportRequested,SupportStarted,SupportEnded,SupportSeconds,SupportFinal,SupportClientId,SupportStaffName,SupportFrom,SupportMachine,SupportAddress)
                        VALUES(@customer,@user,@subject,@detail,@day,@request,@source,@requester,@login,@requested,@joined,@ended,@seconds,@final,@client,@name,@from,@machine,@address);
                        DECLARE @commentId int=CONVERT(int,SCOPE_IDENTITY());
                        IF @chat<>N'[]' INSERT dbo.CustomerCommentChats(CustomerCommentID,Transcript) VALUES(@commentId,@chat);
                        END";
                var p=history.Parameters;
                string subject=(person.From.Length>0?"Tiếp nhận hỗ trợ từ "+person.From+": ":"")+j.Content;
                bool final=person.Id==j.StaffId;
                string summary=$"{j.Source} · {j.Account} · {j.Requester}\n{subject}\nThời gian hỗ trợ: {(ended-person.Joined):g}\n";
                p.AddWithValue("@detail","<pre style=\"white-space:pre-wrap\">"+System.Net.WebUtility.HtmlEncode(summary)+"</pre>");
                p.AddWithValue("@customer",customerId);p.AddWithValue("@user",person.Id);
                p.Add("@subject",SqlDbType.NVarChar,300).Value=ShortSubject(subject);p.AddWithValue("@day",person.Joined.ToOffset(TimeSpan.FromHours(7)).DateTime);
                p.AddWithValue("@request",j.Id);p.AddWithValue("@source",j.Source);
                p.AddWithValue("@requester",j.Requester);p.AddWithValue("@login",j.Account);
                p.AddWithValue("@requested",j.Requested);p.AddWithValue("@joined",person.Joined);p.AddWithValue("@ended",ended);
                p.AddWithValue("@seconds",Math.Max(0L,(long)(ended-person.Joined).TotalSeconds));
                p.AddWithValue("@final",final);
                p.AddWithValue("@client",j.CustomerId);
                p.AddWithValue("@name",person.Name);
                p.AddWithValue("@chat",JsonSerializer.Serialize(transcript));
                p.AddWithValue("@from",person.From);p.AddWithValue("@machine",j.Machine);p.AddWithValue("@address",j.Address);
                await history.ExecuteNonQueryAsync(ct);
            }
        }
        else {
            transaction.Rollback();
            await pending.Save(j,ct);
            return;
        }
        transaction.Commit();
        Forget(j.Id);
    }
}
