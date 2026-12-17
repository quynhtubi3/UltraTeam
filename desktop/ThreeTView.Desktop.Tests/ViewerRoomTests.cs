using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;

public sealed class ViewerRoomTests {
    [Theory]
    [InlineData("same",1)]
    [InlineData("different",0)]
    public void ReverseChatRestoresOnlyForExactGrant(string id,int count){
        var old=new ChatViewModel(_=>Task.CompletedTask,()=>{});
        var next=new ChatViewModel(_=>Task.CompletedTask,()=>{});
        old.SetReady(true);old.Add(false,"Tin trước khi đổi vai");
        var invite=JsonSerializer.SerializeToElement(new{inviteId="same",expires=DateTimeOffset.UtcNow.AddSeconds(20)});
        old.RememberSwap(invite);old.SetReady(false);
        old.TransferSwap(next,invite);
        Assert.Empty(next.Messages);
        next.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,chatEpoch=2,reverseInvitation=id}));
        Assert.Equal(count,next.Messages.Count);
        next.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,chatEpoch=2,reverseInvitation=id}));
        Assert.Equal(count,next.Messages.Count);
    }
    [Fact]
    public void OnlyCurrentOutgoingMembersShareTextAcrossRoleChange(){
        var dispatcher=Dispatcher.CurrentDispatcher;
        var model=new MainViewModel(Path.GetTempPath(),dispatcher);
        RemoteSession Outgoing(string id,bool group=true,MainViewModel? controller=null){
            controller??=model;
            var session=new RemoteSession(id,id,dispatcher,_=>Task.CompletedTask,CancellationToken.None);
            controller.AttachViewerRoom(session);
            controller.Sessions.Add(session);
            session.Chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=group,chatEpoch=1}));
            return session;
        }
        var b=Outgoing("12345678");
        var c=Outgoing("23456789");
        var legacy=Outgoing("34567890",false);
        b.Chat.SetPeerComputerName("PC-B");
        var copies=new List<(string To,string Text,string Sender,long Epoch)>();
        foreach(var member in model.Sessions){
            member.Chat.SendRoomCopy=(text,sender,epoch)=>{
                copies.Add((member.TargetId,text,sender,epoch));
                member.Chat.ObserveMessage(JsonSerializer.SerializeToElement(new{local=true,text,roomSender=sender,sequence=7,chatEpoch=epoch}));
                return Task.CompletedTask;
            };
        }
        void Message(ChatViewModel chat,string text,bool local=false,long epoch=1)=>
            chat.ObserveMessage(JsonSerializer.SerializeToElement(new{local,text,chatEpoch=epoch,sequence=3}));
        Message(b.Chat,"private from B");
        Assert.Empty(copies);
        Assert.Equal("private from B",Assert.Single(b.Chat.Messages).Text);
        b.Chat.ObserveMessage(JsonSerializer.SerializeToElement(new{local=false,text="hi from B",roomSender="",chatEpoch=1,sequence=4}));
        Assert.Equal((c.TargetId,"hi from B","PC-B",1L),Assert.Single(copies));
        Assert.Empty(c.Chat.Messages);
        copies.Clear();
        Message(legacy.Chat,"private");
        Message(b.Chat,"stale",epoch:2);
        Assert.Empty(copies);

        c.Chat.SetReady(false);
        model.Sessions.Remove(c);
        // C -> A is an incoming participant at A. It never joins A's outgoing room.
        var newRoom=model.Chat;
        newRoom.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
        Message(b.Chat,"after swap");
        Message(c.Chat,"late old message");
        Assert.Empty(newRoom.Messages);
        Message(newRoom,"from C in new room");
        Assert.Single(newRoom.Messages);
        Assert.Empty(copies);
        Assert.DoesNotContain(b.Chat.Messages,line=>line.Text=="from C in new room");

        // On physical B its incoming chat with A and outgoing chat with D
        // live in the same application. Only outgoing sessions share B's room.
        var atB=new MainViewModel(Path.GetTempPath(),dispatcher);
        var d=Outgoing("45678901",controller:atB);
        atB.Chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
        int sentToD=0;
        d.Chat.SendRoomCopy=(_,_,_)=>{sentToD++;return Task.CompletedTask;};
        Message(atB.Chat,"from A to B");
        Assert.Equal(0,sentToD);
        Message(d.Chat,"from D to B");
        Assert.DoesNotContain(atB.Chat.Messages,line=>line.Text=="from D to B");
        Assert.DoesNotContain(newRoom.Messages,line=>line.Text=="from D to B");
    }
}
