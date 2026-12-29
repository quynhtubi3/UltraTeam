using ThreeTView.Signaling;
using ThreeTView.Support;
using Xunit;

public sealed partial class DeskTests {
    [Fact] public async Task MultiRoomRoutesMessagesReceiptsAndHandshakes(){
        var a=await StartNamed();
        var b=Assert.Single((await Do(other,new("create",Text:"B",StaffId:11))).Jobs).Id;
        Assert.Null((await Do(staff,new("accept",b,FocusJob:b))).Error);
        Assert.NotNull((await Do(client,new("create",Text:"duplicate"))).Error);
        await Do(client,new("chat",a,Text:"one"));
        await Do(other,new("chat",b,Text:"two"));
        await Do(other,new("chat",b,Text:"⟦3TVR1:1:1⟧"));
        var view=await Do(staff,new("sync",FocusJob:a,ReadJob:a,ReadThrough:2));
        Assert.Equal("one",Assert.Single(view.Lines).Text);
        Assert.Equal(0,view.Jobs.Single(j=>j.Id==a).Unread);
        Assert.Equal(1,view.Jobs.Single(j=>j.Id==b).Unread);
        Assert.Equal(0,(await Do(other,new("sync"))).PeerReadThrough);
        Assert.Equal(2,(await Do(client,new("sync"))).PeerReadThrough);
        var nonce=Guid.NewGuid().ToString("N");
        foreach(var id in new[]{a,b})
            Assert.Null((await Do(staff,new("share",id,Text:"key",Nonce:nonce,FocusJob:id))).Error);
        await Do(client,new("answer",a,Text:"boxA",Nonce:nonce));
        await Do(other,new("answer",b,Text:"boxB",Nonce:nonce));
        Assert.Equal("boxB",(await Do(staff,new("sync",FocusJob:b,Nonce:nonce))).ShareBox);
        Assert.Equal("boxA",(await Do(staff,new("sync",FocusJob:a,Nonce:nonce))).ShareBox);
        Assert.NotNull((await Do(other,new("end",a))).Error);
        var left=await Do(staff,new("end",a,FocusJob:a));
        Assert.Equal(b,left.FocusJob);
        Assert.Equal("two",left.Lines.First().Text);
    }

    [Fact] public async Task TenIndependentRoomsAndOneRequestPerCustomer(){
        var customers=Enumerable.Range(0,10).Select(i=>new Actor(null,new Customer("client"+i,"user"+i,"Client "+i,0),"local")).ToArray();
        var ids=await Task.WhenAll(customers.Select(async customer=>{
            var attempts=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>Do(customer,new("create",Text:"test",StaffId:11))));
            var id=Assert.Single(Assert.Single(attempts,v=>v.Error==null).Jobs).Id;
            Assert.Null((await Do(staff,new("accept",id,FocusJob:id))).Error);
            await Do(customer,new("chat",id,Text:customer.Client!.Name));
            return id;
        }));
        for(int i=0;i<ids.Length;i++){
            var id=ids[i];
            var view=await Do(staff,new("sync",FocusJob:id,ReadJob:i==0?default:ids[i-1],ReadThrough:2));
            Assert.Equal(10,view.Jobs.Length);
            Assert.Equal(10-i,view.Jobs.Sum(j=>j.Unread));
            Assert.Equal(customers[i].Client!.Name,Assert.Single(view.Lines).Text);
            Assert.Equal(11,await desk.CallOwner(id,staff,default));
            Assert.Equal(11,await desk.CallOwner(id,customers[i],default));
            Assert.Equal(0,await desk.CallOwner(id,customers[(i+1)%10],default));
        }
    }

    [Fact] public async Task MultiRoomPickupAndTransfer(){
        var a=await StartNamed();
        var b=Assert.Single((await Do(other,new("create",Text:"B",StaffId:12))).Jobs).Id;
        Assert.Null((await Do(staff,new("pickup",b,FocusJob:a))).Error);
        var offer=Assert.Single((await Do(other,new("sync"))).Pickups!);
        var reply=await Do(other,new("approvePickup",b,OfferId:offer.Token));
        Assert.Null(reply.Error);
        Assert.Equal(2,(await Do(staff,new("sync",FocusJob:b))).Jobs.Length);
        await Do(staff,new("transfer",a,12,FocusJob:a));
        Assert.Null((await Do(boss,new("accept",a,FocusJob:a))).Error);
        await Do(staff,new("transfer",b,12,FocusJob:b));
        Assert.Null((await Do(boss,new("accept",b,FocusJob:b))).Error);
        Assert.Equal(2,(await Do(boss,new("sync",FocusJob:a))).Jobs.Length);
        Assert.Equal(0,await desk.CallSlot(a,client,default));
        Assert.Equal(-1,await desk.CallSlot(a,other,default));
        Assert.Equal(0,await desk.CallSlot(b,other,default));
        Assert.Equal(-1,await desk.CallSlot(b,client,default));
        var saved=SqlDeskStore.DecodeTranscript(SqlDeskStore.EncodeTranscript(reply.Jobs.Single()));
        Assert.True(Assert.Single(saved.Decisions).Accepted);
        Assert.Empty(saved.Lines);
        var mixed=reply.Jobs.Single() with {Transcript=[new ChatLine(false,"test",clock.Time)]};
        var encoded=SqlDeskStore.EncodeTranscript(mixed);
        Assert.Equal(2,System.Text.Json.JsonSerializer.Deserialize<ChatLine[]>(encoded)!.Length);
        Assert.Equal("test",Assert.Single(SqlDeskStore.DecodeTranscript(encoded).Lines).Text);
        Assert.Empty(SqlDeskStore.DecodeTranscript("[]").Decisions);
    }
}
