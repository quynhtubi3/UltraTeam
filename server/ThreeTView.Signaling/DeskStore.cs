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
        var path=Path.Combine(folder,j.Id.ToString("N")+".json");
        await File.WriteAllTextAsync(path+".tmp",JsonSerializer.Serialize(j),ct);
        File.Move(path+".tmp",path,true);
    }
}

internal sealed class SqlDeskStore(string cs) : IDeskStore
{
    public async Task<List<Job>> Load(CancellationToken ct)
    {
        using var db=new SqlConnection(cs);
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT Payload FROM dbo.ThreeTSupportHistory";
        using var rows=await cmd.ExecuteReaderAsync(ct);
        var result=new List<Job>();
        while(await rows.ReadAsync(ct))
            result.Add(JsonSerializer.Deserialize<Job>(rows.GetString(0)) ?? throw new InvalidDataException());
        return result;
    }

    public async Task Save(Job j,CancellationToken ct)
    {
        using var db=new SqlConnection(cs);
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        cmd.CommandText=@"UPDATE dbo.ThreeTSupportHistory SET StaffId=@staff,Payload=@body,
            StartedUtc=@start,EndedUtc=@end,DurationSeconds=@duration,Stars=@stars,Comment=@comment WHERE RequestId=@id;
            IF @@ROWCOUNT=0 INSERT dbo.ThreeTSupportHistory
            (RequestId,StaffId,RequestedUtc,StartedUtc,EndedUtc,DurationSeconds,Stars,Comment,Payload)
            VALUES (@id,@staff,@requested,@start,@end,@duration,@stars,@comment,@body)";
        cmd.Parameters.Add("@id",SqlDbType.UniqueIdentifier).Value=j.Id;
        cmd.Parameters.Add("@staff",SqlDbType.Int).Value=j.StaffId;
        cmd.Parameters.Add("@requested",SqlDbType.DateTimeOffset).Value=j.Requested;
        cmd.Parameters.Add("@start",SqlDbType.DateTimeOffset).Value=(object?)j.Started ?? DBNull.Value;
        cmd.Parameters.Add("@end",SqlDbType.DateTimeOffset).Value=(object?)j.Ended ?? DBNull.Value;
        cmd.Parameters.Add("@duration",SqlDbType.BigInt).Value=j.Seconds;
        cmd.Parameters.Add("@stars",SqlDbType.TinyInt).Value=(object?)j.Stars ?? DBNull.Value;
        cmd.Parameters.Add("@comment",SqlDbType.NVarChar,1000).Value=j.Comment;
        cmd.Parameters.Add("@body",SqlDbType.NVarChar,-1).Value=JsonSerializer.Serialize(j);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
