namespace ThreeTView.Signaling;

public sealed partial class SessionHub {
    // The single maintenance worker prepares at most one pair per tick. Never
    // reserve both issuer slots at once or wait for a provider under mutex.
    public async Task PrepareRelayAsync(CancellationToken cancellation=default) {
        var seconds=settings.CloudflareTurn?.RenewableCredentialSeconds??0;
        if(externalIce is null || seconds<settings.SessionSeconds+120)return;
        Session? target;
        long generation,attempt;
        DateTimeOffset until;
        lock(mutex){
            var now=Now;
            target=sessions.Values.Where(s=>s.RelayRefreshBy is {} refresh &&
                refresh<=s.Expires.AddSeconds(settings.SessionSeconds+10) &&
                s.Expires>now.AddSeconds(6) && s.Expires<=now.AddSeconds(50) &&
                s.PreparedGeneration!=s.LeaseGeneration && Ready(s))
                .MinBy(s=>s.Expires);
            if(target is null)return;
            generation=target.PreparedGeneration=target.LeaseGeneration;
            target.PreparedRelay=null;
            attempt=target.IceAttempt;
            until=now.AddSeconds(seconds);
        }
        bool Current()=>sessions.GetValueOrDefault(target.Id)==target && target.LeaseGeneration==generation &&
            target.IceAttempt==attempt && target.Expires>Now && Ready(target);
        try{
            var pair=new ExternalIceGrant[2];
            for(int i=0;i<pair.Length;i++){
                if(cancellation.IsCancellationRequested)return;
                lock(mutex){if(!Current())return;}
                pair[i]=await externalIce.IssueAsync(until,cancellation);
            }
            lock(mutex){
                if(!cancellation.IsCancellationRequested && Current() &&
                   pair.All(g=>g.ValidUntil>target.Expires.AddSeconds(settings.SessionSeconds+10)))
                    target.PreparedRelay=pair;
            }
        }catch(TurnIssuanceException error){
            logger?.LogWarning("TURN preparation unavailable: category={Category}",error.Reason);
        }catch(OperationCanceledException){ /* Leave the original approval path available. */ }

        static bool Ready(Session s)=>s.Approved && s.Renewable && !s.ControlHandoff &&
            s.HostPeer is {StreamRenewal:true} && s.ViewerPeer is {StreamRenewal:true} &&
            s.HostFingerprint is not null && s.ViewerFingerprint is not null &&
            s.RoleReleaseId is null && s.SuspendedUntil is null && s.Proofs is null &&
            !s.IcePending && !s.RenewalPending;
    }
}
