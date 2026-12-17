using System.IO;
using System.Text.Json;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class FileTransferViewModelTests {
    private static FileTransferViewModel Create(out List<(string Action,string Id,string Directory,bool Overwrite)> log){
        var calls=log=[];
        return new(
            path=>{calls.Add(("offer",path,"",false));return Task.CompletedTask;},
            (id,directory,overwrite)=>{calls.Add(("accept",id,directory,overwrite));return Task.CompletedTask;},
            id=>{calls.Add(("reject",id,"",false));return Task.CompletedTask;},
            id=>{calls.Add(("cancel",id,"",false));return Task.CompletedTask;});
    }
    private static JsonElement Event(string json)=>JsonSerializer.SerializeToElement(JsonDocument.Parse(json).RootElement.Clone());
    [Fact] public async Task OfferAcceptRejectCancelFlowUsesExplicitAcknowledgement(){
        var files=Create(out var log);
        Assert.False(files.Ready);
        files.SetPermission(true);files.SetReady(false);Assert.Empty(files.Transfers);
        files.Apply(Event("""{"type":"file-state","ready":true,"fileEpoch":9}"""));
        Assert.True(files.Ready);Assert.True(files.CanSend);
        files.Apply(Event("""{"type":"file-offer","transferId":"AABBCCDDEEFF00112233445566778899","name":"báo cáo cuối kỳ.pdf","size":1048576,"direction":"in"}"""));
        var card=Assert.Single(files.Transfers);
        Assert.True(card.AwaitingAccept);Assert.True(card.Incoming);
        Assert.Equal("Chờ nhận",card.RowStatus);Assert.Equal(1L*1024*1024,card.Size);
        Assert.Equal(1,files.AwaitingCount);Assert.Equal("",card.Warning);
        files.Apply(Event("""{"type":"file-offer","transferId":"11223344556677889900AABBCCDDEEFF","name":"setup.exe","size":2048,"direction":"in"}"""));
        var executable=files.Transfers[0];Assert.Contains("thực thi",executable.Warning);Assert.Contains("thực thi",executable.Status);
        Assert.Equal(2,files.AwaitingCount);
        string? requested=null;files.AcceptRequested+=item=>requested=item.Id;
        executable.AcceptCommand!.Execute(null);
        Assert.Equal("11223344556677889900AABBCCDDEEFF",requested);
        await files.AcceptAsync(executable,Path.GetTempPath(),false);
        Assert.Contains(log,item=>item.Action=="accept"&&item.Id=="11223344556677889900AABBCCDDEEFF"&&item.Directory==Path.GetTempPath()&&!item.Overwrite);
        files.Apply(Event("""{"type":"file-progress","transferId":"11223344556677889900AABBCCDDEEFF","direction":"in","transferred":1024,"size":2048,"rate":1024}"""));
        Assert.Equal(50,executable.Percent);Assert.Contains("1.0 KB / 2.0 KB",executable.Detail);
        card.RejectCommand!.Execute(null);
        Assert.Contains(log,item=>item.Action=="reject"&&item.Id=="AABBCCDDEEFF00112233445566778899");
        Assert.False(card.AwaitingAccept);Assert.True(card.Cancelled);
        Assert.Equal("Hủy nhận",card.RowStatus);
        files.Apply(Event("""{"type":"file-cancelled","transferId":"11223344556677889900AABBCCDDEEFF","direction":"in"}"""));
        Assert.True(executable.Cancelled);Assert.False(executable.Active);
        Assert.Equal(0,files.AwaitingCount);
    }
    [Fact] public void SuccessIsReportedOnlyAfterVerifiedComplete(){
        var files=Create(out _);files.SetPermission(true);
        files.Apply(Event("""{"type":"file-state","ready":true,"fileEpoch":3}"""));
        files.Apply(Event("""{"type":"file-offer","transferId":"AABBCCDDEEFF00112233445566778899","name":"report.txt","size":5,"direction":"out","status":"offering"}"""));
        var card=Assert.Single(files.Transfers);Assert.False(card.Done);Assert.True(card.Active);
        files.Apply(Event("""{"type":"file-progress","transferId":"AABBCCDDEEFF00112233445566778899","direction":"out","transferred":5,"size":5,"rate":0}"""));
        Assert.False(card.Done);Assert.DoesNotContain("xác minh",card.Status);
        Assert.Equal("Đã gửi",card.RowStatus);
        files.Apply(Event("""{"type":"file-complete","transferId":"AABBCCDDEEFF00112233445566778899","direction":"out","size":5,"sha256":"00","verified":true}"""));
        Assert.True(card.Done);Assert.False(card.Active);Assert.Contains("xác minh",card.Status);
        Assert.Equal("Đã nhận",card.RowStatus);
        files.Apply(Event("""{"type":"file-complete","transferId":"AABBCCDDEEFF00112233445566778899","direction":"in","size":5,"sha256":"00"}"""));
        Assert.True(card.Done);Assert.Equal(100,card.Percent);
    }
    [Fact] public void ErrorsAreMappedAndBoundedWithoutTransferId(){
        var files=Create(out _);files.SetPermission(true);
        files.Apply(Event("""{"type":"file-state","ready":true,"fileEpoch":1}"""));
        files.Apply(Event("""{"type":"file-error","transferId":"","direction":"out","code":"not-ready","fileEpoch":1}"""));
        Assert.Contains("đóng",files.Status);
        files.Apply(Event("""{"type":"file-error","transferId":"AABBCCDDEEFF00112233445566778899","direction":"out","code":"receiver-rejected","fileEpoch":1}"""));
        Assert.Empty(files.Transfers); // Unknown transfer ids never create cards.
        files.Apply(Event("""{"type":"file-offer","transferId":"AABBCCDDEEFF00112233445566778899","name":"a.txt","size":1,"direction":"out"}"""));
        files.Apply(Event("""{"type":"file-error","transferId":"AABBCCDDEEFF00112233445566778899","direction":"out","code":"checksum","fileEpoch":1}"""));
        Assert.True(files.Transfers[0].Failed);Assert.Contains("SHA-256",files.Transfers[0].Status);
        for(var i=0;i<40;i++)files.Apply(Event($$"""{"type":"file-offer","transferId":"{{i:X32}}","name":"f{{i}}.txt","size":1,"direction":"in"}"""));
        Assert.Equal(30,files.Transfers.Count);
        files.Apply(Event("""{"type":"file-state","ready":false,"fileEpoch":0}"""));
        Assert.False(files.Ready);Assert.Empty(files.Transfers);
    }
    [Fact] public async Task SendGuardsRejectMissingAndOversizedFiles(){
        var files=Create(out _);files.SetPermission(true);
        files.Apply(Event("""{"type":"file-state","ready":true,"fileEpoch":1}"""));
        var missing=Path.Combine(Path.GetTempPath(),"3tview-missing-"+Guid.NewGuid().ToString("N")+".bin");
        await files.OfferAsync(missing);
        Assert.Contains("Không tìm thấy",files.Status);
    }
    [Fact] public async Task MultiOfferListsBothDirectionsBeforeChoosingIndividualFiles(){
        var files=Create(out var calls);
        var chat=new ChatViewModel(_=>Task.CompletedTask){Files=files};
        files.SetPermission(true);
        files.Apply(Event("""{"type":"file-state","ready":true,"multiOffer":true}"""));
        var path=Path.GetTempFileName();
        try{
            for(int i=0;i<32;i++)await files.OfferAsync(path,i%2==0);
            for(int i=0;i<32;i++){
                Assert.Equal(i+1,calls.Count);
                foreach(var direction in new[]{"in","out"})
                    files.Apply(JsonSerializer.SerializeToElement(new{type="file-offer",transferId=direction+i,name="same.txt",direction,size=10,inGroup=i%2==0}));
            }
            Assert.Equal(64,files.Transfers.Count);
            Assert.Equal(32,files.AwaitingCount);
            Assert.Equal(32,files.GroupFileCount);
            var bubble=Assert.Single(chat.History.OfType<PrivateFileMessage>());
            Assert.Equal("16 tệp đến",bubble.IncomingSummary);
            Assert.Equal(32,bubble.Cards.Count);
            Assert.DoesNotContain(bubble.Cards,card=>card.InGroup);
            Assert.Empty(files.GroupPendingNames);Assert.Empty(files.PrivatePendingNames);
            TransferCard Row(int i)=>files.Transfers.Single(item=>item.Id=="in"+i);
            await files.AcceptAsync(Row(31),"folder31",false);
            await files.RejectAsync(Row(12));
            await files.AcceptAsync(Row(0),"folder0",false);
            Assert.Equal(29,files.AwaitingCount);
            Assert.True(Row(1).AwaitingAccept);
            Assert.True(Row(12).Cancelled);
            Assert.True(Row(0).QueuedReceipt);
            Assert.Equal("Đã chọn",Row(0).RowStatus);
            Assert.Equal(new[]{"in31","in12","in0"},calls.Skip(32).Select(call=>call.Id));
            files.Apply(Event("""{"type":"file-status","transferId":"in31","direction":"in","status":"receiving"}"""));
            Assert.False(Row(31).QueuedReceipt);
            Assert.True(Row(0).QueuedReceipt);
            await files.CancelAsync(Row(0));
            Assert.Equal(("cancel","in0"),(calls.Last().Action,calls.Last().Id));
            files.SetReady(false);
            Assert.Empty(files.Transfers);
        }finally{File.Delete(path);}
    }
    [Fact] public async Task MultipleOffersQueueAndDrainAfterVerification(){
        var files=Create(out var log);files.SetPermission(true);
        files.Apply(Event("""{"type":"file-state","ready":true,"fileEpoch":1}"""));
        var first=Path.Combine(Path.GetTempPath(),"3tview-q1-"+Guid.NewGuid().ToString("N")+".bin");
        var second=Path.Combine(Path.GetTempPath(),"3tview-q2-"+Guid.NewGuid().ToString("N")+".bin");
        File.WriteAllBytes(first,new byte[16]);File.WriteAllBytes(second,new byte[16]);
        try{
            await files.OfferAsync(first);await files.OfferAsync(second,inGroup:true);
            Assert.Equal(new[]{Path.GetFileName(first)},files.PrivatePendingNames);
            Assert.Equal(new[]{Path.GetFileName(second)},files.GroupPendingNames);
            Assert.Equal(1,files.GroupFileCount);
            Assert.True(files.GroupFilesActive);
            Assert.Single(log,item=>item.Action=="offer");
            Assert.Equal(first,log[0].Id);
            Assert.Equal(1,files.QueuedCount);
            files.Apply(Event("""{"type":"file-offer","transferId":"AABBCCDDEEFF00112233445566778899","name":"q1.bin","size":16,"direction":"out"}"""));
            files.Apply(Event("""{"type":"file-complete","transferId":"AABBCCDDEEFF00112233445566778899","direction":"out","size":16,"sha256":"00","verified":true}"""));
            Assert.Equal(2,log.Count(item=>item.Action=="offer"));
            Assert.Equal(second,log[1].Id);
            Assert.Empty(files.PrivatePendingNames);
            Assert.Single(files.GroupPendingNames);
            files.Apply(Event("""{"type":"file-offer","transferId":"B","name":"second.bin","size":16,"direction":"out","inGroup":true}"""));
            Assert.Empty(files.GroupPendingNames);
            Assert.Equal(1,files.GroupFileCount);
            files.Apply(Event("""{"type":"file-complete","transferId":"B","direction":"out","size":16}"""));
            Assert.False(files.GroupFilesActive);
            Assert.Equal(1,files.GroupFileCount);
            Assert.Equal(0,files.QueuedCount);
            files.Apply(Event("""{"type":"file-state","ready":false,"fileEpoch":0}"""));
            Assert.Equal(0,files.QueuedCount);
        }finally{File.Delete(first);File.Delete(second);}
    }
    [Theory] [InlineData("a.exe",true)] [InlineData("A.PS1",true)] [InlineData("photo.png",false)] [InlineData("archive.zip",false)]
    public void ExecutablesAreFlagged(string name,bool executable)=>Assert.Equal(executable,FileTransferViewModel.IsExecutable(name));
}
