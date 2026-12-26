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
        old.SetReady(true);old.StartedAt=DateTimeOffset.UtcNow.AddMinutes(-18);old.Add(false,"Tin trước khi đổi vai");
        var invite=JsonSerializer.SerializeToElement(new{inviteId="same",expires=DateTimeOffset.UtcNow.AddSeconds(20)});
        old.MediaIntent[1]=old.MediaIntent[2]=true;
        old.RememberSwap(invite);old.DetachMediaIntent();old.SetReady(false);
        old.TransferSwap(next,invite);
        Assert.Empty(next.Messages);
        next.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,chatEpoch=2,reverseInvitation=id}));
        Assert.Equal(count,next.Messages.Count);
        Assert.Equal(count>0,next.MediaIntent[1]);Assert.Equal(count>0,next.MediaIntent[2]);
        if(count>0)Assert.Equal(old.StartedAt,next.StartedAt);
        next.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,chatEpoch=2,reverseInvitation=id}));
        Assert.Equal(count,next.Messages.Count);
    }
    [Fact]
    public void OnlyControllersOfTheSameComputerShareARoom(){
        using var workspace=new ChatWorkspaceViewModel();
        var copies=new List<string>();var stopped=new List<string>();
        ChatViewModel Link(string name,bool incoming){
            var chat=new ChatViewModel(_=>Task.CompletedTask,()=>{});
            chat.SendRoomCopy=(text,author,epoch)=>{if(author!=" /members/ ")copies.Add(name+":"+text);return Task.CompletedTask;};
            chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
            workspace.Upsert(name,name,chat,new ActionCommand(()=>stopped.Add(name)),incoming:incoming);
            return chat;
        }
        var x=Link("X",false);var y=Link("Y",false);
        Assert.False(workspace.HasGroup);
        Assert.Single(workspace.MembersFor(workspace.Selected!));
        var b=Link("B",true);b.StartedAt=DateTimeOffset.UtcNow.AddMinutes(-20);
        var c=Link("C",true);
        Assert.Equal(b.StartedAt,workspace.All.Chat.StartedAt);
        Assert.Equal(2,workspace.MembersFor(workspace.All).Length);
        void Message(ChatViewModel source,string sender="",long epoch=1)=>source.ObserveMessage(
            JsonSerializer.SerializeToElement(new{local=false,roomSender=sender,text="Hi",chatEpoch=epoch}));
        Message(x);Message(y);Message(b,"",2);Message(b,"forwarded");Assert.Empty(copies);
        Message(b);Assert.Equal("C:Hi",Assert.Single(copies));copies.Clear();
        void Disconnect(ChatViewModel source,string peer,long epoch=1)=>source.ObserveMessage(
            JsonSerializer.SerializeToElement(new{local=false,roomSender=" /members/ ",text=JsonSerializer.Serialize(new{disconnect=0,peer}),chatEpoch=epoch}));
        Disconnect(x,"Máy-đối-tác");Disconnect(b,"wrong");Disconnect(b,"Máy-đối-tác",2);
        Assert.Empty(stopped);
        Disconnect(b,"Máy-đối-tác");Disconnect(c,"Máy-đối-tác");
        Assert.Equal(new[]{"C","B"},stopped);
        workspace.Remove("B");Message(c);Assert.Empty(copies);Assert.False(workspace.HasGroup);
        Assert.False(x.InGroup);Assert.False(y.InGroup);
    }
}
