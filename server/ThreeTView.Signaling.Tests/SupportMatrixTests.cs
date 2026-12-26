using ThreeTView.Signaling;
using ThreeTView.Signaling.Tests;
using ThreeTView.Support;
using Xunit;

public sealed partial class DeskTests {
    public static IEnumerable<object[]> Masks => Enumerable.Range(0,16).Select(x=>new object[]{x});
    public static IEnumerable<object[]> Seeds => Enumerable.Range(0,48).Select(x=>new object[]{x});

    [Theory,MemberData(nameof(Masks))]
    public async Task AllGroupScreenReplies(int mask){
        var actors=new[]{staff,boss,AddStaff(13),AddStaff(14)};
        var id=await StartNamed();
        for(int i=1;i<4;i++){
            Assert.Null((await Do(actors[i-1],new("transfer",id,i+11))).Error);
            Assert.Null((await Do(actors[i],new("accept",id))).Error);
        }
        var token=Guid.NewGuid();
        Assert.Null((await Do(client,new("media",id,OfferId:token))).Error);
        var nonces=actors.Select(_=>Guid.NewGuid().ToString("N")).ToArray();
        bool Yes(int i)=>(mask&(1<<i))!=0;
        await Task.WhenAll(Enumerable.Range(0,4).Select(i=>Task.Run(async ()=>{
            var reply=Yes(i)?new DeskCommand("share",id,Text:"key"+i,Nonce:nonces[i],OfferId:token)
                :new DeskCommand("cancel-media",id,OfferId:token);
            Assert.Null((await Do(actors[i],reply)).Error);
        })));
        var answered=new HashSet<int>();
        foreach(var _ in Enumerable.Range(0,4).Where(Yes)){
            var pending=await Do(client,new("sync"));
            int ix=Array.IndexOf(nonces,pending.ShareNonce);
            Assert.InRange(ix,0,3);Assert.True(Yes(ix));Assert.True(answered.Add(ix));
            Assert.Equal(11+ix,pending.Media!.StaffId);Assert.Equal("key"+ix,pending.ShareKey);
            var response=new DeskCommand("answer",id,Text:"reply"+ix,Nonce:nonces[ix]);
            Assert.Null((await Do(client,response)).Error);
            Assert.NotNull((await Do(client,response)).Error);
        }
        Assert.Null((await Do(client,new("sync"))).Media);
        for(int i=0;i<4;i++){
            Assert.Null((await Do(actors[i],new("sync",Nonce:nonces[(i+1)%4]))).ShareBox);
            Assert.Equal(Yes(i)?"reply"+i:null,(await Do(actors[i],new("sync",Nonce:nonces[i]))).ShareBox);
            Assert.Null((await Do(actors[i],new("sync",Nonce:nonces[i]))).ShareBox);
        }
    }

    [Theory,MemberData(nameof(Seeds))]
    public async Task InterleavedRoster(int seed){
        var rand=new Random(seed);
        var candidates=new[]{boss,AddStaff(13),AddStaff(14),AddStaff(15)}.OrderBy(_=>rand.Next()).ToArray();
        var id=Assert.Single((await Do(client,new("create",StaffId:11,Text:"Test"))).Jobs).Id;
        var who=candidates[0];
        int declines=1+seed%4;
        for(int i=0;i<=declines;i++){
            var applicant=i==declines?who:candidates[1+i%3];
            Assert.Null((await Do(applicant,new("pickup",id))).Error);
            var offer=Assert.Single((await Do(client,new("sync"))).Pickups!);
            var action=new DeskCommand(i<declines?"rejectPickup":"approvePickup",id,OfferId:offer.Token);
            Assert.Null((await Do(client,action)).Error);
            Assert.NotNull((await Do(client,action)).Error);
        }
        var participants=new List<Actor>{who};
        async Task Add(Actor invited){
            var from=participants[rand.Next(participants.Count)];
            var cmd=new DeskCommand("transfer",id,invited.Staff!.Id);
            Assert.Null((await Do(from,cmd)).Error);
            if(rand.Next(2)==1){
                Assert.Null((await Do(invited,new("decline",id))).Error);
                Assert.Null((await Do(from,cmd)).Error);
            }
            Assert.Null((await Do(invited,new("accept",id))).Error);
            participants.Add(invited);
            foreach(var a in participants)Assert.Null((await Do(a,new("chat",id,Text:"M"+a.Staff!.Id))).Error);
        }
        await Add(staff);
        string[] variants={"join","parallel","host-invite","disconnect","expire","revoke"};
        await ControlHandoffProtocolTests.RunReverse(variants[seed%6],()=>Add(candidates[1]),()=>Add(candidates[2]));
        var current=await Do(client,new("sync"));var job=Assert.Single(current.Jobs);
        Assert.Equal(9,current.Lines.Length);
        Assert.Equal(declines+1,job.PickupHistory!.Length);
        Assert.Equal(participants.Select(a=>a.Staff!.Id),job.Members!.Select(m=>m.Id));
        Assert.NotNull((await Do(candidates[3],new("chat",id,Text:"outside"))).Error);
        Assert.NotNull((await Do(candidates[3],new("end",id))).Error);
        var endings=await Task.WhenAll(participants.Append(client).Select(a=>Task.Run(()=>Do(a,new("end",id)))));
        Assert.Single(endings,x=>x.Error==null);
        var ratings=await Task.WhenAll(Enumerable.Range(1,5).Select(i=>Task.Run(()=>Do(client,new("rate",id,Stars:i)))));
        Assert.Single(ratings,x=>x.Error==null);
        foreach(var a in participants){
            Assert.Equal(-1,await desk.CallSlot(id,a,default));
            var reviews=(await Do(client,new("reviews",StaffId:a.Staff!.Id))).Reviews!;
            Assert.Equal(a==participants[^1]?1:0,reviews.Length);
        }
    }
}
