using ThreeTView.Signaling;
using Xunit;

namespace ThreeTView.Signaling.Tests;
// Policy fixtures only. Never approve a real Host or inject Windows input.
public sealed class ControlHandoffTests {
    private static readonly string A=new('A',32),B=new('B',32),C=new('C',32),D=new('D',32),E=new('E',32);
    private static readonly ControlHandoff.ReleaseProof Clean=new(true,true,true,true);
    private sealed class Clock:TimeProvider {
        private DateTimeOffset utc=new(2026,11,16,0,0,0,TimeSpan.Zero);
        private long ticks;
        public override DateTimeOffset GetUtcNow()=>utc;
        public override long GetTimestamp()=>ticks;
        public override long TimestampFrequency=>1000000;
        public void Advance(int seconds){utc=utc.AddSeconds(seconds);ticks+=seconds*TimestampFrequency;}
        public void JumpUtc(int seconds)=>utc=utc.AddSeconds(seconds);
    }
    private static (ControlHandoff State,Clock Clock) Fixture(bool controller=true){
        var clock=new Clock();var state=new ControlHandoff(clock);
        state.AddApproved(A,clock.GetUtcNow().AddMinutes(10),controller);
        state.AddApproved(B,clock.GetUtcNow().AddMinutes(10));return(state,clock);
    }
    [Fact] public void ViewerRequestCannotGrantAndHostCanSelectWithoutRequest(){
        var (state,_)=Fixture();Assert.True(state.Request(B));Assert.False(state.Request(B));Assert.Equal(A,state.Read().Owner);
        state.DismissRequest(B);var transfer=state.HostSelect(B);
        Assert.Equal(A,transfer.Previous);Assert.Equal(B,transfer.Target);Assert.Null(state.Read().Owner);
        Assert.Equal(ControlHandoff.Phase.Releasing,state.Read().State);
        Assert.Throws<InvalidOperationException>(()=>state.TargetReady(transfer.Id,B,transfer.Epoch,true));
        state.Released(transfer.Id,A,transfer.Epoch,Clean);Assert.Null(state.Read().Owner);
        state.TargetReady(transfer.Id,B,transfer.Epoch,true);Assert.Equal(B,state.Read().Owner);
    }
    [Fact] public void ReleaseIsNotACommitAndLateOldMessagesCannotRevokeNewOwner(){
        var (state,_)=Fixture();var first=state.HostSelect(B);
        state.Released(first.Id,A,first.Epoch,Clean);state.TargetReady(first.Id,B,first.Epoch,true);
        var second=state.HostSelect(A);Assert.NotEqual(first.Id,second.Id);Assert.True(second.Epoch>first.Epoch);
        Assert.Throws<InvalidOperationException>(()=>state.Released(first.Id,A,first.Epoch,Clean));
        Assert.Throws<InvalidOperationException>(()=>state.Released(second.Id,A,second.Epoch,Clean));
        Assert.Throws<InvalidOperationException>(()=>state.Released(second.Id,B,first.Epoch,Clean));
        state.Released(second.Id,B,second.Epoch,Clean);state.TargetReady(second.Id,A,second.Epoch,true);
        Assert.Equal(A,state.Read().Owner);
    }
    [Fact] public void RevokeToViewOnlyDoesNotNeedDisconnect(){
        var (state,_)=Fixture();var transfer=state.HostSelect(null);
        Assert.Throws<InvalidOperationException>(()=>state.HostSelect(B));
        state.Released(transfer.Id,A,transfer.Epoch,Clean);
        Assert.Null(state.Read().Owner);Assert.Equal(2,state.Read().Participants);Assert.Equal(ControlHandoff.Phase.Stable,state.Read().State);
    }
    [Theory][InlineData(false,true,true,true)][InlineData(true,false,true,true)][InlineData(true,true,false,true)][InlineData(true,true,true,false)]
    public void MissingAnyReleaseBarrierBlocksPromotion(bool epoch,bool keys,bool buttons,bool lease){
        var (state,_)=Fixture();var transfer=state.HostSelect(B);
        state.Released(transfer.Id,A,transfer.Epoch,new(epoch,keys,buttons,lease));
        Assert.Equal(ControlHandoff.Phase.Blocked,state.Read().State);Assert.Null(state.Read().Owner);
        Assert.Throws<InvalidOperationException>(()=>state.HostSelect(B));
        Assert.Throws<InvalidOperationException>(()=>state.TargetReady(transfer.Id,B,transfer.Epoch,true));
        // A later real cleanup proof clears the barrier, never the old intent.
        state.Released(transfer.Id,A,transfer.Epoch,Clean);Assert.Null(state.Read().Owner);
        Assert.Throws<InvalidOperationException>(()=>state.TargetReady(transfer.Id,B,transfer.Epoch,true));
    }
    [Fact] public void TimeoutRequiresCleanupAndFreshHostSelection(){
        var (state,clock)=Fixture();var transfer=state.HostSelect(B);clock.Advance(5);
        Assert.Equal(ControlHandoff.Phase.Blocked,state.Read().State);
        Assert.Throws<InvalidOperationException>(()=>state.HostSelect(B));
        state.Released(transfer.Id,A,transfer.Epoch,Clean);
        Assert.Null(state.Read().Owner);Assert.Equal(ControlHandoff.Phase.Stable,state.Read().State);
        var next=state.HostSelect(B);Assert.NotEqual(next.Id,transfer.Id);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void PreparedTargetOwnsCleanupBarrierEvenIfOldOwnerAlreadyReleased(bool disconnect){
        var (state,clock)=Fixture();var transfer=state.HostSelect(B);state.Released(transfer.Id,A,transfer.Epoch,Clean);
        if(disconnect)state.Remove(B);else clock.Advance(5);
        Assert.Equal(ControlHandoff.Phase.Blocked,state.Read().State);
        Assert.Equal(B,state.Read().CleanupOwner);
        Assert.Throws<InvalidOperationException>(()=>state.Released(transfer.Id,A,transfer.Epoch,Clean));
        Assert.Throws<InvalidOperationException>(()=>state.HostSelect(A));
        state.Released(transfer.Id,B,transfer.Epoch,Clean);Assert.Equal(ControlHandoff.Phase.Stable,state.Read().State);
        Assert.Null(state.Read().Owner);
    }
    [Fact] public void OwnerDisconnectIsNotReleaseProof(){
        var (state,_)=Fixture();state.Remove(A);var snapshot=state.Read();
        Assert.Equal(ControlHandoff.Phase.Blocked,snapshot.State);Assert.Null(snapshot.Owner);
        Assert.Throws<InvalidOperationException>(()=>state.HostSelect(B));
        state.Released(snapshot.Pending!.Id,A,snapshot.Pending.Epoch,Clean);
        Assert.Null(state.Read().Owner);Assert.Equal(ControlHandoff.Phase.Stable,state.Read().State);
    }
    [Fact] public void AuthorizationExpiryCancelsTargetAndNeverResurrectsOwner(){
        var (state,clock)=Fixture();state.AddApproved(C,clock.GetUtcNow().AddSeconds(1));
        var transfer=state.HostSelect(C);clock.Advance(1);
        Assert.Equal(ControlHandoff.Phase.Blocked,state.Read().State);
        state.Released(transfer.Id,A,transfer.Epoch,Clean);
        Assert.Throws<InvalidOperationException>(()=>state.HostSelect(C));
        clock.Advance(600);Assert.Throws<InvalidOperationException>(()=>state.Request(B));
    }
    [Fact] public void ParticipantAndRequestStorageIsBoundedAndDuplicateRequestsAreThrottled(){
        var (state,clock)=Fixture(false);state.AddApproved(C,clock.GetUtcNow().AddMinutes(10));state.AddApproved(D,clock.GetUtcNow().AddMinutes(10));
        Assert.Throws<InvalidOperationException>(()=>state.AddApproved(E,clock.GetUtcNow().AddMinutes(10)));
        foreach(var id in new[]{A,B,C,D})Assert.True(state.Request(id));Assert.Equal(4,state.Read().Requests);
        state.DismissRequest(B);Assert.False(state.Request(B));clock.Advance(5);Assert.True(state.Request(B));
        state.Remove(D);Assert.Equal(3,state.Read().Requests);Assert.Equal(3,state.Read().Participants);
        Assert.Throws<InvalidOperationException>(()=>state.Request(E));
    }
    [Fact] public void MonotonicDeadlineSurvivesWallClockGoingBackwards(){
        var (state,clock)=Fixture();var transfer=state.HostSelect(B);clock.JumpUtc(-3600);clock.Advance(5);
        Assert.Equal(ControlHandoff.Phase.Blocked,state.Read().State);
        Assert.Throws<InvalidOperationException>(()=>state.TargetReady(transfer.Id,B,transfer.Epoch,true));
    }
    [Fact] public void FailedTargetLeaseNeverGrantsAndRequiresTargetCleanup(){
        var (state,_)=Fixture(false);var transfer=state.HostSelect(B);
        state.TargetReady(transfer.Id,B,transfer.Epoch,false);Assert.Equal(ControlHandoff.Phase.Blocked,state.Read().State);
        Assert.Null(state.Read().Owner);state.Released(transfer.Id,B,transfer.Epoch,Clean);Assert.Null(state.Read().Owner);
    }
    [Fact] public void ConcurrentHostSelectionsCreateExactlyOnePendingTransfer(){
        var (state,clock)=Fixture();state.AddApproved(C,clock.GetUtcNow().AddMinutes(10));
        int accepted=0,rejected=0;
        Parallel.ForEach(new[]{B,C},target=>{try{state.HostSelect(target);Interlocked.Increment(ref accepted);}catch(InvalidOperationException){Interlocked.Increment(ref rejected);}});
        Assert.Equal(1,accepted);Assert.Equal(1,rejected);Assert.Null(state.Read().Owner);
        Assert.Equal(ControlHandoff.Phase.Releasing,state.Read().State);
    }
    [Fact] public void OnlyTheSelectedTargetCanCommitEvenAfterSuccessfulRelease(){
        var (state,clock)=Fixture();state.AddApproved(C,clock.GetUtcNow().AddMinutes(10));var transfer=state.HostSelect(B);
        state.Released(transfer.Id,A,transfer.Epoch,Clean);
        Assert.Throws<InvalidOperationException>(()=>state.TargetReady(transfer.Id,C,transfer.Epoch,true));
        Assert.Null(state.Read().Owner);state.TargetReady(transfer.Id,B,transfer.Epoch,true);Assert.Equal(B,state.Read().Owner);
        Assert.Throws<InvalidOperationException>(()=>state.TargetReady(transfer.Id,B,transfer.Epoch,true));
    }
    [Fact] public void RemovingQueuedTargetDoesNotMakeOldInputSafe(){
        var (state,_)=Fixture();var transfer=state.HostSelect(B);state.Remove(B);
        Assert.Equal(ControlHandoff.Phase.Blocked,state.Read().State);
        Assert.Throws<InvalidOperationException>(()=>state.HostSelect(A));
        state.Released(transfer.Id,A,transfer.Epoch,Clean);Assert.Equal(ControlHandoff.Phase.Stable,state.Read().State);
        Assert.Null(state.Read().Owner);Assert.Equal(1,state.Read().Participants);
    }
}
