using System.Data;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Data.SqlClient;

namespace ThreeTView.Signaling;

public sealed record StaffIdentity(int Id, string Name,bool Admin=false);

public interface IStaffLookup
{
    Task<StaffIdentity?> Login(string user, string password, CancellationToken token);
    Task<bool> Enabled(int id, CancellationToken token);
}

internal sealed class SqlStaffLookup : IStaffLookup
{
    private readonly string connection;
    internal SqlStaffLookup(string path)
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(path)).Build();
        var settings = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidDataException()) { PersistSecurityInfo = false, ConnectTimeout = 6, MaxPoolSize = 10 };
        if (string.IsNullOrWhiteSpace(settings.DataSource) || string.IsNullOrWhiteSpace(settings.InitialCatalog))
            throw new InvalidDataException();
        connection = settings.ConnectionString;
    }

    internal async Task Check(CancellationToken token)
    {
        using var db = new SqlConnection(connection);
        await db.OpenAsync(token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT TOP (0) UserID,Username,Fullname,IsAdmin,IsBanned,[Password] FROM dbo.Users";
        using var reader = await cmd.ExecuteReaderAsync(token);
    }

    public async Task<StaffIdentity?> Login(string user, string password, CancellationToken token)
    {
        // Match s3t.support's existing Users password format. Never send a stored hash to a client.
        var bytes = Encoding.UTF8.GetBytes(password);
        var hash = Convert.ToHexStringLower(MD5.HashData(bytes));
        CryptographicOperations.ZeroMemory(bytes);
        using var db = new SqlConnection(connection);
        using var cmd = db.CreateCommand();
        cmd.CommandTimeout = 5;
        cmd.CommandText = @"SELECT TOP (1) UserID, Fullname, IsAdmin FROM dbo.Users
            WHERE Username=@user AND IsBanned=0 AND
            CONVERT(varbinary(50),[Password])=CONVERT(varbinary(50),@hash)";
        cmd.Parameters.Add("@user",SqlDbType.NVarChar,50).Value = user;
        cmd.Parameters.Add("@hash",SqlDbType.VarChar,32).Value = hash;
        await db.OpenAsync(token);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, token);
        if (!await reader.ReadAsync(token)) return null;
        var full = reader.IsDBNull(1) ? "" : reader.GetString(1);
        // Customers see only a short display name, never the login, email or database id.
        var name = full.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (string.IsNullOrEmpty(name) || name.Length > 30 || name.Contains('@')) name = "Hỗ trợ viên";
        return new(reader.GetInt32(0), name, !reader.IsDBNull(2) && reader.GetBoolean(2));
    }

    public async Task<bool> Enabled(int id, CancellationToken token)
    {
        using var db = new SqlConnection(connection);
        using var cmd = db.CreateCommand();
        cmd.CommandTimeout = 5;
        cmd.CommandText = "SELECT 1 FROM dbo.Users WHERE UserID=@id AND IsBanned=0";
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
        await db.OpenAsync(token);
        return await cmd.ExecuteScalarAsync(token) is int;
    }
}

// One process owns the directory. A disconnected session can resume but is never listed while offline.
public sealed partial class SupportDirectory(IStaffLookup accounts, TimeProvider clock)
{
    private sealed class Entry(StaffIdentity user, long now)
    {
        internal readonly StaffIdentity User = user;
        internal readonly long Created = now;
        internal long Beat = now, Checked = now;
        internal Guid? Owner;
    }

    private readonly object sync = new();
    private readonly Dictionary<string,Entry> sessions = new();
    private readonly Dictionary<int,string> aliases = new();
    private readonly HashSet<Channel<bool>> watchers = new();
    private readonly SemaphoreSlim slots = new(512);
    private readonly SemaphoreSlim queries = new(10);
    private readonly Dictionary<string,Queue<long>> attempts = new();
    private readonly TimeSpan heartbeat = TimeSpan.FromSeconds(15);
    private double Age(long timestamp) => clock.GetElapsedTime(timestamp).TotalSeconds;
    private void Changed() { foreach (var w in watchers) w.Writer.TryWrite(true); }

    public void Expire()
    {
        lock (sync)
        {
            bool changed = false;
            foreach (var pair in sessions.ToArray())
            {
                var entry = pair.Value;
                if (Age(entry.Created) >= 14400 || Age(entry.Beat) >= 120)
                {
                    sessions.Remove(pair.Key);
                    changed |= entry.Owner != null;
                    if (!sessions.Values.Any(e => e.User.Id == entry.User.Id)) aliases.Remove(entry.User.Id);
                }
                else if (entry.Owner != null && Age(entry.Beat) >= 45)
                {
                    entry.Owner = null;
                    changed = true;
                }
            }
            foreach (var pair in attempts.ToArray())
                if (Age(pair.Value.Last()) >= 60) attempts.Remove(pair.Key);
            if (changed) Changed();
        }
    }

    public string[] Online()
    {
        lock (sync)
        {
            Expire();
            return sessions.Values.Where(e => e.Owner != null).DistinctBy(e => e.User.Id)
                .Select(e => e.User.Name + " · " + aliases[e.User.Id]).Order().ToArray();
        }
    }

    private bool Allow(string key, int limit)
    {
        if (!attempts.TryGetValue(key, out var times))
        {
            if (attempts.Count >= 4096) return false;
            attempts[key] = times = new();
        }
        while (times.Count > 0 && Age(times.Peek()) >= 60) times.Dequeue();
        if (times.Count >= limit) return false;
        times.Enqueue(clock.GetTimestamp());
        return true;
    }

    private static async Task Send(WebSocket ws, object message, CancellationToken token)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(5000);
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, Json.Options).AsMemory(),
            WebSocketMessageType.Text, true, budget.Token);
    }

    public async Task Run(WebSocket ws, string mode, string ip, CancellationToken token)
    {
        if (!slots.Wait(0)) return;
        try
        {
            if(mode=="call"){await RunCall(ws,ip,token);return;}
            if (mode == "desk") { await RunDesk(ws,ip,token); return; }
            if (mode == "watch") { await Watch(ws,token); return; }
            if (mode != "staff") return;
            await Send(ws,new { type="support-ready", version=1 },token);
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            budget.CancelAfter(15000);
            var auth = await Json.Receive(ws,budget.Token);
            var type = Json.Text(auth,"type",24);
            var owner = Guid.NewGuid();
            Entry? entry = null;
            string key;
            if (type == "login")
            {
                var user = Json.Text(auth,"user",50).Trim();
                var password = Json.Text(auth,"password",256);
                bool admitted;
                lock (sync) admitted = Allow("ip:"+ip,20) && Allow("user:"+user.ToUpperInvariant(),6);
                if (!admitted) { await Send(ws,new {type="limited"},token); return; }
                if (!queries.Wait(0)) { await Send(ws,new {type="unavailable"},token); return; }
                StaffIdentity? identity;
                try { identity = await accounts.Login(user,password,budget.Token); }
                finally { queries.Release(); }
                if (identity == null) { await Send(ws,new {type="denied"},token); return; }
                key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                lock (sync)
                {
                    if (sessions.Count >= 256) return;
                    entry = new Entry(identity,clock.GetTimestamp()) { Owner=owner };
                    sessions.Add(key,entry);
                    aliases.TryAdd(identity.Id,Convert.ToHexString(RandomNumberGenerator.GetBytes(3)));
                    Changed();
                }
            }
            else if (type == "resume")
            {
                key = Json.Text(auth,"token",64);
                bool check;
                lock (sync)
                {
                    Expire();
                    sessions.TryGetValue(key,out entry);
                    check = entry != null && Age(entry.Checked) >= 60;
                }
                if (check && entry != null)
                {
                    if (!queries.Wait(0)) return;
                    bool valid;
                    try { valid = await accounts.Enabled(entry.User.Id,budget.Token); }
                    finally { queries.Release(); }
                    lock (sync)
                    {
                        if (!valid) Forget(key,entry);
                        else entry.Checked=clock.GetTimestamp();
                    }
                }
                lock (sync)
                {
                    Expire();
                    if (sessions.TryGetValue(key,out entry))
                    {
                        entry.Owner=owner;
                        entry.Beat=clock.GetTimestamp();
                        Changed();
                    }
                }
                if (entry == null) { await Send(ws,new {type="expired"},token); return; }
            }
            else return;
            auth = default;
            try
            {
                await Send(ws,new {type="online",token=key,isAdmin=entry.User.Admin},token);
                while (true)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(45000);
                    var msg = await Json.Receive(ws,timeout.Token);
                    var action = Json.Text(msg,"type",16);
                    bool verify;
                    lock (sync)
                    {
                        Expire();
                        if (entry.Owner != owner) return;
                        if (action == "logout") { Forget(key,entry); return; }
                        if (action != "ping" || Age(entry.Beat)<1) return;
                        verify = Age(entry.Checked)>=60;
                    }
                    bool valid = true;
                    if (verify)
                    {
                        if (!await queries.WaitAsync(3000,timeout.Token)) return;
                        try { valid = await accounts.Enabled(entry.User.Id,timeout.Token); }
                        finally { queries.Release(); }
                    }
                    lock (sync)
                    {
                        Expire();
                        if (entry.Owner != owner) return;
                        if (!valid) { Forget(key,entry); return; }
                        entry.Beat = clock.GetTimestamp();
                        if (verify) entry.Checked=entry.Beat;
                    }
                    await Send(ws,new {type="pong"},token);
                }
            }
            finally
            {
                lock (sync)
                    if (entry.Owner == owner) { entry.Owner=null; Changed(); }
            }
        }
        catch (SqlException) { await Send(ws,new {type="unavailable"},token); }
        finally { slots.Release(); }
    }

    private void Forget(string key, Entry entry)
    {
        sessions.Remove(key);
        entry.Owner = null;
        if (!sessions.Values.Any(e => e.User.Id == entry.User.Id)) aliases.Remove(entry.User.Id);
        Changed();
    }

    private async Task Watch(WebSocket ws,CancellationToken token)
    {
        var events = Channel.CreateBounded<bool>(1);
        lock (sync) watchers.Add(events);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var read = Json.Receive(ws,lifetime.Token);
        try
        {
            while (!read.IsCompleted)
            {
                await Send(ws,new {type="roster",names=Online()},token);
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
                wait.CancelAfter(heartbeat);
                var next = events.Reader.ReadAsync(wait.Token).AsTask();
                if (await Task.WhenAny(read,next)==read) break;
                try { await next; }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                await Task.Delay(100,token);
            }
        }
        finally
        {
            lock (sync) watchers.Remove(events);
            lifetime.Cancel();
            try { await read; } catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or PeerTransportClosedException) { }
        }
    }
}