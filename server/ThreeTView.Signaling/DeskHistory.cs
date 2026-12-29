using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using ThreeTView.Support;

namespace ThreeTView.Signaling;

internal sealed partial class SqlDeskStore
{
    // Keep the SupportMessage[] contract used by s3t.support. Only the server can add
    // a structured decision. Never infer it from user text or count it for reactions.
    private sealed record StoredLine(bool Staff,string Text,DateTimeOffset At,int SenderId,string Sender,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        PickupDecision? Decision=null);
    internal static string EncodeTranscript(Job job){
        if(job.PickupHistory is not {Length:>0} decisions)return JsonSerializer.Serialize(job.Transcript??[]);
        var cards=decisions.Select(d=>new StoredLine(false,
            (d.Accepted?"Đã chấp nhận":"Đã từ chối")+" đề nghị tiếp nhận của "+d.Name,d.At,0,job.Requester,d));
        return JsonSerializer.Serialize(cards.Concat((job.Transcript??[]).Select(l=>new StoredLine(l.Staff,l.Text,l.At,l.SenderId,l.Sender))));
    }
    internal static (ChatLine[] Lines,PickupDecision[] Decisions) DecodeTranscript(string json){
        var entries=JsonSerializer.Deserialize<StoredLine[]>(json)??[];
        return (entries.Where(l=>l.Decision==null).Select(l=>new ChatLine(l.Staff,l.Text,l.At,l.SenderId,l.Sender)).ToArray(),
            entries.Select(l=>l.Decision).OfType<PickupDecision>().ToArray());
    }

    // Read only the request from the generated summary, never the metadata or rating.
    internal static string HistorySubject(string subject,string detail){
        if(!subject.EndsWith('…'))return subject;
        const string prefix="<pre style=\"white-space:pre-wrap\">";
        if(!detail.StartsWith(prefix,StringComparison.Ordinal))return subject;
        int close=detail.IndexOf("</pre>",prefix.Length,StringComparison.Ordinal);
        if(close<0)return subject;
        string summary=System.Net.WebUtility.HtmlDecode(detail[prefix.Length..close]);
        int start=summary.IndexOf('\n')+1;
        int end=summary.LastIndexOf("\nThời gian hỗ trợ: ",StringComparison.Ordinal);
        if(start==0||end<=start)return subject;
        string full=summary[start..end].TrimEnd('\r');
        return ShortSubject(full)==subject ? full : subject;
    }

    internal async Task<DeskView> Classify(int staff,DeskCommand request,DateTimeOffset now,CancellationToken ct)
    {
        using var db=new SqlConnection(cs);
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        cmd.CommandText=@"UPDATE c SET SupportCategoryId=@category
            FROM dbo.CustomerComments c
            WHERE c.SupportRequestId=@request AND c.UserID=@staff AND c.SupportEnded IS NOT NULL
            AND (@category IS NULL OR EXISTS(SELECT 1 FROM dbo.ThreeTSupportCategories WHERE Id=@category AND IsActive=1));
            SELECT @@ROWCOUNT;";
        cmd.Parameters.AddWithValue("@staff",staff);
        cmd.Parameters.AddWithValue("@request",request.Id);
        cmd.Parameters.Add("@category",System.Data.SqlDbType.Int).Value=(object?)request.CategoryId??DBNull.Value;
        if(await cmd.ExecuteScalarAsync(ct) is int count && count>0)return new(now,[],[],[],ClassifiedRequest:request.Id);
        return new(now,[],[],[],Error:"Không thể lưu phân loại cho yêu cầu này.");
    }

    internal async Task<DeskView> History(Actor actor,DeskCommand request,DateTimeOffset now,CancellationToken ct)
    {
        var staff=actor.Staff;
        var user=actor.Client;
        bool detail=request.Action=="transcript";
        if(request.Skip<0 || (staff==null && (user==null || string.IsNullOrWhiteSpace(user.AccountCode)
            || string.IsNullOrWhiteSpace(user.CloudDatabase)||string.IsNullOrWhiteSpace(user.Account))))
            return new(now,[],[],[],Error:"Thiếu thông tin tài khoản hoặc bản quyền.");
        using var db=new SqlConnection(cs);
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        string filter;
        if(staff!=null){
            filter="c.UserID=@staff";
            cmd.Parameters.AddWithValue("@staff",staff.Id);
        }else{
            filter=@"c.SupportClientId=@client AND c.SupportLogin=@login AND c.SupportSource=@source
                AND c.CustomerID=(SELECT MIN(x.Id) FROM dbo.Customers x JOIN dbo.Licenses l ON l.CustomerID=x.Id
                  WHERE x.AccountCode=@code AND l.CloudDatabaseName=@db
                  AND (l.AccountCode IS NULL OR l.AccountCode='' OR l.AccountCode=@code)
                  HAVING COUNT(DISTINCT x.Id)=1)";
            cmd.Parameters.AddWithValue("@client",user!.Id);
            cmd.Parameters.AddWithValue("@login",user.Account);
            cmd.Parameters.AddWithValue("@source",user.Source);
            cmd.Parameters.AddWithValue("@code",user.AccountCode!);
            cmd.Parameters.AddWithValue("@db",user.CloudDatabase!);
        }
        string scope=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { staff=staff?.Id,user?.Id,user?.Account,user?.Source,user?.AccountCode,user?.CloudDatabase })));
        string where=" WHERE c.SupportRequestId IS NOT NULL AND c.SupportEnded IS NOT NULL AND "+filter;
        if(detail){
            cmd.CommandText=@"SELECT TOP 1 ISNULL(t.Transcript,N'[]'),
                MAX(CASE WHEN c.SupportFinal=1 AND c.SupportStars BETWEEN 1 AND 5
                    THEN CONVERT(nvarchar(1000),c.SupportComment) END) OVER(),c.SupportRequested
                FROM dbo.CustomerComments c
                LEFT JOIN dbo.CustomerCommentChats t ON t.CustomerCommentID=c.Id"+where+" AND c.SupportRequestId=@id ORDER BY c.Id";
            cmd.Parameters.AddWithValue("@id",request.Id);
            using var detailReader=await cmd.ExecuteReaderAsync(ct);
            if(!await detailReader.ReadAsync(ct) || detailReader[0] is not string json)
                return new(now,[],[],[],Error:"Không tìm thấy hội thoại.");
            var archive=DecodeTranscript(json);
            return new(now,[],[],archive.Lines,Self:staff?.Id??0,Scope:scope,RatingComment:detailReader[1] as string,
                Decisions:archive.Decisions,Requested:detailReader[2] as DateTimeOffset?);
        }
        List<SupportCategory>? categories=null;
        string categoryColumn="",categoryJoin="";
        if(staff!=null){
            // Older installations can still open history before the migration runs.
            cmd.CommandText=@"SELECT CASE WHEN OBJECT_ID(N'dbo.ThreeTSupportCategories',N'U') IS NOT NULL
                AND COL_LENGTH('dbo.CustomerComments','SupportCategoryId') IS NOT NULL THEN 1 ELSE 0 END";
            if(await cmd.ExecuteScalarAsync(ct) is 1){
                if(request.Skip==0){
                    categories=[];
                    cmd.CommandText="SELECT Id,Name FROM dbo.ThreeTSupportCategories WHERE IsActive=1 ORDER BY SortOrder,Id";
                    using var catalog=await cmd.ExecuteReaderAsync(ct);
                    while(await catalog.ReadAsync(ct))categories.Add(new(catalog.GetInt32(0),catalog.GetString(1)));
                }
                categoryColumn=",MAX(cat.Name) OVER(PARTITION BY p.SupportRequestId)";
                categoryJoin=" LEFT JOIN dbo.ThreeTSupportCategories cat ON cat.Id=c.SupportCategoryId AND c.UserID=@staff ";
            }
        }
        cmd.CommandText=@"WITH page AS (
            SELECT c.SupportRequestId,MAX(c.SupportEnded) ended,MAX(c.SupportStars) stars
            FROM dbo.CustomerComments c"+where+@"
            GROUP BY c.SupportRequestId ORDER BY MAX(c.SupportEnded) DESC,c.SupportRequestId
            OFFSET @skip ROWS FETCH NEXT 50 ROWS ONLY)
            SELECT p.SupportRequestId,p.ended,p.stars,c.Subject,c.SupportRequester,c.SupportStaffName,c.UserID,c.SupportFinal,
                   CASE WHEN RIGHT(c.Subject,1)=N'…' THEN CONVERT(nvarchar(max),c.Detail) END,
                   MIN(c.SupportStarted) OVER(PARTITION BY p.SupportRequestId)"+categoryColumn+@"
            FROM page p JOIN dbo.CustomerComments c ON c.SupportRequestId=p.SupportRequestId"+categoryJoin+@"
            ORDER BY p.ended DESC,p.SupportRequestId,c.SupportStarted,c.Id";
        cmd.Parameters.AddWithValue("@skip",request.Skip);
        using var reader=await cmd.ExecuteReaderAsync(ct);
        List<ThreadSummary> rows=[];
        while(await reader.ReadAsync(ct)){
            var id=reader.GetGuid(0);
            var name=reader[5].ToString()??"";
            var staffId=reader.GetInt32(6);
            if(rows.Count>0 && rows[^1].Id==id)
                rows[^1]=rows[^1] with {Team=rows[^1].Team+" → "+name,FinalStaffId=reader[7] is true?staffId:rows[^1].FinalStaffId};
            else rows.Add(new(id,HistorySubject(reader[3].ToString()??"",reader[8].ToString()??""),reader[4].ToString()??"",name,
                reader.GetFieldValue<DateTimeOffset>(1),reader.IsDBNull(2)?null:Convert.ToInt32(reader[2]),staffId,
                reader.IsDBNull(9)?null:reader.GetFieldValue<DateTimeOffset>(9),reader.FieldCount>10?reader[10] as string:null));
        }
        return new(now,[],[],[],History:rows.ToArray(),Scope:scope,Categories:categories?.ToArray());
    }

    internal async Task<List<Agent>> Reports(int self,int parent,CancellationToken ct)
    {
        using var db=new SqlConnection(cs);
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        cmd.CommandText=@"WITH tree AS (
            SELECT UserID,CAST('/'+CAST(UserID AS varchar(12))+'/' AS varchar(max)) trail
            FROM dbo.Users WHERE UserID=@self AND IsBanned=0
            UNION ALL SELECT u.UserID,t.trail+CAST(u.UserID AS varchar(12))+'/'
            FROM dbo.Users u JOIN tree t ON u.Parent=t.UserID
            WHERE u.IsBanned=0 AND CHARINDEX('/'+CAST(u.UserID AS varchar(12))+'/',t.trail)=0)
            SELECT u.UserID,COALESCE(NULLIF(u.Fullname,''),u.Username)
            FROM tree t JOIN dbo.Users u ON u.Parent=t.UserID
            WHERE t.UserID=@parent AND u.IsBanned=0
            AND CHARINDEX('/'+CAST(u.UserID AS varchar(12))+'/',t.trail)=0 ORDER BY 2";
        cmd.Parameters.AddWithValue("@self",self);
        cmd.Parameters.AddWithValue("@parent",parent==0?self:parent);
        using var r=await cmd.ExecuteReaderAsync(ct);
        List<Agent> result=[];
        while(await r.ReadAsync(ct))result.Add(new(r.GetInt32(0),r.GetString(1),0,0,null,null,0));
        return result;
    }
}
