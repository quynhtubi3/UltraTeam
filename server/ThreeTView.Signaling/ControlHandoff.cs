using System.Security.Cryptography;

namespace ThreeTView.Signaling;

// One instance per Host. This is a server-side policy component, NOT a network
// authorization endpoint. Its caller must bind every operation to authenticated
// session/nonce/peer identities and accept release proof only from the owning
// Host worker. No current client advertises or activates this milestone yet.
public sealed class ControlHandoff(TimeProvider? clock=null,long initialEpoch=0) {
    public enum Phase { Stable, Releasing, Preparing, Blocked }
    public sealed record Transfer(string Id,string? Previous,string? Target,long Epoch);
    public sealed record Snapshot(Phase State,string? Owner,Transfer? Pending,int Participants,int Requests,string? CleanupOwner);
    public readonly record struct ReleaseProof(bool EpochFenced,bool KeysReleased,bool ButtonsReleased,bool OsLeaseReleased) {
        public bool Complete=>EpochFenced && KeysReleased && ButtonsReleased && OsLeaseReleased;
    }
    private sealed class Participant(DateTimeOffset expires) {
        public DateTimeOffset Expires {get;}=expires;
        public long? LastRequest {get;set;}
    }
    private readonly object gate=new();
    private readonly TimeProvider time=clock??TimeProvider.System;
    private readonly Dictionary<string,Participant> participants=new(StringComparer.Ordinal);
    private readonly HashSet<string> requests=new(StringComparer.Ordinal);
    private Phase phase;
    private string? owner,cleanupOwner;
    private Transfer? pending;
    private long epoch=initialEpoch>=0?initialEpoch:throw new ArgumentOutOfRangeException(nameof(initialEpoch)),started;
    public static readonly TimeSpan TransitionTimeout=TimeSpan.FromSeconds(5),RequestCooldown=TimeSpan.FromSeconds(5);
    public Snapshot Read(){lock(gate){CheckTime();return new(phase,owner,pending,participants.Count,requests.Count,cleanupOwner);}}
    private static void ValidateId(string id){if(string.IsNullOrEmpty(id) || id.Length!=32 || id.Any(c=>!char.IsAsciiHexDigit(c)))throw new ArgumentException("Invalid session identifier");}
    public void AddApproved(string session,DateTimeOffset expires,bool existingController=false){lock(gate){
        CheckTime();ValidateId(session);
        if(expires<=time.GetUtcNow() || participants.Count>=4 || participants.ContainsKey(session))throw new InvalidOperationException("Participant admission rejected");
        if(existingController && (phase!=Phase.Stable || owner is not null))throw new InvalidOperationException("Controller already reserved");
        participants.Add(session,new(expires));if(existingController)owner=session;
    }}
    // A request is notification only. It never changes permissions or ownership.
    public bool Request(string session){lock(gate){
        CheckTime();var person=Live(session);if(owner==session || requests.Contains(session))return false;
        long now=time.GetTimestamp();
        if(person.LastRequest is long previous && time.GetElapsedTime(previous,now)<RequestCooldown)return false;
        person.LastRequest=now;return requests.Add(session);
    }}
    public void DismissRequest(string session){lock(gate){CheckTime();Live(session);requests.Remove(session);}}
    // Host may select an approved participant without a preceding request.
    // null means revoke control and keep everyone view-only.
    public Transfer HostSelect(string? target){lock(gate){
        CheckTime();if(phase!=Phase.Stable)throw new InvalidOperationException("A release barrier is still active");
        if(target is not null)Live(target);
        if(target==owner)throw new InvalidOperationException("No control change requested");
        if(epoch==long.MaxValue)throw new InvalidOperationException("Control epoch exhausted");
        pending=new(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),owner,target,++epoch);
        started=time.GetTimestamp();phase=owner is null?Phase.Preparing:Phase.Releasing;
        cleanupOwner=owner??target;
        // Ownership is unavailable during either barrier. Previous is retained
        // in pending even if that participant disconnects or authorization ends.
        owner=null;
        return pending;
    }}
    public void Released(string transfer,string previous,long expectedEpoch,ReleaseProof proof){lock(gate){
        CheckTime();var operation=Match(transfer,expectedEpoch);
        if(cleanupOwner!=previous || phase is not (Phase.Releasing or Phase.Blocked))throw new InvalidOperationException("Release acknowledgement rejected");
        if(!proof.Complete){phase=Phase.Blocked;return;}
        if(phase==Phase.Blocked){pending=null;cleanupOwner=null;phase=Phase.Stable;return;} // Never resume an old cancelled grant.
        if(operation.Target is null){pending=null;cleanupOwner=null;phase=Phase.Stable;return;}
        if(!IsLive(operation.Target)){pending=null;cleanupOwner=null;phase=Phase.Stable;return;}
        phase=Phase.Preparing;cleanupOwner=operation.Target;
    }}
    // Target Host worker must obtain the OS lease and initialize a fresh input
    // epoch before this commit. It does NOT mean merely sending a pipe command.
    public void TargetReady(string transfer,string target,long expectedEpoch,bool nativeLeaseReady){lock(gate){
        CheckTime();var operation=Match(transfer,expectedEpoch);
        if(phase!=Phase.Preparing || operation.Target!=target)throw new InvalidOperationException("Target readiness rejected");
        Live(target);
        if(!nativeLeaseReady){phase=Phase.Blocked;return;}
        owner=target;requests.Remove(target);pending=null;cleanupOwner=null;phase=Phase.Stable;
    }}
    public void Remove(string session){lock(gate){
        CheckTime();participants.Remove(session);requests.Remove(session);
        if(owner==session)StartLostOwnerBarrier(session);
        else if(pending?.Previous==session && phase==Phase.Releasing)phase=Phase.Blocked;
        else if(pending?.Target==session && phase is Phase.Releasing or Phase.Preparing)phase=Phase.Blocked;
    }}
    private Transfer Match(string id,long expectedEpoch)=>pending is {} p && p.Id==id && p.Epoch==expectedEpoch?p:throw new InvalidOperationException("Stale control transaction");
    private bool IsLive(string session)=>participants.TryGetValue(session,out var person) && person.Expires>time.GetUtcNow();
    private Participant Live(string session)=>IsLive(session)?participants[session]:throw new InvalidOperationException("Participant authorization expired or revoked");
    private void StartLostOwnerBarrier(string previous){
        owner=null;phase=Phase.Blocked;
        if(epoch==long.MaxValue)throw new InvalidOperationException("Control epoch exhausted");
        pending=new(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),previous,null,++epoch);
        cleanupOwner=previous;
    }
    private void CheckTime(){
        if(owner is not null && !IsLive(owner))StartLostOwnerBarrier(owner);
        if(phase is Phase.Releasing or Phase.Preparing && time.GetElapsedTime(started,time.GetTimestamp())>=TransitionTimeout){
            // If old release is unconfirmed, timeout can NEVER grant another
            // controller. Preparing failure is also blocked: target may already
            // have acquired the OS lease before its acknowledgement was lost.
            phase=Phase.Blocked;
        }
        foreach(var expired in participants.Where(p=>p.Value.Expires<=time.GetUtcNow()).Select(p=>p.Key).ToArray()){
            participants.Remove(expired);requests.Remove(expired);
            if(pending?.Previous==expired && phase==Phase.Releasing)phase=Phase.Blocked;
            if(pending?.Target==expired && phase is Phase.Releasing or Phase.Preparing)phase=Phase.Blocked;
        }
    }
}
