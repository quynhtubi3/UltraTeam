using System.IO;
using System.Text.Json;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class ChatWorkspaceTests {
    [Fact] public async Task PrivateRoutingNeverFollowsSelectionOrBroadcastsImplicitly(){
        var aCalls=new List<string>();var bCalls=new List<string>();
        var a=new ChatViewModel(text=>{aCalls.Add(text);return Task.CompletedTask;});var b=new ChatViewModel(text=>{bCalls.Add(text);return Task.CompletedTask;});a.SetReady(true);b.SetReady(true);
        using var workspace=new ChatWorkspaceViewModel();workspace.Upsert("a","Máy A",a);workspace.Upsert("b","Máy B",b);
        Assert.Same(a,workspace.SelectedChat);a.Draft="Riêng A";workspace.Select("b");b.Draft="Riêng B";
        await b.SendTextAsync(b.Draft,b.Generation);Assert.Equal(new[]{"Riêng B"},bCalls);Assert.Empty(aCalls);Assert.Equal("Riêng A",a.Draft);
        workspace.Draft="Không tự broadcast";await workspace.SendAllAsync();Assert.Empty(workspace.Broadcasts);Assert.Empty(aCalls);
        workspace.Remove("b");Assert.False(workspace.IsAll);Assert.Same(a,workspace.SelectedChat);
    }
    [Fact] public async Task QuickLikeTargetsOnlySelectedRoomAndNeverEmptyEnter(){
        using var workspace=new ChatWorkspaceViewModel();
        var sent=new List<string>();
        foreach(var name in new[]{"A","B","C"}){
            var chat=new ChatViewModel(_=>throw new InvalidOperationException("Unexpected private message"));
            // Room membership updates share the channel with user messages.
            chat.SendRoomCopy=(text,sender,_)=>{if(sender=="")sent.Add(name+text);return Task.CompletedTask;};
            chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
            workspace.Upsert(name,name,chat,incoming:name!="C");
        }
        workspace.Selected=workspace.All;
        await workspace.SendAllAsync();Assert.Empty(sent);
        workspace.Draft="Xin chào";Assert.False(workspace.SendLike.CanExecute(null));
        workspace.Draft="";Assert.True(workspace.SendLike.CanExecute(null));
        workspace.SendLike.Execute(null);
        Assert.Equal(new[]{"A👍","B👍"},sent);
        Assert.Equal("👍",Assert.Single(workspace.Broadcasts).Text);
        workspace.Selected=workspace.Recipients.Single(item=>!item.IsAll);
        Assert.False(workspace.SendLike.CanExecute(null));
    }
    [Fact] public async Task ExplicitAllUsesRealAcknowledgementsAndPrivateHistoriesStaySeparate(){
        ChatViewModel? a=null,b=null;long sequence=10;
        a=new(text=>{a!.Add(true,text,++sequence);return Task.CompletedTask;});b=new(text=>{b!.Add(true,text,++sequence);return Task.CompletedTask;});a.SetReady(true);b.SetReady(true);
        foreach(var recipient in new[]{a,b}){
            recipient.SendRoomCopy=(text,sender,epoch)=>{
                if(sender=="")recipient.ObserveMessage(JsonSerializer.SerializeToElement(new{local=true,text,roomSender=sender,sequence=++sequence,chatEpoch=epoch}));
                return Task.CompletedTask;
            };
            recipient.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
        }
        using var workspace=new ChatWorkspaceViewModel();workspace.Upsert("a","A",a,incoming:true);workspace.Upsert("b","B",b,incoming:true);
        Assert.Single(workspace.Recipients,item=>item.IsAll);workspace.Selected=workspace.All;
        workspace.Draft="Xin chào cả hai";await workspace.SendAllAsync();
        var batch=Assert.Single(workspace.Broadcasts);Assert.Equal(2,batch.Deliveries.Count);Assert.All(batch.Deliveries,item=>Assert.Contains("chờ",item.Attempt.Status));
        a.Delivered(11);Assert.Equal("Đối tác đã nhận",batch.Deliveries[0].Attempt.Status);Assert.Contains("chờ",batch.Deliveries[1].Attempt.Status);
        a.Add(false,"Bí mật của A");Assert.DoesNotContain(b.Messages,line=>line.Text.Contains("Bí mật"));Assert.Single(workspace.Broadcasts);
        a.SetReady(false);Assert.Equal("Đối tác đã nhận",batch.Deliveries[0].Attempt.Status);
    }
    [Fact] public async Task BroadcastSnapshotCannotReachReplacementGenerationAfterAwait(){
        var gate=new TaskCompletionSource();var bCalls=0;
        var a=new ChatViewModel(_=>gate.Task);var b=new ChatViewModel(_=>{++bCalls;return Task.CompletedTask;});a.SetReady(true);b.SetReady(true);
        a.SendRoomCopy=(_,_,_)=>gate.Task;b.SendRoomCopy=(_,sender,_)=>{if(sender=="")++bCalls;return Task.CompletedTask;};
        foreach(var item in new[]{a,b})item.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
        using var workspace=new ChatWorkspaceViewModel();workspace.Upsert("a","A",a,incoming:true);workspace.Upsert("b","B",b,incoming:true);workspace.Selected=workspace.All;workspace.Draft="Không chuyển sang phiên mới";
        var sending=workspace.SendAllAsync();var sent=Assert.Single(workspace.Broadcasts);b.SetReady(false);b.SetReady(true);gate.SetResult();await sending;
        Assert.Equal(0,bCalls);Assert.Contains("Chưa gửi",sent.Deliveries[1].Attempt.Status);
    }
    [Fact] public void ArchivesAreBoundedReadOnlyAndDoNotRetainFileActionsOrPaths(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);chat.Files=new(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
        using var workspace=new ChatWorkspaceViewModel();workspace.Upsert("slot","Người xem",chat);
        for(var i=0;i<15;++i){chat.SetReady(true);chat.Add(false,"Nội dung "+i);chat.Files.SetReady(true);chat.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId=i.ToString(),name="a.txt",size=20,direction="in"}));chat.Files.Transfers[0].Path="C:\\private\\a.txt";chat.SetReady(false);}
        Assert.Same(chat,Assert.Single(workspace.Recipients,item=>!item.IsAll).Chat);
        Assert.Empty(chat.Messages);Assert.Empty(chat.History);
        workspace.Dispose();Assert.Empty(workspace.Recipients);
    }
    [Fact] public void SelectedGroupKeepsUnreadOnDockAndSendingTabUntilViewed(){
        ChatViewModel Peer(){
            var chat=new ChatViewModel(_=>Task.CompletedTask){SendRoomCopy=(_,_,_)=>Task.CompletedTask};
            chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
            return chat;
        }
        using var w=new ChatWorkspaceViewModel();var b=Peer();var c=Peer();
        w.Upsert("b","B",b,incoming:true);w.Upsert("c","C",c,incoming:true);w.Selected=w.All;
        for(int i=0;i<11;i++)b.ObserveMessage(JsonSerializer.SerializeToElement(new{local=false,roomSender="",text="test",chatEpoch=1}));
        Assert.Equal("9+",w.BadgeLabel);Assert.Equal("9+",b.BadgeLabel);Assert.Equal(0,c.BadgeCount);
        Assert.Equal(11,b.PreviewMessages.Count);Assert.Empty(b.Messages);Assert.Equal(11,w.All.Unread);
        w.MarkRoomViewed(w.All);Assert.Equal(0,w.BadgeCount);Assert.Equal(0,b.BadgeCount);
        w.ViewingRoom=()=>true;
        b.ObserveMessage(JsonSerializer.SerializeToElement(new{local=false,roomSender="",text="visible",chatEpoch=1}));
        Assert.Equal(0,w.BadgeCount);Assert.Equal(0,b.BadgeCount);
        w.ViewingRoom=()=>false;
        b.ObserveMessage(JsonSerializer.SerializeToElement(new{local=false,roomSender="",text="collapsed",chatEpoch=1}));
        Assert.Equal(1,w.BadgeCount);Assert.Equal(1,b.BadgeCount);
    }
    [Fact] public async Task GroupFileRecipientsStayOnApprovedLinks(){
        var offered=new List<string>();
        ChatViewModel Link(string name){
            var chat=new ChatViewModel(_=>Task.CompletedTask);
            chat.Files=new(_=>throw new InvalidOperationException("Unexpected private offer"),(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
            chat.Files.OfferInGroup=_=>{offered.Add(name);return Task.CompletedTask;};
            chat.Files.SetReady(true);
            chat.SendRoomCopy=(_,_,_)=>Task.CompletedTask;
            chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
            return chat;
        }
        using var w=new ChatWorkspaceViewModel();
        var b=Link("B");w.Upsert("B","B",b,incoming:true);Assert.False(w.HasGroup);Assert.False(b.InGroup);
        var c=Link("C");w.Upsert("C","C",c,incoming:true);Assert.True(w.HasGroup);Assert.True(b.InGroup);Assert.True(c.InGroup);
        var a=Link("A");w.Upsert("A","A",a,incoming:false);
        a.ObserveMessage(JsonSerializer.SerializeToElement(new{local=false,roomSender=" /members/ ",text=JsonSerializer.Serialize(new[]{"D"}),chatEpoch=1}));
        var rooms=w.Recipients.Where(r=>r.IsAll).ToArray();Assert.Equal(2,rooms.Length);
        var file=Path.GetTempFileName();
        try{
            w.Selected=w.All;
            await w.OfferGroupFiles(w.All,w.FileRecipients(),[file]);
            Assert.Equal(new[]{"B","C"},offered);offered.Clear();
            var incoming=rooms.Single(r=>r!=w.All);
            w.Selected=incoming;await w.OfferGroupFiles(incoming,w.FileRecipients(),[file]);
            Assert.Equal(new[]{"A"},offered);offered.Clear();
            var stale=w.FileRecipients();a.Files!.SetReady(false);a.Files.SetReady(true);
            await w.OfferGroupFiles(incoming,stale,[file]);Assert.Empty(offered);
            w.Remove("C");Assert.DoesNotContain(w.All,w.Recipients);
        }finally{File.Delete(file);}
    }
    [Fact] public void GroupReplacesOnlyItsPrivateRowsAndClosesEveryOriginalLink(){
        using var workspace=new ChatWorkspaceViewModel();
        var stopped=new List<string>();
        void Add(string name,bool group){
            var chat=new ChatViewModel(_=>Task.CompletedTask);
            if(group)chat.SendRoomCopy=(_,_,_)=>Task.CompletedTask;
            chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=group,chatEpoch=1}));
            workspace.Upsert(name,name,chat,new ActionCommand(()=>{stopped.Add(name);workspace.Remove(name);}),incoming:true);
        }
        Add("A",true);Add("B",true);Add("C",false);
        workspace.Select("B");
        Assert.Same(workspace.All,workspace.Selected);
        Assert.Equal(string.Join("  |  ",Environment.MachineName,"A","B"),workspace.All.MemberNames);
        Assert.Equal(new[]{"Nhóm chat","C"},workspace.Recipients.Select(r=>r.Name));
        workspace.All.Stop!.Execute(null);
        Assert.Equal(new[]{"A","B"},stopped);
        Assert.Equal("C",Assert.Single(workspace.Recipients).Name);
    }
    [Fact] public async Task MultiplePendingAcknowledgementsRemainExactAndBounded(){
        ChatViewModel? chat=null;long sequence=0;chat=new(text=>{chat!.Add(true,text,++sequence);return Task.CompletedTask;});chat.SetReady(true);
        var first=await chat.SendTextAsync("1",chat.Generation);var second=await chat.SendTextAsync("2",chat.Generation);
        chat.Delivered(1);Assert.Equal("Đối tác đã nhận",first.Status);Assert.NotEqual(first.Status,second.Status);chat.Delivered(2);Assert.Equal("Đối tác đã nhận",second.Status);
    }
    [Fact] public async Task FileQueueIsBoundedAndOldFailureCannotPumpNewSession(){
        var file=Path.GetTempFileName();var old=new TaskCompletionSource();var calls=0;
        var files=new FileTransferViewModel(_=>{++calls;return calls==1?old.Task:Task.CompletedTask;},(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
        try{
            files.SetReady(true);var first=files.OfferAsync(file);for(var i=0;i<50;++i)await files.OfferAsync(file);Assert.Equal(FileTransferViewModel.MaximumQueuedFiles,files.QueuedCount);
            files.SetReady(false);files.SetReady(true);await files.OfferAsync(file);await files.OfferAsync(file);Assert.Equal(1,files.QueuedCount);
            old.SetException(new IOException("fixture failure"));await first;Assert.Equal(2,calls);Assert.Equal(1,files.QueuedCount);
        }finally{File.Delete(file);}
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TextSplitsFileRunsEvenWhenOfferIdsArriveLater(bool group){
        using var workspace=new ChatWorkspaceViewModel();
        var chat=new ChatViewModel(_=>Task.CompletedTask);
        foreach(var member in new[]{chat,new ChatViewModel(_=>Task.CompletedTask)}){
            member.SendRoomCopy=(_,_,_)=>Task.CompletedTask;
            member.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=1}));
            member.Files=new(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
            member.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-state",ready=true,multiOffer=true}));
            if(group)workspace.Upsert(member,"Peer",member,incoming:true);
        }
        if(group)workspace.Selected=workspace.All;
        var history=group?workspace.RoomConversation:chat.History;
        PrivateFileMessage At(int index)=>group?Assert.IsType<GroupFileMessage>(history[index]).Batch:Assert.IsType<PrivateFileMessage>(history[index]);
        var path=Path.GetTempFileName();
        var files=chat.Files!;
        try{
            await files.OfferAsync(path,group);
            await files.OfferAsync(path,group);
            var first=At(0);Assert.Equal(2,first.Pending.Length);
            if(group){workspace.Draft="Hello";await workspace.SendAllAsync();}
            else chat.Add(true,"Hello");
            await files.OfferAsync(path,group);
            Assert.Equal(3,history.Count);
            var last=At(2);Assert.NotSame(first,last);Assert.Single(last.Pending);
            for(int i=0;i<3;i++)
                files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId=i.ToString(),name=Path.GetFileName(path),size=0,direction="out",inGroup=group}));
            files.Apply(JsonSerializer.SerializeToElement(new{type="file-complete",transferId="0",direction="out"}));
            Assert.Same(first,At(0));Assert.Same(last,At(2));
            Assert.Equal(new[]{"0","1"},first.Cards.Select(card=>card.Id));
            Assert.True(first.Cards[0].Done);
            Assert.Equal("2",Assert.Single(last.Cards).Id);
            Assert.Empty(first.Pending);Assert.Empty(last.Pending);
            Assert.Equal(3,history.Count);
            if(group)Assert.Equal("Hello",Assert.IsType<BroadcastMessage>(history[1]).Text);
            else Assert.Equal("Hello",Assert.IsType<ChatLine>(history[1]).Text);
        }finally{File.Delete(path);}
    }
    [Fact] public void TextAndFilesShareBoundedArrivalOrder(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);chat.Files=new(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);chat.SetReady(true);chat.Files.SetReady(true);
        chat.Add(false,"Trước tệp");chat.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId="1",name="a.txt",size=20,direction="in"}));chat.Add(true,"Sau tệp");
        Assert.IsType<ChatLine>(chat.History[0]);Assert.Single(Assert.IsType<PrivateFileMessage>(chat.History[1]).Cards);Assert.IsType<ChatLine>(chat.History[2]);
        for(var i=0;i<400;++i)chat.Add(false,"Tin "+i);Assert.Equal(ChatViewModel.MaximumHistory,chat.History.Count);
    }
    [Fact] public async Task QueuedPrivateFilesBecomeRowsInTheSameMessage(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);
        var files=new FileTransferViewModel(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
        chat.Files=files;chat.SetReady(true);files.SetReady(true);
        var path=Path.GetTempFileName();
        try{
            await files.OfferAsync(path);await files.OfferAsync(path);
            var bubble=Assert.IsType<PrivateFileMessage>(Assert.Single(chat.History));
            Assert.Equal(2,bubble.Pending.Length);
            Assert.DoesNotContain("xếp hàng",files.Status);
            files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId="first",name=Path.GetFileName(path),size=0,direction="out"}));
            Assert.Same(bubble,Assert.Single(chat.History));Assert.Single(bubble.Cards);Assert.Single(bubble.Pending);
            files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId="group",name="other.txt",size=1,direction="in",inGroup=true}));
            Assert.Single(bubble.Cards);
        }finally{File.Delete(path);}
    }
    [Fact] public async Task ResumedChannelKeepsHistoryButStartsFreshDeliveryTracking(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);
        chat.SetReady(true);chat.Add(true,"trước",1);
        chat.PauseChannel();chat.SetPermission(true);
        Assert.False(chat.Ready);Assert.Single(chat.History);
        chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,chatEpoch=2}));
        chat.Add(true,"sau",1);chat.Delivered(1);
        Assert.False(chat.Messages[0].Delivered);Assert.True(chat.Messages[1].Delivered);
        using var workspace=new ChatWorkspaceViewModel();
        foreach(var member in new[]{chat,new ChatViewModel(_=>Task.CompletedTask)}){
            member.SendRoomCopy=(_,_,_)=>Task.CompletedTask;
            member.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=3}));
            workspace.Upsert(member,"Máy",member,incoming:true);
        }
        workspace.Selected=workspace.All;workspace.Draft="nhóm";await workspace.SendAllAsync();
        chat.PauseChannel();Assert.Single(workspace.Broadcasts);Assert.False(chat.GroupReady);
        chat.ObserveChannel(JsonSerializer.SerializeToElement(new{ready=true,viewerRoom=true,chatEpoch=4}));
        Assert.Single(workspace.Broadcasts);chat.SetReady(false);Assert.Empty(chat.History);Assert.Empty(workspace.Broadcasts);
    }
    [Fact] public async Task LateFailureCannotRejectALaterSendInSameGeneration(){
        var gate=new TaskCompletionSource();var calls=0;ChatViewModel? chat=null;
        chat=new(text=>{chat!.Add(true,text,++calls);return calls==1?gate.Task:Task.CompletedTask;});chat.SetReady(true);
        var first=chat.SendTextAsync("1",chat.Generation);var second=await chat.SendTextAsync("2",chat.Generation);
        gate.SetException(new IOException("late fixture failure"));await first;chat.Delivered(2);Assert.Equal("Đối tác đã nhận",second.Status);
    }
    [Fact] public void FileChannelResetKeepsReadOnlyTimelineWithoutLiveActions(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);chat.Files=new(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);chat.SetReady(true);chat.Files.SetReady(true);
        chat.Files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId="old",name="a.txt",size=20,direction="in"}));chat.Files.SetReady(false);
        var card=Assert.Single(Assert.IsType<PrivateFileMessage>(Assert.Single(chat.History)).Cards);Assert.Null(card.AcceptCommand);Assert.Null(card.CancelCommand);Assert.False(card.Active);Assert.False(card.Done);Assert.Empty(chat.Files.Transfers);
    }
}