using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Services;
using System.Text.Json.Nodes;
using Xunit;

namespace ThreeTView.Desktop.Tests;

public sealed class AudioRecoveryTests {
    [Fact]
    public void QueuedVoiceExpiresBeforeWritingWithoutLosingStopsOrControl(){
        var command=new JsonObject{["type"]="media-packet",["packet"]="1:12:"+Convert.ToBase64String(new byte[640])};
        Assert.False(NativeEngine.StaleVoiceBeforeWrite(command,79));
        Assert.True(NativeEngine.StaleVoiceBeforeWrite(command,80));
        foreach(var data in new[]{"1:0:","1:12:","2:0:audioOff","2:0:audioOn"}){
            command["packet"]=data;
            Assert.False(NativeEngine.StaleVoiceBeforeWrite(command,500));
        }
        Assert.False(NativeEngine.StaleVoiceBeforeWrite(new JsonObject{["type"]="focus"},500));
    }

    [Fact]
    public void StalledOutputRecoversOnFreshSpeechWithoutRetryingTheOldPacket(){
        int opens=0,closed=0;
        var sink=new LocalMedia.SpeakerOutput(()=>++opens,(_,frame)=>frame[0],_=>closed++);
        Assert.True(sink.Submit(0,[1]));
        Assert.False(sink.Submit(20,[2]));
        Assert.False(sink.Submit(500,[2]));
        Assert.True(sink.Submit(510,[1]));
        for(int t=520;t<1020;t+=20)Assert.False(sink.Submit(t,[2]));
        Assert.Equal(0,closed);
        Assert.False(sink.Submit(1020,[2]));
        Assert.Equal(1,closed);
        Assert.False(sink.Submit(2519,[1]));
        Assert.True(sink.Submit(2520,[1]));
        Assert.Equal(2,opens);
        sink.Close();
    }

    [Fact]
    public void FullOutputDoesNotTriggerDuckingOrReopenTheSpeaker(){
        int opens=0,closed=0;
        var sink=new LocalMedia.SpeakerOutput(()=>++opens,(_,frame)=>frame[0],_=>closed++);
        Assert.True(sink.Submit(0,[1]));
        Assert.False(sink.Submit(20,[2]));
        Assert.True(sink.Submit(40,[1]));
        Assert.Equal(1,opens);
        Assert.Equal(0,closed);
        sink.Close();
        Assert.Equal(1,closed);
    }

    [Fact]
    public void VoiceHeadersAcceptStopAndPcmForEverySupportedSpeaker(){
        var pcm=Convert.ToBase64String(new byte[640]);
        for(int i=0;i<=12;i++){
            var prefix=$"1:{i}:";
            foreach(var payload in new[]{"",pcm}){
                Assert.True(LocalMedia.TryMediaHeader(prefix+payload,out var kind,out var slot,out var start));
                Assert.Equal(1,kind);
                Assert.Equal(i,slot);
                Assert.Equal(prefix.Length,start);
            }
        }
    }

    [Theory]
    [InlineData("1:")]
    [InlineData("1:0")]
    [InlineData("1:0:AAAA")]
    [InlineData("1:13:")]
    [InlineData("1:01:")]
    [InlineData("1:-1:")]
    [InlineData("1:10X")]
    [InlineData("3:0:")]
    public void MalformedVoiceHeadersAreRejected(string text)=>
        Assert.False(LocalMedia.TryMediaHeader(text,out _,out _,out _));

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
