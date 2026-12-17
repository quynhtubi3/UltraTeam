using ThreeTView.Signaling;
using ThreeTView.Support;
using Xunit;

public sealed class DeskTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Time=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Time;
    }
    private readonly Clock clock=new();
    private readonly string folder=Path.Combine(Path.GetTempPath(),"desk-"+Guid.NewGuid());
    private SupportDesk desk;
    private readonly Actor client=new(null,new Customer("c1","TK1","Mai",0),"ip1");
    private readonly Actor other=new(null,new Customer("c2","TK2","Hà",0),"ip2");
    private readonly Actor staff=new(new StaffIdentity(11,"Sơn"),null,"ip3");
    private readonly Actor boss=new(new StaffIdentity(12,"An",true),null,"ip4");
    private StaffIdentity[] online;
    public DeskTests()
    {
        online=[staff.Staff!,boss.Staff!];
        desk=new(new FileDeskStore(folder),clock);
    }
    private Task<DeskView> Do(Actor who,DeskCommand c)=>desk.Execute(who,online,c,CancellationToken.None);
    public void Dispose(){if(Directory.Exists(folder))Directory.Delete(folder,true);}

    [Fact] public async Task RoutingOwnershipPrivacyAndAdmin()
    {
        Assert.NotNull((await Do(client,new("create"))).Error);
        Assert.NotNull((await Do(staff,new("admin"))).Error);
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"A"))).Jobs);
        Assert.NotNull((await Do(client,new("create",Text:"B"))).Error);
        Assert.NotNull((await Do(boss,new("accept",job.Id))).Error);
        Assert.NotNull((await Do(other,new("accept",job.Id))).Error);
        var claims=await Task.WhenAll(Do(staff,new("accept",job.Id)),Do(staff,new("accept",job.Id)));
        Assert.Single(claims,c=>c.Error==null);
        Assert.NotNull((await Do(other,new("chat",job.Id,Text:"X"))).Error);
        await Do(staff,new("chat",job.Id,Text:"hello"));
        Assert.Equal("hello",Assert.Single((await Do(client,new("sync"))).Lines).Text);
        Assert.Empty((await Do(other,new("sync"))).Lines);
        Assert.Equal("Mai · TK1",(await Do(boss,new("admin"))).Agents.First().Customer);
        Assert.Null((await Do(other,new("sync"))).Agents.First().Customer);
        Assert.Equal(12,Assert.Single((await Do(other,new("create",Text:"B"))).Jobs).StaffId);
    }

    [Fact] public async Task HistoryDurationReviewOnceAndIdleSelection()
    {
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"test"))).Jobs);
        await Do(staff,new("accept",job.Id));
        Assert.NotNull((await Do(client,new("rate",job.Id,Stars:5))).Error);
        clock.Time=clock.Time.AddMinutes(7);
        await Do(staff,new("end",job.Id));
        Assert.Equal(420,Assert.Single((await Do(client,new("sync"))).Jobs).Seconds);
        Assert.NotNull((await Do(other,new("rate",job.Id,Stars:1))).Error);
        Assert.NotNull((await Do(client,new("rate",job.Id,Stars:6))).Error);
        await Do(client,new("rate",job.Id,Stars:4,Text:"Tốt"));
        Assert.NotNull((await Do(client,new("rate",job.Id,Stars:5))).Error);
        desk=new(new FileDeskStore(folder),clock);
        Assert.Equal(4,(await Do(client,new("sync"))).Agents.First().Average);
        Assert.Equal("Tốt",Assert.Single((await Do(client,new("reviews",StaffId:11))).Reviews!).Comment);
        Assert.Equal(12,Assert.Single((await Do(client,new("create",Text:"B"))).Jobs).StaffId);
    }

    [Fact] public async Task AutomaticQueueAndShareConsent()
    {
        online=[];
        Assert.NotNull((await Do(client,new("create",Text:"test"))).Error);
        online=[staff.Staff!];
        var job=Assert.Single((await Do(client,new("create",Text:"test"))).Jobs);
        online=[boss.Staff!];
        Assert.Equal(12,Assert.Single((await Do(client,new("sync"))).Jobs).StaffId);
        await Do(boss,new("accept",job.Id));
        var nonce=Guid.NewGuid().ToString("N");
        await Do(boss,new("share",job.Id,Text:"key",Nonce:nonce));
        Assert.Equal("key",(await Do(client,new("sync"))).ShareKey);
        Assert.NotNull((await Do(other,new("answer",job.Id,Text:"sealed",Nonce:nonce))).Error);
        Assert.NotNull((await Do(client,new("answer",job.Id,Text:"sealed",Nonce:"wrong"))).Error);
        await Do(client,new("answer",job.Id,Text:"sealed",Nonce:nonce));
        Assert.Null((await Do(boss,new("admin"))).ShareBox);
        Assert.Null((await Do(boss,new("sync"))).ShareBox);
        Assert.Null((await Do(boss with {Session="other"},new("sync",Nonce:nonce))).ShareBox);
        Assert.Equal("sealed",(await Do(boss,new("sync",Nonce:nonce))).ShareBox);
        Assert.Null((await Do(boss,new("sync"))).ShareBox);
        await Do(client,new("end",job.Id));
        Assert.NotNull((await Do(boss,new("share",job.Id,Text:"key",Nonce:nonce))).Error);
    }
}