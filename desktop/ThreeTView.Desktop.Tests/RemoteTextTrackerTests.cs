using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class RemoteTextTrackerTests {
    [Theory]
    [InlineData(0x43)][InlineData(0x56)][InlineData(0x58)][InlineData(0x41)]
    public void ShortcutRoutesImmediatelyAndReleasesAfterModifier(int vk){
        var tracker=new RemoteTextTracker();
        Assert.True(tracker.RouteShortcut(vk,true,true));
        Assert.Equal(RemoteTextDecisionType.None,tracker.TextCommitted("c",Identity).Type);
        Assert.True(tracker.RouteShortcut(vk,false,false));
        Assert.False(tracker.RouteShortcut(vk,true,false));
    }
    private static int Identity(int vk)=>vk;
    [Fact] public void PlainCharacterForwardsTheRawKey(){
        var tracker=new RemoteTextTracker();tracker.Withhold(0x41,false); // 'A' key
        var decision=tracker.TextCommitted("a",IdentityMap('a'));
        Assert.Equal(RemoteTextDecisionType.RawKeyDown,decision.Type);Assert.Equal(0x41,decision.Vk);
        Assert.True(tracker.TryResolveKeyUp(0x41,false,out bool tap,out bool up));Assert.False(tap);Assert.True(up); // The forwarded raw down must be released on the host.
        Assert.False(tracker.TryResolveKeyUp(0x41,false,out _,out _)); // Already resolved.
    }
    [Fact] public void ShiftedCharacterStillMatchesIgnoringCase(){
        var tracker=new RemoteTextTracker();tracker.Withhold(0x41,true);
        var decision=tracker.TextCommitted("A",IdentityMap('a'));
        Assert.Equal(RemoteTextDecisionType.RawKeyDown,decision.Type);
    }
    [Fact] public void AccentedOutputSendsUnicodeAndDropsTheWithheldKey(){
        var tracker=new RemoteTextTracker();tracker.Withhold(0x45,false); // 'E' key, Unikey commits "ệ"
        var decision=tracker.TextCommitted("ệ",IdentityMap('e'));
        Assert.Equal(RemoteTextDecisionType.UnicodeText,decision.Type);
        Assert.False(tracker.TryResolveKeyUp(0x45,false,out _,out _)); // Entry cleared; stray key-up is a host no-op.
    }
    [Fact] public void MultiCharacterCommitSendsUnicode(){
        var tracker=new RemoteTextTracker();tracker.Withhold(0x43,false);tracker.Withhold(0x48,false);
        var decision=tracker.TextCommitted("chào",IdentityMap('h'));
        Assert.Equal(RemoteTextDecisionType.UnicodeText,decision.Type);
    }
    [Fact] public void ShortcutWithoutTextSendsATapSoCtrlCombinationsSurvive(){
        var tracker=new RemoteTextTracker();tracker.Withhold(0x43,true); // Ctrl+C produces no TextInput.
        Assert.True(tracker.TryResolveKeyUp(0x43,true,out bool tap,out bool up));Assert.True(tap);Assert.False(up);
    }
    [Fact] public void KeyUpWithoutPendingDownIsNotConsumed(){
        var tracker=new RemoteTextTracker();
        Assert.False(tracker.TryResolveKeyUp(0x41,false,out _,out _));
    }
    [Fact] public void TextWithoutPendingKeyStillSendsUnicode(){
        var tracker=new RemoteTextTracker();
        Assert.Equal(RemoteTextDecisionType.UnicodeText,tracker.TextCommitted("ơ",IdentityMap('o')).Type);
    }
    [Fact] public void RepeatStaysRawUntilKeyUp(){
        var tracker=new RemoteTextTracker();tracker.Withhold(0x41,false);
        Assert.Equal(RemoteTextDecisionType.RawKeyDown,tracker.TextCommitted("a",IdentityMap('a')).Type);
        Assert.Equal(RemoteTextDecisionType.None,tracker.TextCommitted("a",IdentityMap('a')).Type); // Host auto-repeats the held key; do not double it.
        Assert.True(tracker.TryResolveKeyUp(0x41,false,out bool tap,out bool up));Assert.False(tap);Assert.True(up);
    }
    [Fact] public void ClearDropsAllWithheldKeys(){
        var tracker=new RemoteTextTracker();tracker.Withhold(0x41,false);tracker.Clear();
        Assert.False(tracker.TryResolveKeyUp(0x41,false,out _,out _));
    }
    [Theory]
    [InlineData(0x41,true)][InlineData(0x30,true)][InlineData(0x20,true)][InlineData(0xBA,true)][InlineData(0xE2,true)]
    [InlineData(0x70,false)][InlineData(0x0D,false)][InlineData(0x10,false)][InlineData(0x01,false)]
    public void ClassifiesTextCandidateKeys(int vk,bool expected)=>Assert.Equal(expected,RemoteTextTracker.IsTextCandidate(vk));
    private static Func<int,int> IdentityMap(char c)=>_=>c;
}
