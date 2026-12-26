using ThreeTView.Signaling;
using ThreeTView.Support;
using ThreeTView.Signaling.Tests;
using Xunit;

public sealed partial class DeskTests {
    Actor AddStaff(int id){
        var actor=new Actor(new StaffIdentity(id,"NV"+id),null,"ip"+id);
        online=[..online,actor.Staff!];return actor;
    }
    async Task<Guid> StartNamed(){
        var job=Assert.Single((await Do(client,new("create",StaffId:11,Text:"Kiểm tra hóa đơn"))).Jobs);
        Assert.Null((await Do(staff,new("accept",job.Id))).Error);
        return job.Id;
    }
    [Theory]
    [InlineData("parallel")][InlineData("host-invite")][InlineData("expire")]
    [InlineData("revoke")][InlineData("disconnect")][InlineData("join")]
    public async Task PickupTransferReverse(string outcome){
        var third=AddStaff(13);var fourth=AddStaff(14);var fifth=AddStaff(15);
        var id=Assert.Single((await Do(client,new("create",StaffId:11,Text:"Hóa đơn"))).Jobs).Id;
        foreach(var who in new[]{third,fourth,boss}){
            Assert.Null((await Do(who,new("pickup",id))).Error);
            var token=Assert.Single((await Do(client,new("sync"))).Pickups!).Token;
            Assert.Null((await Do(client,new(who==boss?"approvePickup":"rejectPickup",id,OfferId:token))).Error);
            Assert.NotNull((await Do(client,new("approvePickup",id,OfferId:token))).Error);
        }
        async Task<Job> Sync()=>Assert.Single((await Do(client,new("sync"))).Jobs);
        var initial=await Sync();
        Assert.Equal(new[]{13,14,12},initial.PickupHistory!.Select(d=>d.StaffId));
        Assert.Equal(new[]{false,false,true},initial.PickupHistory!.Select(d=>d.Accepted));
        async Task Join(Actor a,Actor b){
            Assert.Null((await Do(a,new("transfer",id,b.Staff!.Id))).Error);
            Assert.NotNull((await Do(b,new("chat",id,Text:"before"))).Error);
            Assert.Null((await Do(b,new("accept",id))).Error);
            Assert.Null((await Do(b,new("chat",id,Text:"tin "+b.Staff.Id))).Error);
        }
        await Join(boss,staff);
        await ControlHandoffProtocolTests.RunReverse(outcome,async ()=>{
            Assert.NotNull((await Do(third,new("pickup",id))).Error);
            await Join(staff,third);
            Assert.Equal(2,await desk.CallSlot(id,staff,default));
        },async ()=>{
            await Join(third,fourth);
            Assert.NotNull((await Do(fourth,new("transfer",id,15))).Error);
            Assert.Equal(-1,await desk.CallSlot(id,fifth,default));
        });
        var group=await Sync();
        Assert.Equal(initial.Started,group.Started);
        Assert.Equal(new[]{12,11,13,14},group.Members!.Select(m=>m.Id));
        Assert.Equal(new[]{11,13,14},(await Do(client,new("sync"))).Lines.Select(l=>l.SenderId));
        Assert.Null((await Do(staff,new("end",id))).Error);
        Assert.Null((await Do(client,new("rate",id,Stars:5))).Error);
        Assert.Single((await Do(client,new("reviews",StaffId:14))).Reviews!);
        Assert.Empty((await Do(client,new("reviews",StaffId:12))).Reviews!);
    }
    [Fact] public async Task BusyInviteCannotBlockNextTransfer(){
        var third=AddStaff(13);
        var id=await StartNamed();
        await Do(staff,new("transfer",id,12));
        var another=Assert.Single((await Do(other,new("create",StaffId:12,Text:"Khác"))).Jobs);
        Assert.Null((await Do(boss,new("accept",another.Id))).Error);
        Assert.Null((await Do(staff,new("transfer",id,third.Staff!.Id))).Error);
        Assert.NotNull((await Do(boss,new("accept",id))).Error);
    }
    [Fact] public async Task OfflineInviteDoesNotRevive(){
        var id=await StartNamed();
        await Do(staff,new("transfer",id,12));
        online=[staff.Staff!];await Do(client,new("sync"));
        desk=new(new FileDeskStore(folder),clock);
        online=[staff.Staff!,boss.Staff!];
        Assert.NotNull((await Do(boss,new("accept",id))).Error);
    }
    [Fact] public async Task TwoTransfersOneWinner(){
        var id=await StartNamed();
        var third=AddStaff(13);
        var job=Assert.Single((await Do(other,new("create",StaffId:13,Text:"test"))).Jobs);
        Assert.Null((await Do(third,new("accept",job.Id))).Error);
        Assert.Null((await Do(third,new("transfer",job.Id,12))).Error);
        Assert.Null((await Do(staff,new("transfer",id,12))).Error);
        var results=await Task.WhenAll(Task.Run(()=>Do(boss,new("accept",job.Id))),Task.Run(()=>Do(boss,new("accept",id))));
        Assert.Equal(1,results.Count(r=>r.Error==null));
        var winner=Assert.Single((await Do(boss,new("sync"))).Jobs);
        Assert.Equal(2,winner.Members!.Length);
        Assert.Null((await Do(boss,new("end",winner.Id))).Error);
        Assert.Empty((await Do(boss,new("sync"))).Jobs);
    }
    [Fact] public async Task TransferDeclineThenRetry(){
        var id=await StartNamed();
        Assert.Null((await Do(staff,new("transfer",id,12))).Error);
        Assert.Null((await Do(boss,new("decline",id))).Error);
        Assert.NotNull((await Do(boss,new("accept",id))).Error);
        Assert.Null((await Do(staff,new("transfer",id,12))).Error);
        Assert.Null((await Do(boss,new("accept",id))).Error);
        Assert.NotNull((await Do(boss,new("accept",id))).Error);
        Assert.Equal(2,Assert.Single((await Do(client,new("sync"))).Jobs).Members!.Length);
    }
    [Fact] public async Task PickupRaceWithOriginalStaff(){
        var id=Assert.Single((await Do(client,new("create",StaffId:11,Text:"race"))).Jobs).Id;
        await Do(boss,new("pickup",id));
        var token=Assert.Single((await Do(client,new("sync"))).Pickups!).Token;
        var results=await Task.WhenAll(Task.Run(()=>Do(staff,new("accept",id))),Task.Run(()=>Do(client,new("approvePickup",id,OfferId:token))));
        Assert.Equal(1,results.Count(r=>r.Error==null));
        var view=await Do(client,new("sync"));
        Assert.Empty(view.Pickups!);Assert.Single(Assert.Single(view.Jobs).Members!);
    }
}
