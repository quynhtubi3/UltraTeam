using ThreeTView.Desktop.ViewModels;
using Xunit;

namespace ThreeTView.Desktop.Tests;

public sealed class AudioRecoveryTests {
    [Fact]
    public void UnavailableThenRemovedSpeakerRetriesOnlyOnFreshAudio(){
        int opens=0,closed=0;
        var sink=new LocalMedia.SpeakerOutput(
            ()=>opens++,
            (_,packet)=>packet[0]==2?0:1,
            _=>closed++);
        Assert.False(sink.Submit(0,[1]));
        Assert.False(sink.Submit(1499,[1]));
        Assert.Equal(1,opens);
        Assert.True(sink.Submit(1500,[1]));
        Assert.False(sink.Submit(1520,[2]));
        Assert.Equal(1,closed);
        Assert.False(sink.Submit(3019,[1]));
        Assert.True(sink.Submit(3020,[3]));
        Assert.Equal(3,opens);
        sink.Close();
        sink.Close();
        Assert.Equal(2,closed);
    }
}
