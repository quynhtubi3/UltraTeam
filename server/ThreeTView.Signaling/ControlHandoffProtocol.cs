using System.Security.Cryptography;
using System.Text.Json;

namespace ThreeTView.Signaling;

public sealed partial class SessionHub {
    private sealed record ControlBinding(Session Session,Peer Host,Peer Viewer,string Nonce);
    private sealed class ControlOperation(ControlHandoff.Transfer transfer,ControlBinding? previous,ControlBinding? target,string intent) {
        public ControlHandoff.Transfer Transfer {get;}=transfer;
        public ControlBinding? Previous {get;}=previous;
        public ControlBinding? Target {get;}=target;
        public string Intent {get;}=intent;
        public string Token {get;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        public bool BlockedReported {get;set;}
        public ControlBinding? Binding(string? id)=>Previous?.Session.Id==id?Previous:Target?.Session.Id==id?Target:null;
    }
    private sealed class ControlHost(TimeProvider time,long initialEpoch=0) {
        public ControlHandoff Policy {get;}=new(time,initialEpoch);
        public Dictionary<string,ControlBinding> Participants {get;}=new(StringComparer.Ordinal);
        public ControlOperation? Operation {get;set;}
        public bool BlockedObserved {get;set;}
        public long RecoveryFloor {get;set;}
    }
    // At most one bounded policy/transaction per Host. Failed cleanup is never
    // discarded to make a quota slot available; fresh native recovery is needed.
    private readonly Dictionary<string,ControlHost> controlHosts=new(StringComparer.Ordinal);
    private long controlRegistrationEpoch;
    private bool ControlSupported(Session s)=>settings.LiveControlHandoff && !s.Renewable && s.HostPeer?.HostSlot is not null && s.HostPeer.ControlHandoffProtocol==1 && s.ViewerPeer?.ControlHandoffProtocol==1;
    private bool ControlCredentialsLive(Session s)=>
        (!DesktopDirectory.ProductPeer(s.Host) || desktop?.Credential(s.Host) is not null) &&
        (!DesktopDirectory.ProductPeer(s.Viewer) || desktop?.Credential(s.Viewer) is not null);
    private bool ControlReservationBusy(string host){
        if(!controlHosts.TryGetValue(host,out var state))return false;
        var snapshot=state.Policy.Read();if(snapshot.State==ControlHandoff.Phase.Blocked)ReportBlockedControl(state);
        return snapshot.State!=ControlHandoff.Phase.Stable || snapshot.Owner is not null;
    }
    private static string ControlHex(JsonElement message,string field,int length){var value=Json.Text(message,field,length);if(value.Length!=length || value.Any(c=>!char.IsAsciiHexDigit(c)))throw new ProtocolException("Invalid control transaction field");return value;}
    private static long ControlEpoch(JsonElement message){if(!message.TryGetProperty("controlEpoch",out var e) || e.ValueKind!=JsonValueKind.Number || !e.TryGetInt64(out var epoch) || epoch<1)throw new ProtocolException("Invalid control epoch");return epoch;}
    private static bool ControlBool(JsonElement message,string key){if(!message.TryGetProperty(key,out var flag) || flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new ProtocolException("Invalid native control proof");return flag.GetBoolean();}
    private void SendControl(ControlBinding binding,string type,object payload,bool hostOnly=false){
        var body=JsonSerializer.SerializeToElement(payload,Json.Options);
        var message=new Dictionary<string,object?>{["type"]=type,["sessionId"]=binding.Session.Id,["nonce"]=binding.Nonce};
        foreach(var property in body.EnumerateObject())message[property.Name]=property.Value.Clone();
        foreach(var peer in hostOnly?new[]{binding.Host}:new[]{binding.Host,binding.Viewer}){
            if(!Live(peer))continue;
            try{peer.Send(message);}catch(ProtocolException){peer.Close();}
        }
    }
    private void TrackControlSession(Session session){
        session.ControlHandoff=false;session.ControlToken="";
        if(!ControlSupported(session))return;
        if(!controlHosts.TryGetValue(session.Host,out var context)){
            if(controlHosts.Count>=GlobalSessionLimit)return;
            var floor=sessions.Values.Where(s=>s.Host==session.Host).Select(s=>s.ControlEpoch).DefaultIfEmpty(0).Max();
            controlHosts.Add(session.Host,context=new(timeProvider??TimeProvider.System,floor));
        }
        if(!context.Participants.ContainsKey(session.Id))context.Policy.AddApproved(session.Id,session.Expires,session.Permission=="view-control");
        context.Participants[session.Id]=new(session,session.HostPeer!,session.ViewerPeer!,session.Nonce);
        session.ControlHandoff=true;
        if(session.Permission=="view-control")session.ControlToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    }
    private void HandleControl(Peer peer,Session s,JsonElement message,string type,bool fromHost){
        if(!ControlCredentialsLive(s)){End(s,"expired");return;}
        if(!s.ControlHandoff || !ControlSupported(s) || !controlHosts.TryGetValue(s.Host,out var context) ||
           !context.Participants.TryGetValue(s.Id,out var actor) || actor.Nonce!=s.Nonce || s.SuspendedUntil is not null || s.IcePending ||
           s.HostFingerprint is null || s.ViewerFingerprint is null)throw new ProtocolException("Control handoff not available");
        if(type=="control-request"){
            if(fromHost || peer.Role!="viewer")throw new ProtocolException("Only viewer may request control");
            if(context.Policy.Request(s.Id))SendControl(actor,"control-requested",new{requested=true},true);
            return;
        }
        if(!fromHost || peer.Role!="host")throw new ProtocolException("Only Host may select control");
        if(type=="control-select"){
            var action=Json.Text(message,"action",16);if(action is not ("grant" or "revoke"))throw new ProtocolException("Invalid control selection");
            var intent=ControlHex(message,"intentId",32);
            if(!message.TryGetProperty("intentSequence",out var sequence) || sequence.ValueKind!=JsonValueKind.Number || !sequence.TryGetInt64(out var intentSequence) || intentSequence<1)throw new ProtocolException("Host intent sequence required");
            if(intentSequence<=s.LastControlIntent){SendControl(actor,"control-status",new{stage="stale"},true);return;}
            s.LastControlIntent=intentSequence;
            if(sessions.Values.Any(other=>other.Host==s.Host && other.Permission=="view-control" && !other.ControlHandoff)){
                SendControl(actor,"control-status",new{stage="unsupported-controller"},true);return;
            }
            var snapshot=context.Policy.Read();
            if(snapshot.State!=ControlHandoff.Phase.Stable){SendControl(actor,"control-status",new{stage="busy"},true);return;}
            var target=action=="grant"?s.Id:null;
            if(target==snapshot.Owner){SendControl(actor,"control-status",new{stage="unchanged"},true);return;}
            ControlHandoff.Transfer transfer;
            try{transfer=context.Policy.HostSelect(target);}catch(InvalidOperationException){
                if(s.Expires<=Now){End(s,"expired");return;}
                ReportBlockedControl(context);SendControl(actor,"control-status",new{stage="blocked"},true);return;
            }
            context.BlockedObserved=false;
            context.Operation=new(transfer,transfer.Previous is {} old?context.Participants.GetValueOrDefault(old):null,target is null?null:actor,intent);
            if(transfer.Previous is not null){
                var previous=context.Operation.Previous??throw new ProtocolException("Controller binding missing");
                previous.Session.Permission="view-only";previous.Session.ControlToken="";previous.Session.ControlEpoch=transfer.Epoch;
                SendControl(previous,"control-revoke",new{handoffId=transfer.Id,controlEpoch=transfer.Epoch});
            }else PrepareControl(context);
            return;
        }
        var operation=context.Operation;
        var id=ControlHex(message,"handoffId",32);long epoch=ControlEpoch(message);
        if(operation is null || operation.Transfer.Id!=id || operation.Transfer.Epoch!=epoch){SendControl(actor,"control-status",new{stage="stale"},true);return;}
        if(operation.Target!=actor || operation.Target.Host!=peer || operation.Target.Nonce!=s.Nonce)throw new ProtocolException("Target Host binding mismatch");
        if(context.Policy.Read().State!=ControlHandoff.Phase.Preparing){ReportBlockedControl(context);SendControl(actor,"control-status",new{stage="blocked"},true);return;}
        bool ready=ControlBool(message,"nativeLeaseReady");
        try{context.Policy.TargetReady(id,s.Id,epoch,ready);}catch(InvalidOperationException){
            if(s.Expires<=Now){End(s,"expired");return;}
            ReportBlockedControl(context);SendControl(actor,"control-status",new{stage="blocked"},true);return;
        }
        if(!ready){ReportBlockedControl(context);return;}
        if(s.Expires<=Now || !ControlCredentialsLive(s)){End(s,"expired");return;}
        // This is the sole live elevation point. Expiry was checked by the
        // regular session gate and policy, and only the bound Host can get here.
        s.Permission="view-control";s.ControlToken=operation.Token;s.ControlEpoch=epoch;
        SendControl(actor,"control-commit",new{handoffId=id,controlEpoch=epoch,intentId=operation.Intent,permission=s.Permission,controlToken=s.ControlToken});
        if(operation.Previous is {} released)SendControl(released,"control-commit",new{handoffId=id,controlEpoch=epoch,intentId="",permission="view-only",controlToken=""});
        context.Operation=null;
    }
    private void PrepareControl(ControlHost context){
        var operation=context.Operation??throw new ProtocolException("Control transaction missing");
        if(context.Policy.Read().State!=ControlHandoff.Phase.Preparing || operation.Target is not {} target)return;
        var s=target.Session;
        if(!sessions.ContainsKey(s.Id) || s.Expires<=Now || s.SuspendedUntil is not null || s.HostPeer!=target.Host || s.ViewerPeer!=target.Viewer || s.Nonce!=target.Nonce){
            context.Policy.Remove(s.Id);ReportBlockedControl(context);return;
        }
        SendControl(target,"control-prepare",new{handoffId=operation.Transfer.Id,controlEpoch=operation.Transfer.Epoch,intentId=operation.Intent,controlToken=operation.Token},true);
    }
    // Cleanup is permitted after expiry/removal ONLY on the saved Host binding.
    // It can clear a barrier, never elevate or revive a cancelled target grant.
    private void ControlReleased(Peer peer,JsonElement message){
        if(!settings.LiveControlHandoff || peer.Role!="host" || peer.ControlHandoffProtocol!=1)throw new ProtocolException("Host cleanup proof required");
        var id=ControlHex(message,"handoffId",32);var session=ControlHex(message,"sessionId",32);var nonce=ControlHex(message,"nonce",64);long epoch=ControlEpoch(message);
        var context=controlHosts.Values.SingleOrDefault(h=>h.Operation?.Transfer.Id==id)??throw new ProtocolException("Unknown cleanup transaction");
        var operation=context.Operation!;var binding=operation.Binding(context.Policy.Read().CleanupOwner);
        if(binding is null || binding.Session.Id!=session || binding.Nonce!=nonce || binding.Host!=peer || operation.Transfer.Epoch!=epoch)throw new ProtocolException("Cleanup Host binding mismatch");
        if(!message.TryGetProperty("nativeGeneration",out var generation) || generation.ValueKind!=JsonValueKind.Number || !generation.TryGetInt64(out var native) || native<1)throw new ProtocolException("Native cleanup generation required");
        var proof=new ControlHandoff.ReleaseProof(ControlBool(message,"epochFenced"),ControlBool(message,"keysReleased"),ControlBool(message,"buttonsReleased"),ControlBool(message,"osLeaseReleased"));
        context.Policy.Released(id,session,epoch,proof);
        var phase=context.Policy.Read().State;
        if(phase==ControlHandoff.Phase.Preparing){PrepareControl(context);return;}
        if(phase==ControlHandoff.Phase.Blocked){ReportBlockedControl(context);return;}
        foreach(var participant in context.Participants.Values)SendControl(participant,"control-status",new{stage="view-only"});
        context.Operation=null;context.BlockedObserved=false;
        if(context.Participants.Count==0 && !sessions.Values.Any(s=>s.Host==binding.Session.Host))controlHosts.Remove(binding.Session.Host);
    }
    private void ReportBlockedControl(ControlHost context){
        if(!context.BlockedObserved){context.BlockedObserved=true;context.RecoveryFloor=controlRegistrationEpoch;}
        var operation=context.Operation;if(operation is null || operation.BlockedReported)return;
        operation.BlockedReported=true;
        foreach(var participant in context.Participants.Values)SendControl(participant,"control-status",new{stage="blocked"});
        if(operation.Binding(context.Policy.Read().CleanupOwner) is {} cleanup)SendControl(cleanup,"control-revoke",new{handoffId=operation.Transfer.Id,controlEpoch=operation.Transfer.Epoch});
    }
    private void PauseControlSession(Session s){
        if(!s.ControlHandoff || !controlHosts.TryGetValue(s.Host,out var context) || !context.Participants.Remove(s.Id,out var binding))return;
        s.Permission="view-only";s.ControlToken="";
        context.Policy.Remove(s.Id);var snapshot=context.Policy.Read();
        if(snapshot.Pending is {} pending && context.Operation?.Transfer.Id!=pending.Id){
            var cleanup=binding.Session.Id==snapshot.CleanupOwner?binding:snapshot.CleanupOwner is {} owner?context.Participants.GetValueOrDefault(owner):null;
            if(cleanup is not null)context.Operation=new(pending,cleanup,null,"");
        }
        if(snapshot.State==ControlHandoff.Phase.Blocked)ReportBlockedControl(context);
        if(snapshot.State==ControlHandoff.Phase.Stable && context.Participants.Count==0)controlHosts.Remove(s.Host);
    }
    private void TickControl(){foreach(var context in controlHosts.Values)if(context.Policy.Read().State==ControlHandoff.Phase.Blocked)ReportBlockedControl(context);}
    private void RecoverControlHost(Peer peer,JsonElement message){
        TickControl();
        if(!settings.LiveControlHandoff || peer.Role!="host" || peer.HostSlot is null || peer.ControlHandoffProtocol!=1 ||
           (DesktopDirectory.ProductPeer(peer.Id) && desktop?.Credential(peer.Id) is null) ||
           peer.ControlRecoveryChallenge is null || peer.ControlRecoveryStarted is not long began ||
           (timeProvider??TimeProvider.System).GetElapsedTime(began,(timeProvider??TimeProvider.System).GetTimestamp())>=TimeSpan.FromSeconds(10) ||
           ControlHex(message,"challenge",64)!=peer.ControlRecoveryChallenge)throw new ProtocolException("Recovery Host challenge rejected");
        peer.ControlRecoveryChallenge=null; // One use; never replay a barrier proof.
        bool clean=ControlBool(message,"nativeMutexBarrier");
        if(!controlHosts.TryGetValue(peer.Id,out var context) || !clean)return;
        if(context.Policy.Read().State!=ControlHandoff.Phase.Blocked || peer.ControlRegistrationEpoch<=context.RecoveryFloor || sessions.Values.Any(s=>s.Host==peer.Id && s.Permission=="view-control"))return;
        // A fresh Host worker must acquire/release the protected OS mutex with
        // poison clear. This is native barrier evidence, NOT disconnect as key-up.
        var floor=Math.Max(context.Policy.Read().Pending?.Epoch??0,sessions.Values.Where(s=>s.Host==peer.Id).Select(s=>s.ControlEpoch).DefaultIfEmpty(0).Max());
        controlHosts[peer.Id]=new(timeProvider??TimeProvider.System,floor);
        foreach(var s in sessions.Values.Where(s=>s.Host==peer.Id && s.Approved && s.SuspendedUntil is null && !s.IcePending))TrackControlSession(s);
        if(!sessions.Values.Any(s=>s.Host==peer.Id))controlHosts.Remove(peer.Id);
    }
}
