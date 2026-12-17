using System.Text.Json;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class ChatTests {
    [Fact] public void QuickLikeRequiresExplicitClickEmptyDraftAndReadyChannel(){
        var sent=new List<string>();
        var chat=new ChatViewModel(text=>{sent.Add(text);return Task.CompletedTask;});
        chat.SendLike.Execute(null);Assert.Empty(sent);
        chat.SetReady(true);
        chat.Send.Execute(null);Assert.Empty(sent);
        Assert.True(chat.SendLike.CanExecute(null));
        chat.SendLike.Execute(null);chat.SendLike.Execute(null);
        Assert.Equal("👍",Assert.Single(sent));
        chat.Draft="Tiếp tục";chat.Add(true,"👍");
        Assert.Equal("Tiếp tục",chat.Draft);
        Assert.False(chat.SendLike.CanExecute(null));Assert.True(chat.Send.CanExecute(null));
        chat.Draft="";Assert.True(chat.SendLike.CanExecute(null));
        chat.SetReady(false);Assert.False(chat.SendLike.CanExecute(null));
    }
    // Serialization only: no real Host approval, capture, transport or input.
    [Theory][InlineData(true,"view-only")][InlineData(true,"view-control")][InlineData(false,"view-only")][InlineData(false,"view-control")]
    public void CombinedConsentKeepsChatBoundToTheManualDecision(bool approve,string permission){
        var decision=SessionConsent.Decision("fixture-session",approve,permission);
        Assert.Equal(approve,decision["approve"]!.GetValue<bool>());Assert.Equal(approve,decision["chatAllowed"]!.GetValue<bool>());
        Assert.Equal(permission,decision["permission"]!.GetValue<string>());
    }
    [Fact] public void ConsentDoesNotOpenChannelOrPermitSendingBeforeReady(){
        var chat=new ChatViewModel(_=>Task.CompletedTask);chat.Draft="not sent";
        chat.SetPermission(true);Assert.False(chat.Ready);Assert.False(chat.Send.CanExecute(null));Assert.Contains("Đang mở",chat.Status);
        chat.SetReady(true);chat.Draft="approved and connected";Assert.True(chat.Send.CanExecute(null));
        chat.SetPermission(false);Assert.False(chat.Ready);Assert.False(chat.Send.CanExecute(null));Assert.Empty(chat.Draft);
    }
    [Fact] public void ConsentCannotSerializeAnUnknownPermissionOrEmptySession(){
        Assert.Throws<ArgumentException>(()=>SessionConsent.Decision("",true,"view-only"));
        Assert.Throws<ArgumentException>(()=>SessionConsent.Decision("fixture",true,"admin"));
    }
    [Theory]
    [InlineData("")][InlineData("   ")][InlineData("bad\0text")][InlineData("\u001b[0m")]
    public void RejectsEmptyControlCharactersAndInvalidUnicode(string text)=>Assert.False(ChatViewModel.ValidText(text));
    [Fact] public void RejectsUnpairedSurrogateAtRuntime()=>Assert.False(ChatViewModel.ValidText(new string((char)0xd800,1)));
    [Fact] public void Utf8ByteLimitIsEnforced(){Assert.True(ChatViewModel.ValidText(new string('x',2048)));Assert.False(ChatViewModel.ValidText(new string('x',2049)));Assert.False(ChatViewModel.ValidText(new string('ệ',683)));Assert.True(ChatViewModel.ValidText("Xin chào Việt Nam 👋"));}
    [Fact] public void DisconnectedChatCannotSendOrRetainTranscript(){var chat=new ChatViewModel(_=>Task.CompletedTask);chat.Draft="hello";Assert.False(chat.Send.CanExecute(null));chat.Add(false,"not authorized");Assert.Empty(chat.Messages);chat.SetReady(true);chat.Draft="hello";Assert.True(chat.Send.CanExecute(null));chat.Add(false,"approved");Assert.Single(chat.Messages);chat.SetReady(false);Assert.Empty(chat.Messages);Assert.Equal("",chat.Draft);Assert.False(chat.Send.CanExecute(null));}
    [Fact] public void InMemoryHistoryRemainsBounded(){var chat=new ChatViewModel(_=>Task.CompletedTask);chat.SetReady(true);for(int i=0;i<250;i++)chat.Add(false,$"Message {i}");Assert.Equal(200,chat.Messages.Count);Assert.Equal("Message 50",chat.Messages[0].Text);}
    [Fact] public void RejectionPreservesDraftAndOnlyChannelAcceptanceClearsIt(){var chat=new ChatViewModel(_=>Task.CompletedTask);chat.SetReady(true);chat.Draft="giữ lại nếu kênh bận";chat.Send.Execute(null);Assert.False(chat.Send.CanExecute(null));Assert.NotEmpty(chat.Draft);chat.Rejected();Assert.True(chat.Send.CanExecute(null));Assert.NotEmpty(chat.Draft);chat.Send.Execute(null);chat.Add(true,chat.Draft);Assert.Empty(chat.Draft);Assert.Single(chat.Messages);}
    [Fact] public void ReconnectClearsPendingTextAndRemoteMessagesNotify(){var chat=new ChatViewModel(_=>Task.CompletedTask);chat.SetReady(true);chat.Draft="old session";chat.Send.Execute(null);chat.SetReady(false);chat.SetReady(true);chat.Draft="new session";Assert.True(chat.Send.CanExecute(null));chat.Add(false,"tin mới");Assert.Equal("Nhắn tin (1)",chat.ButtonText);chat.MarkViewed();Assert.Equal("Nhắn tin",chat.ButtonText);}
    [Fact] public void IncomingSoundPlaysOncePerAcceptedMessageEvenWhenChatIsOpen(){
        int sounds=0;
        var chat=new ChatViewModel(_=>Task.CompletedTask,()=>sounds++);
        chat.Add(false,"before approval");
        chat.SetReady(true);
        chat.Add(true,"outgoing");
        chat.Add(false,"first");
        chat.MarkViewed();chat.ActivelyViewed=true;
        chat.Add(false,"second");
        Assert.Equal(0,chat.BadgeCount);
        chat.SetReady(false);
        chat.Add(false,"after disconnect");
        Assert.Equal(2,sounds);
    }
    [Fact] public void ChatContentAndNonceNeverEnterSupportJournal(){foreach(var type in new[]{"chat-message","chat-state","chat-error"})Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type,text="PRIVATE",nonce="PRIVATE",chatEpoch=1})));}
}
