using ThreeTView.TurnCheck;
using Xunit;

namespace ThreeTView.Signaling.Tests;

public class TurnStreamTests {
    sealed class Fragmented(byte[] data):MemoryStream(data){
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default)
            =>base.ReadAsync(buffer[..Math.Min(buffer.Length,1)],token);
    }
    [Theory][InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(1500)]
    public async Task FragmentedAndCoalescedMessagesKeepBoundaries(int size){
        var channel=new byte[4+size];channel[0]=0x40;channel[1]=1;
        channel[2]=(byte)(size>>8);channel[3]=(byte)size;
        var stun=TurnStream.ChallengeRequest();
        using var wire=new MemoryStream();
        await TurnStream.WriteAsync(wire,channel,default);
        Assert.Equal(0,wire.Length%4);
        await TurnStream.WriteAsync(wire,stun,default);
        using var split=new Fragmented(wire.ToArray());
        Assert.Equal(channel,await TurnStream.ReadAsync(split,default));
        Assert.Equal(stun,await TurnStream.ReadAsync(split,default));
        Assert.Equal(split.Length,split.Position);
    }
    [Fact] public async Task BadFramesAreRejected(){
        foreach(var bytes in new byte[][]{[0x50,0,0,0],[0x80,0,0,0],[0,3,0,1],new byte[20]}){
            using var wire=new MemoryStream(bytes);
            await Assert.ThrowsAsync<InvalidDataException>(()=>TurnStream.ReadAsync(wire,default));
            await Assert.ThrowsAsync<InvalidDataException>(()=>TurnStream.WriteAsync(wire,bytes,default));
        }
        using var shortBody=new MemoryStream([0x40,0,0,1,1]);
        await Assert.ThrowsAsync<EndOfStreamException>(()=>TurnStream.ReadAsync(shortBody,default));
    }
    [Fact] public async Task CancelStopsStream(){
        using var wire=new MemoryStream(TurnStream.ChallengeRequest());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>TurnStream.ReadAsync(wire,new CancellationToken(true)));
    }
    [Fact] public void RequireMatchingTransactionAndCompleteChallenge(){
        var request=TurnStream.ChallengeRequest();
        byte[] reply=[..request[..20],0,9,0,4,0,0,4,1,0,20,0,1,97,0,0,0,0,21,0,1,98,0,0,0];
        reply[0]=1;reply[1]=0x13;reply[3]=24;
        Assert.True(TurnStream.ChallengeReceived(request,reply));
        foreach(int pos in new[]{0,8,27,29,37,39}){
            var changed=reply.ToArray();changed[pos]^=8;
            Assert.False(TurnStream.ChallengeReceived(request,changed));
        }
        Assert.False(TurnStream.ChallengeReceived(request,new byte[]{0x40,0,0,0}));
    }
}
