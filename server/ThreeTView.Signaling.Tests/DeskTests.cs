using ThreeTView.Signaling;
using ThreeTView.Support;
using Xunit;

public sealed partial class DeskTests : IDisposable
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

    [Fact] public async Task OtherWaitingIsReadOnlyAndStaffOnly(){
        var job=Assert.Single((await Do(client,new("create",StaffId:12,Text:"test",Machine:"pc"))).Jobs);
        var view=await Do(staff,new("sync"));
        Assert.Empty(view.Jobs);
        var card=Assert.Single(view.OtherWaiting!);
        Assert.Equal(12,card.StaffId);
        Assert.Equal("",card.CustomerId+card.Account+card.Address+card.Machine);
        Assert.Null((await Do(other,new("sync"))).OtherWaiting);
        Assert.NotNull((await Do(staff,new("accept",job.Id))).Error);
        Assert.NotNull((await Do(staff,new("decline",job.Id,Text:"no"))).Error);
        Assert.Null((await Do(boss,new("accept",job.Id))).Error);
        Assert.Empty((await Do(staff,new("sync"))).OtherWaiting!);
    }

    [Fact] public async Task PickupNeedsExactCustomerApproval(){
        var third=new Actor(new StaffIdentity(13,"Lan"),null,"ip");
        online=[..online,third.Staff!];
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"VAT"))).Jobs);
        Assert.NotNull((await Do(staff,new("pickup",job.Id))).Error);
        var results=await Task.WhenAll(Do(boss,new("pickup",job.Id)),Do(third,new("pickup",job.Id)));
        Assert.Single(results.Where(r=>r.Error==null));
        Assert.Equal(Guid.Empty,Assert.Single((await Do(staff,new("sync"))).Pickups!).Token);
        var token=Assert.Single((await Do(client,new("sync"))).Pickups!).Token;
        Assert.NotNull((await Do(other,new("approvePickup",job.Id,OfferId:token))).Error);
        Assert.NotNull((await Do(staff,new("approvePickup",job.Id,OfferId:token))).Error);
        Assert.Equal(11,Assert.Single((await Do(client,new("rejectPickup",job.Id,OfferId:token))).Jobs).StaffId);
        Assert.Null((await Do(boss,new("pickup",job.Id))).Error);
        Assert.NotNull((await Do(client,new("approvePickup",job.Id,OfferId:token))).Error);
        var next=Assert.Single((await Do(client,new("sync"))).Pickups!).Token;
        var accepted=Assert.Single((await Do(client,new("approvePickup",job.Id,OfferId:next))).Jobs);
        Assert.Equal(12,accepted.StaffId);Assert.NotNull(accepted.Started);Assert.Equal(12,Assert.Single(accepted.Members!).Id);
        Assert.Empty((await Do(staff,new("sync"))).Jobs);
        Assert.Equal(new[]{false,true},accepted.PickupHistory!.Select(x=>x.Accepted));
        Assert.Equal(12,accepted.PickupHistory![1].StaffId);
        desk=new(new FileDeskStore(folder),clock);
        var restored=Assert.Single((await Do(client,new("sync"))).Jobs);
        Assert.Equal(accepted.PickupHistory,restored.PickupHistory);
        Assert.Null((await Do(boss,new("chat",job.Id,Text:"ok"))).Error);
    }
    [Fact] public async Task PickupClearsOnOfflineAndOriginalAcceptance(){
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"VAT"))).Jobs);
        await Do(boss,new("pickup",job.Id));
        online=[staff.Staff!];
        Assert.Empty((await Do(client,new("sync"))).Pickups!);
        online=[staff.Staff!,boss.Staff!];
        await Do(boss,new("pickup",job.Id));
        Assert.Null((await Do(staff,new("accept",job.Id))).Error);
        Assert.Empty((await Do(client,new("sync"))).Pickups!);
    }
    [Fact] public void HistoryRecoversLongRequestWithoutMetadataOrRating(){
        var store=typeof(SupportDesk).Assembly.GetType("ThreeTView.Signaling.SqlDeskStore")!;
        var parse=store.GetMethod("HistorySubject",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
        string Read(string subject,string detail)=>(string)parse.Invoke(null,[subject,detail])!;
        string full=new string('Đ',298)+"👍\r\nThời gian hỗ trợ: <pre> & </pre> "+new string('a',1600);
        string subject=full[..298]+"…";
        var html="<pre style=\"white-space:pre-wrap\">3TCloud · TK · Khách\n"+System.Net.WebUtility.HtmlEncode(full)+"\nThời gian hỗ trợ: 00:10:00\n</pre><p>Đánh giá: 5/5</p>";
        Assert.Equal(full,Read(subject,html));
        Assert.Equal(subject,Read(subject,""));
        Assert.Equal(subject,Read(subject,html.Replace("Đ","B")));
        Assert.Equal("Khác",Read("Khác",html));
    }

    [Fact] public async Task ReadReceiptsAreScopedMonotoneAndSeparateFromSync(){
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"test"))).Jobs);
        Assert.Equal(1,(await Do(staff,new("accept",job.Id))).LastSequence);
        Assert.Equal(2,(await Do(client,new("chat",job.Id,Text:"OK"))).LastSequence);
        await Do(staff,new("sync"));
        await Do(boss,new("sync",ReadJob:job.Id,ReadThrough:2));
        await Do(staff,new("sync",ReadJob:job.Id,ReadThrough:3));
        await Do(staff,new("sync",ReadJob:Guid.NewGuid(),ReadThrough:2));
        Assert.Equal(0,(await Do(client,new("sync"))).PeerReadThrough);
        await Do(staff,new("sync",ReadJob:job.Id,ReadThrough:2));
        await Do(staff,new("sync",ReadJob:job.Id,ReadThrough:1));
        var next=await Do(client,new("chat",job.Id,Text:"OK"));
        Assert.Equal(3,next.LastSequence);
        Assert.Equal(2,next.PeerReadThrough);
        Assert.Equal(0,(await Do(staff,new("chat",job.Id,Text:"OK"))).PeerReadThrough);
        await Do(client,new("sync",ReadJob:job.Id,ReadThrough:4));
        Assert.Equal(4,(await Do(staff,new("sync"))).PeerReadThrough);
        await Do(staff,new("end",job.Id));
        Assert.Equal(0,(await Do(client,new("sync"))).PeerReadThrough);
    }

    [Fact] public async Task TeamInvitationAndAttributedHistory(){
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"test"))).Jobs);
        Assert.Equal("3TCloud",job.Source);
        await Do(staff,new("accept",job.Id));
        Assert.NotNull((await Do(boss,new("transfer",job.Id,11))).Error);
        Assert.Null((await Do(staff,new("transfer",job.Id,12))).Error);
        Assert.Null(Assert.Single((await Do(boss,new("sync"))).Jobs).Started);
        Assert.NotNull((await Do(boss,new("chat",job.Id,Text:"before"))).Error);
        Assert.Null((await Do(boss,new("accept",job.Id))).Error);
        await Do(staff,new("chat",job.Id,Text:"one"));
        await Do(client,new("chat",job.Id,Text:"two"));
        await Do(boss,new("chat",job.Id,Text:"three"));
        desk=new(new FileDeskStore(folder),clock);
        var view=await Do(staff,new("sync"));
        Assert.Equal(new[]{11,0,12},view.Lines.Select(l=>l.SenderId));
        Assert.Equal("Sơn",view.Jobs.Single().Members![1].From);
        Assert.Equal(2,view.Agents.Count(a=>a.Started!=null));
        await Do(client,new("end",job.Id));
        await Do(client,new("rate",job.Id,Stars:5));
        var saved=(await new FileDeskStore(folder).Load(default)).Single();
        Assert.Equal(3,saved.Transcript!.Length);
        Assert.Equal(12,saved.StaffId);
        Assert.Empty((await Do(client,new("reviews",StaffId:11))).Reviews!);
        Assert.Single((await Do(client,new("reviews",StaffId:12))).Reviews!);
    }

    [Fact] public async Task DeclineRequiresAssignedStaffAndReasonAndPersists()
    {
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"Nội dung gốc"))).Jobs);
        var reject=new DeskCommand("decline",job.Id,Text:"  Bận họp  ");
        Assert.NotNull((await Do(client,reject)).Error);
        Assert.NotNull((await Do(boss,reject)).Error);
        Assert.NotNull((await Do(staff,reject with {Text="  "})).Error);
        Assert.NotNull((await Do(staff,reject with {Text=new string('a',1001)})).Error);
        Assert.Null((await Do(staff,reject)).Error);
        var saved=Assert.Single(await new FileDeskStore(folder).Load(default));
        Assert.Equal("Từ chối hỗ trợ với lý do: Bận họp",saved.Content);
        Assert.Equal(job.Content,saved.OriginalContent);
        Assert.True(saved.Cancelled);
        Assert.Null(saved.Started);
        Assert.NotNull(saved.Ended);
        Assert.Equal(0,saved.Seconds);
        desk=new(new FileDeskStore(folder),clock);
        Assert.Empty((await Do(staff,new("sync"))).Jobs);
        Assert.NotNull((await Do(staff,reject)).Error);
        Assert.NotNull((await Do(staff,new("accept",job.Id))).Error);
        Assert.NotNull((await Do(client,new("rate",job.Id,Stars:5))).Error);
        Assert.False((await Do(other,new("sync",job.Id))).Declined);
        var notice=await Do(client,new("sync",job.Id));
        Assert.True(notice.Declined);
        Assert.Empty(notice.Jobs);
        var next=Assert.Single((await Do(client,new("create",StaffId:11,Text:"B"))).Jobs);
        Assert.Null((await Do(staff,new("accept",next.Id))).Error);
        Assert.NotNull((await Do(staff,reject with {Id=next.Id})).Error);
    }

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
        var shared=Assert.Single((await Do(other,new("create",Text:"B"))).Jobs);
        Assert.Equal(0,shared.StaffId);
        Assert.Contains((await Do(staff,new("sync"))).Jobs,j=>j.Id==shared.Id);
        Assert.NotNull((await Do(staff,new("accept",shared.Id))).Error);
        Assert.Null((await Do(boss,new("accept",shared.Id))).Error);
    }

    [Fact] public async Task HistoryDurationReviewOnceAndSharedQueue()
    {
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"test"))).Jobs);
        await Do(staff,new("accept",job.Id));
        Assert.NotNull((await Do(client,new("rate",job.Id,Stars:5))).Error);
        clock.Time=clock.Time.AddMinutes(7);
        await Do(staff,new("end",job.Id));
        Assert.Equal(420,Assert.Single((await Do(client,new("sync"))).Jobs).Seconds);
        Assert.NotNull((await Do(other,new("rate",job.Id,Stars:1))).Error);
        Assert.NotNull((await Do(client,new("rate",job.Id,Stars:6))).Error);
        var rated=await Do(client,new("rate",job.Id,Stars:4,Text:"Tốt"));
        Assert.Equal(job.Id,rated.RatedRequest);
        var retry=await Do(client,new("rate",job.Id,Stars:4,Text:"Tốt"));
        Assert.Equal(job.Id,retry.RatedRequest);
        Assert.Equal(rated.RatingRevision,retry.RatingRevision);
        Assert.Equal(1,retry.Agents.First().Votes);
        Assert.NotNull((await Do(client,new("rate",job.Id,Stars:5))).Error);
        desk=new(new FileDeskStore(folder),clock);
        Assert.Equal(4,(await Do(client,new("sync"))).Agents.First().Average);
        Assert.Equal("Tốt",Assert.Single((await Do(client,new("reviews",StaffId:11))).Reviews!).Comment);
        Assert.Equal(0,Assert.Single((await Do(client,new("create",Text:"B"))).Jobs).StaffId);
    }

    [Fact] public async Task NamedRequestsComeFirstAndStayPrivate()
    {
        var general=Assert.Single((await Do(client,new("create",Text:"A"))).Jobs);
        clock.Time=clock.Time.AddMinutes(1);
        var named=Assert.Single((await Do(other,new("create",StaffId:11,Text:"B"))).Jobs);
        var queue=(await Do(staff,new("sync"))).Jobs;
        Assert.Equal(new[]{named.Id,general.Id},queue.Select(j=>j.Id));
        Assert.False(queue[0].Automatic);
        Assert.True(queue[1].Automatic);
        Assert.Equal(general.Id,Assert.Single((await Do(boss,new("sync"))).Jobs).Id);
        await Do(client,new("end",general.Id));
        Assert.Empty((await Do(boss,new("sync"))).Jobs);
        Assert.NotNull((await Do(boss,new("accept",general.Id))).Error);
    }

    [Fact] public async Task SharedDeclineIsPrivateAndDoesNotCloseRequest()
    {
        var job=Assert.Single((await Do(client,new("create",Text:"A",Machine:"PC"))).Jobs);
        var reject=new DeskCommand("decline",job.Id,Text:"Đang bận");
        Assert.NotNull((await Do(staff,reject with {Text=" "})).Error);
        Assert.Empty((await Do(staff,reject)).Jobs);
        desk=new(new FileDeskStore(folder),clock);
        Assert.Empty((await Do(staff,new("sync"))).Jobs);
        Assert.NotNull((await Do(staff,new("accept",job.Id))).Error);
        var waiting=Assert.Single((await Do(boss,new("sync"))).Jobs);
        Assert.Null(waiting.Declines);
        Assert.Empty(waiting.Address);
        Assert.Empty(waiting.Machine);
        Assert.Null(Assert.Single((await Do(client,new("sync"))).Jobs).Declines);
        Assert.Null((await Do(boss,new("accept",job.Id))).Error);
        var saved=Assert.Single(await new FileDeskStore(folder).Load(default));
        Assert.Equal(12,saved.StaffId);
        Assert.Equal("A",saved.Content);
        Assert.Equal("Từ chối hỗ trợ với lý do: Đang bận",Assert.Single(saved.Declines!).Content);
    }

    [Fact] public async Task ExactlyOneStaffCanClaimSharedRequest()
    {
        var job=Assert.Single((await Do(client,new("create",Text:"A"))).Jobs);
        Assert.Null(job.Started);
        Assert.Equal(job.Id,Assert.Single((await Do(staff,new("sync"))).Jobs).Id);
        Assert.Equal(job.Id,Assert.Single((await Do(boss,new("sync"))).Jobs).Id);
        var accept=new DeskCommand("accept",job.Id);
        var claims=await Task.WhenAll(Do(staff,accept),Do(boss,accept));
        Assert.Single(claims,r=>r.Error==null);
        var winner=claims[0].Error==null?staff:boss;
        var loser=winner==staff?boss:staff;
        desk=new(new FileDeskStore(folder),clock);
        var active=Assert.Single((await Do(client,new("sync"))).Jobs);
        Assert.Equal(winner.Staff!.Id,active.StaffId);
        Assert.True(active.Automatic);
        Assert.NotNull(active.Started);
        Assert.Empty((await Do(loser,new("sync"))).Jobs);
        Assert.NotNull((await Do(loser,new("chat",job.Id,Text:"x"))).Error);
        Assert.NotNull((await Do(loser,new("end",job.Id))).Error);
        Assert.Null((await Do(winner,new("end",job.Id))).Error);
        Assert.Null((await Do(client,new("rate",job.Id,Stars:4))).Error);
        Assert.Equal(4,(await Do(client,new("sync"))).Agents.Single(a=>a.Id==winner.Staff.Id).Average);
    }

    [Fact] public async Task GroupRosterAndFourIndependentInvitations(){
        var third=new Actor(new StaffIdentity(13,"Bình"),null,"ip5");
        var fourth=new Actor(new StaffIdentity(14,"Lan"),null,"ip6");
        var people=new[]{staff,boss,third,fourth};
        online=people.Select(p=>p.Staff!).ToArray();
        var id=Assert.Single((await Do(client,new("create",StaffId:11,Text:"test"))).Jobs).Id;
        await Do(staff,new("accept",id));
        Assert.Equal(-1,await desk.CallSlot(id,client,default));
        for(int i=1;i<4;i++){
            Assert.Null((await Do(people[i-1],new("transfer",id,11+i))).Error);
            Assert.Equal(-1,await desk.CallSlot(id,people[i],default));
            Assert.Null((await Do(people[i],new("accept",id))).Error);
            Assert.Equal(0,await desk.CallSlot(id,client,default));
            for(int j=0;j<=i;j++)Assert.Equal(j+1,await desk.CallSlot(id,people[j],default));
        }
        Assert.Equal(-1,await desk.CallSlot(id,other,default));
        var token=Guid.NewGuid();
        Assert.Null((await Do(client,new("media",id,OfferId:token))).Error);
        foreach(var person in people){
            var offer=(await Do(person,new("sync"))).Media!;
            Assert.Equal(person.Staff!.Id,offer.StaffId);
            Assert.Equal(token,offer.Token);
        }
        await Do(client,new("end",id));
        foreach(var person in people)Assert.Equal(-1,await desk.CallSlot(id,person,default));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GroupScreenOffersAreIndependent(bool declineFirst){
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"test"))).Jobs);
        await Do(staff,new("accept",job.Id));
        await Do(staff,new("transfer",job.Id,12));
        await Do(boss,new("accept",job.Id));
        var token=Guid.NewGuid();
        Assert.Null((await Do(client,new("media",job.Id,OfferId:token))).Error);
        Assert.True((await Do(boss,new("sync"))).Media!.GroupInvite);
        Assert.Equal(11,(await Do(staff,new("sync"))).Media!.StaffId);
        Assert.Equal(12,(await Do(boss,new("sync"))).Media!.StaffId);
        var a=Guid.NewGuid().ToString("N");var b=Guid.NewGuid().ToString("N");
        if(declineFirst)Assert.Null((await Do(staff,new("cancel-media",job.Id,OfferId:token))).Media);
        else Assert.Null((await Do(staff,new("share",job.Id,Text:"A",Nonce:a,OfferId:token))).Error);
        Assert.Null((await Do(boss,new("share",job.Id,Text:"B",Nonce:b,OfferId:token))).Error);
        var todo=declineFirst?new[]{b}:new[]{a,b};
        foreach(var _ in todo){
            var result=await Do(client,new("sync"));
            var nonce=result.ShareNonce!;
            Assert.Contains(nonce,todo);
            Assert.Equal(nonce==a?11:12,result.Media!.StaffId);
            Assert.Null((await Do(client,new("answer",job.Id,Text:"box"+nonce,Nonce:nonce))).Error);
        }
        Assert.Null((await Do(staff,new("sync",Nonce:b))).ShareBox);
        Assert.Equal("box"+b,(await Do(boss,new("sync",Nonce:b))).ShareBox);
        if(!declineFirst)Assert.Equal("box"+a,(await Do(staff,new("sync",Nonce:a))).ShareBox);
    }
    [Fact] public async Task MediaOfferBoundToCustomerAndAcceptedOnce(){
        var job=Assert.Single((await Do(client,new("create",Text:"test"))).Jobs);
        await Do(boss,new("accept",job.Id));
        var id=Guid.NewGuid();
        var request=new DeskCommand("media",job.Id,StaffId:boss.Staff!.Id,OfferId:id,WithAudio:true);
        Assert.NotNull((await Do(other,request)).Error);
        Assert.NotNull((await Do(boss,request)).Error);
        Assert.True((await Do(client,request)).Media!.Audio);
        Assert.Equal(id,(await Do(boss,new("sync"))).Media!.Token);
        var accept=new DeskCommand("share",job.Id,Text:"key",Nonce:Guid.NewGuid().ToString("N"),OfferId:id);
        Assert.NotNull((await Do(boss,accept with {OfferId=Guid.NewGuid()})).Error);
        Assert.Null((await Do(boss,accept)).Error);
        Assert.Equal(accept.Nonce,(await Do(client,new("sync"))).Media!.Challenge);
        Assert.Null((await Do(client,new("answer",job.Id,Nonce:accept.Nonce))).Media);
        Assert.NotNull((await Do(boss,accept)).Error);
        var next=Guid.NewGuid();
        Assert.Null((await Do(client,request with {OfferId=next})).Error);
        Assert.Null((await Do(boss,new("cancel-media",job.Id,OfferId:next))).Media);
        Assert.NotNull((await Do(boss,accept with {OfferId=next})).Error);
        var expired=Guid.NewGuid();
        await Do(client,request with {OfferId=expired});
        clock.Time=clock.Time.AddSeconds(80);
        Assert.Null((await Do(boss,accept with {OfferId=expired})).Error);
        clock.Time=clock.Time.AddSeconds(11);
        var after=await Do(client,new("sync"));
        Assert.Null(after.Media);
        Assert.Null(after.ShareKey);
    }
    [Fact] public async Task SharedQueueAndShareConsent()
    {
        online=[];
        Assert.NotNull((await Do(client,new("create",Text:"test"))).Error);
        online=[staff.Staff!];
        var job=Assert.Single((await Do(client,new("create",Text:"test"))).Jobs);
        online=[boss.Staff!];
        Assert.Equal(0,Assert.Single((await Do(client,new("sync"))).Jobs).StaffId);
        Assert.Equal(job.Id,Assert.Single((await Do(boss,new("sync"))).Jobs).Id);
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