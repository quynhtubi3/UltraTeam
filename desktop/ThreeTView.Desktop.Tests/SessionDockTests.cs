using System.Windows;
using ThreeTView.Desktop.Views;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class SessionDockTests {
    [Fact] public void PlacementStaysWithinWorkAreaIncludingNegativeMonitors(){
        foreach(var area in new[]{new Rect(0,0,1920,1040),new Rect(-1920,-200,1920,1080),new Rect(10,10,280,220)}){
            var compact=DockPlacement.BottomRight(area,new Size(330,56));
            var expanded=DockPlacement.BottomRight(area,new Size(600,720));
            Assert.True(area.Contains(compact));Assert.True(area.Contains(expanded));
            Assert.Equal(area.Right-8,compact.Right);Assert.Equal(area.Bottom-8,compact.Bottom);
            Assert.Equal(compact.Right,expanded.Right);Assert.Equal(compact.Bottom,expanded.Bottom);
        }
    }
    [Fact] public void ViewerTabAnchorsInsideTheRightEdgeAndStaysClearOfToolbars(){
        foreach(var viewer in new[]{new Rect(100,80,1180,780),new Rect(-1600,120,900,520)}){
            var compact=DockPlacement.InsideRight(viewer,new Size(34,128),58,46);
            var expanded=DockPlacement.InsideRight(viewer,new Size(300,viewer.Height),58,46);
            Assert.True(viewer.Contains(compact));Assert.True(viewer.Contains(expanded));
            Assert.Equal(viewer.Right-6,compact.Right,3);Assert.Equal(viewer.Right-6,expanded.Right,3);
            Assert.Equal(viewer.Top+58,compact.Top,3);
            Assert.Equal(34,compact.Width,3);Assert.Equal(300,expanded.Width,3);
            Assert.True(compact.Bottom<=viewer.Bottom-46);
        }
        // Narrow windows keep the tab inside; height clamps to the available band.
        var tiny=DockPlacement.InsideRight(new Rect(0,0,90,140),new Size(300,9999),58,46,2);
        Assert.True(new Rect(0,0,90,140).Contains(tiny));Assert.True(tiny.Width>0 && tiny.Height>0);
    }
    [Fact] public void UnreadBadgeIsBoundedAndClearsOnRevocationWithoutGrantingChat(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);
        chat.Add(false,"no permission");Assert.Equal(0,chat.UnreadCount);
        chat.SetReady(true);for(int i=0;i<250;++i)chat.Add(false,"Tin tiếng Việt");
        Assert.Equal(ChatViewModel.MaximumHistory,chat.UnreadCount);Assert.Equal("9+",chat.BadgeLabel);
        chat.MarkViewed();Assert.Equal(0,chat.UnreadCount);
        chat.Add(false,"Tin mới");Assert.Equal(1,chat.UnreadCount);Assert.Equal("1",chat.BadgeLabel);
        chat.SetReady(false);Assert.Equal(0,chat.UnreadCount);Assert.Empty(chat.Messages);Assert.False(chat.Send.CanExecute(null));
    }
    [Fact] public void DeliveryTicksRequireARealAcknowledgementAndBadgeIncludesFileOffers(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);chat.SetReady(true);
        chat.Add(true,"Xin chào",4);
        Assert.Equal("✓",chat.Messages[0].State);
        chat.Delivered(3);
        Assert.Equal("✓",chat.Messages[0].State);
        chat.Delivered(4);
        Assert.Equal("✓✓",chat.Messages[0].State);Assert.Empty(chat.Status);
        Assert.True(chat.Messages[0].Delivered);
        var files=new FileTransferViewModel(_=>Task.CompletedTask,(_,_,_)=>Task.CompletedTask,_=>Task.CompletedTask,_=>Task.CompletedTask);
        chat.Files=files;files.SetPermission(true);files.SetReady(true);
        Assert.Equal(0,chat.BadgeCount);
        files.Apply(System.Text.Json.JsonSerializer.SerializeToElement(System.Text.Json.JsonDocument.Parse("""{"type":"file-offer","transferId":"AABBCCDDEEFF00112233445566778899","name":"a.txt","size":1,"direction":"in"}""").RootElement.Clone()));
        Assert.Equal(1,chat.BadgeCount);Assert.Contains("(1)",chat.ButtonText);
        chat.SetReady(false);
        Assert.Equal(0,chat.BadgeCount);Assert.Empty(files.Transfers);
    }
}
