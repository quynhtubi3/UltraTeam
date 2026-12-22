using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using ThreeTView.Support;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using ThreeTView.Signaling;
using Xunit;

public class StaffPresenceTests
{
    private sealed class ManualClock : TimeProvider
    {
        private long seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Interlocked.Read(ref seconds);
        public void Advance(int amount) => Interlocked.Add(ref seconds,amount);
    }

    private sealed class Accounts : IStaffLookup
    {
        public bool Locked;
        public Task<StaffIdentity?> Login(string user,string password,CancellationToken token) =>
            Task.FromResult<StaffIdentity?>(user=="test" && password=="dummy" && !Locked ? new(42,"An") : null);
        public Task<bool> Enabled(int id,CancellationToken token) => Task.FromResult(!Locked && id==42);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public readonly ManualClock Clock = new();
        public readonly Accounts Staff = new();
        public readonly SupportDirectory Directory;
        private readonly WebApplication app;
        private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
        private readonly List<ClientWebSocket> sockets = new();

        public Fixture()
        {
            Directory = new(Staff,Clock);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            app=builder.Build();
            app.UseWebSockets();
            app.Map("/test", async context=>{
                using var ws = await context.WebSockets.AcceptWebSocketAsync();
                try
                {
                    var intro=await Json.Receive(ws,context.RequestAborted);
                    await Directory.Run(ws,Json.Text(intro,"mode"),"local",context.RequestAborted);
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or PeerTransportClosedException) { }
            });
        }

        public async Task<ClientWebSocket> Open(string mode)
        {
            if(sockets.Count==0) await app.StartAsync(timeout.Token);
            var ws = new ClientWebSocket();
            sockets.Add(ws);
            await ws.ConnectAsync(new Uri(app.Urls.Single().Replace("http:","ws:")+"/test"),timeout.Token);
            await Send(ws,new { mode });
            if(mode=="staff") Assert.Equal("support-ready",Json.Text(await Read(ws),"type"));
            return ws;
        }

        public async Task Send(ClientWebSocket ws,object data) =>
            await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(data).AsMemory(),WebSocketMessageType.Text,true,timeout.Token);

        public Task<JsonElement> Read(ClientWebSocket ws) => Json.Receive(ws,timeout.Token);
        public async Task<int> Count(ClientWebSocket ws) => (await Read(ws)).GetProperty("names").GetArrayLength();
        public async Task<(ClientWebSocket socket,string key)> Login()
        {
            var ws = await Open("staff");
            await Send(ws,new {type="login",user="test",password="dummy"});
            return (ws,Json.Text(await Read(ws),"token"));
        }
        public async ValueTask DisposeAsync()
        {
            foreach(var socket in sockets) socket.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
            timeout.Dispose();
        }
    }

    [Fact]
    public async Task DeskWebSocketFromSignedCloudTicketToRating()
    {
        var folder=Directory.CreateTempSubdirectory("desk-ws-");
        try
        {
            await using var f=new Fixture();
            var secret=RandomNumberGenerator.GetBytes(32);
            var file=Path.Combine(folder.FullName,"settings.json");
            File.WriteAllText(file,JsonSerializer.Serialize(new {SupportDesk=new {
                SigningKey=Convert.ToBase64String(secret),Folder=Path.Combine(folder.FullName,"jobs")}}));
            typeof(SupportDirectory).GetMethod("ConfigureDesk",System.Reflection.BindingFlags.Instance|
                System.Reflection.BindingFlags.NonPublic)!.Invoke(f.Directory,[file]);
            var (_,ticket)=await f.Login();
            var user=await f.Open("desk");
            var staff=await f.Open("desk");
            var body=Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new {
                Id="cloud",Account="EZ01 / Mai",Name="Mai",Until=DateTimeOffset.UtcNow.AddMinutes(4).ToUnixTimeSeconds()}));
            var proof=body+"."+Convert.ToBase64String(HMACSHA256.HashData(secret,Encoding.ASCII.GetBytes(body)));
            await f.Send(user,new {proof});
            await f.Send(staff,new {proof="staff:"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("desk:"+ticket)))});
            async Task<DeskView> Call(ClientWebSocket ws,DeskCommand command)
            {
                await f.Send(ws,JsonSerializer.SerializeToElement(command,Json.Options));
                var view=(await f.Read(ws)).Deserialize<DeskView>(Json.Options)!;
                Assert.Null(view.Error);
                return view;
            }
            var request=Assert.Single((await Call(user,new("create",Text:"Tư vấn",Machine:"PC"))).Jobs);
            Assert.Equal(0,request.StaffId);
            Assert.Equal("EZ01 / Mai",Assert.Single((await Call(staff,new("sync"))).Jobs).Account);
            Assert.Equal(42,Assert.Single((await Call(staff,new("accept",request.Id))).Jobs).StaffId);
            await Call(user,new("chat",request.Id,Text:"Xin chào"));
            Assert.Equal("Xin chào",Assert.Single((await Call(staff,new("sync"))).Lines).Text);
            await Call(staff,new("end",request.Id));
            await Call(user,new("rate",request.Id,Text:"Tốt",Stars:5));
            Assert.Equal(5,Assert.Single((await Call(user,new("sync"))).Agents).Average);
            var fake=await f.Open("desk");
            await f.Send(fake,new {proof=body+"."+Convert.ToBase64String(new byte[32])});
            await f.Send(fake,new {action="sync"});
            Assert.True((await f.Read(fake)).TryGetProperty("error",out _));
        }
        finally {folder.Delete(true);}
    }

    [Fact]
    public async Task PushLoginLogoutAndRejectFakeIdentity()
    {
        await using var f = new Fixture();
        var list = await f.Open("watch");
        Assert.Equal(0,await f.Count(list));
        var bad = await f.Open("staff");
        await f.Send(bad,new {type="login",user="test",password="invalid",name="fake"});
        Assert.Equal("denied",Json.Text(await f.Read(bad),"type"));
        Assert.Empty(f.Directory.Online());
        var (ws,key)=await f.Login();
        Assert.Equal(1,await f.Count(list));
        Assert.StartsWith("An · ",Assert.Single(f.Directory.Online()));
        await f.Send(ws,new {type="logout"});
        Assert.Equal(0,await f.Count(list));
        var retry = await f.Open("staff");
        await f.Send(retry,new {type="resume",token=key});
        Assert.Equal("expired",Json.Text(await f.Read(retry),"type"));
    }

    [Fact]
    public async Task HeartbeatTimeoutResumeAndStaleOwner()
    {
        await using var f = new Fixture();
        var (ws,key)=await f.Login();
        f.Clock.Advance(15);
        await f.Send(ws,new {type="ping"});
        Assert.Equal("pong",Json.Text(await f.Read(ws),"type"));
        f.Clock.Advance(44);
        Assert.Single(f.Directory.Online());
        f.Clock.Advance(1);
        f.Directory.Expire();
        Assert.Empty(f.Directory.Online());
        var newer=await f.Open("staff");
        await f.Send(newer,new {type="resume",token=key});
        Assert.Equal("online",Json.Text(await f.Read(newer),"type"));
        ws.Dispose();
        Assert.Single(f.Directory.Online());
        f.Clock.Advance(121);
        Assert.Empty(f.Directory.Online());
        var stale=await f.Open("staff");
        await f.Send(stale,new {type="resume",token=key});
        Assert.Equal("expired",Json.Text(await f.Read(stale),"type"));
    }

    [Fact]
    public async Task MultipleSessionsAndRevocation()
    {
        await using var f = new Fixture();
        var (first,_)=await f.Login();
        var (second,_)=await f.Login();
        Assert.Single(f.Directory.Online());
        await f.Send(first,new {type="logout"});
        var list=await f.Open("watch");
        Assert.Equal(1,await f.Count(list));
        for(int i=0;i<3;i++)
        {
            f.Clock.Advance(15);
            await f.Send(second,new {type="ping"});
            Assert.Equal("pong",Json.Text(await f.Read(second),"type"));
        }
        f.Staff.Locked=true;
        f.Clock.Advance(15);
        await f.Send(second,new {type="ping"});
        for(int i=0;i<50 && f.Directory.Online().Length>0;i++) await Task.Delay(20);
        Assert.Empty(f.Directory.Online());
    }
}