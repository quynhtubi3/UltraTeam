using System.Security.Cryptography;
using System.Text.Json;

namespace ThreeTView.Signaling;

// Held by the original session so cancellation, revocation and expiry discard both tickets.
internal sealed class ReversePairing {
    internal string HostTicket {get;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    internal string ViewerTicket {get;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    internal Peer? Host;
    internal Peer? Viewer;
}

public sealed partial class SessionHub {
    // Called under the hub lock after checking the exact peer, session and nonce.
    // Agreement is intent only. It is never a reverse control grant or an input release receipt.
    private void HandleRoleInvitation(Session session,Peer sender,string type,JsonElement message){
        var host=session.HostPeer;
        var viewer=session.ViewerPeer;
        if(session.ControlHandoff || session.HostSlot is null || host is not {RoleInviteSupported:true} || viewer is not {RoleInviteSupported:true} ||
           session.SuspendedUntil!=null || session.IcePending || session.RenewalPending ||
           session.HostFingerprint==null || session.ViewerFingerprint==null || session.Permission!="view-control")
            throw new ProtocolException("Role invitation unavailable");

        if(type=="role-invite"){
            if(sender==host && !(host.HostInviteSupported && viewer.HostInviteSupported && host.RoleReverseSupported && viewer.RoleReverseSupported && DesktopDirectory.ProductHost(session.Host) && DesktopDirectory.ProductPeer(session.Viewer) && ReverseCredentialsLive(session)))throw new ProtocolException("Host invitation unavailable");
            if(session.RoleReleaseId!=null)return;
            if(session.RoleInviteId!=null && session.RoleInviteExpires>Now)return;
            var id=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            session.RoleInviteId=id;
            session.HostInvited=sender==host;
            session.RoleInviteExpires=DateTimeOffset.FromUnixTimeMilliseconds(
                Math.Min(session.Expires.ToUnixTimeMilliseconds(),Now.AddSeconds(30).ToUnixTimeMilliseconds()));
            var prompt=new{type="role-invited",sessionId=session.Id,nonce=session.Nonce,inviteId=id,hostInvited=session.HostInvited,expires=session.RoleInviteExpires};
            host.Send(prompt);
            viewer.Send(prompt);
            return;
        }
        if((type=="role-answer" && sender!=(session.HostInvited?viewer:host))||(type=="role-cancel" && sender!=(session.HostInvited?host:viewer)))
            throw new ProtocolException("Wrong role invitation participant");
        var invite=Json.Text(message,"inviteId",32);
        // A late UI response can race cancellation or expiry. Leave the ordinary session alive.
        if(session.RoleInviteId!=invite || session.RoleInviteExpires<=Now)return;
        var accepted=false;
        if(type=="role-answer"){
            if(!message.TryGetProperty("accepted",out var decision) || decision.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new ProtocolException("Missing invitation decision");
            accepted=decision.GetBoolean();
        }
        session.RoleInviteId=null;
        var outcome=new{type="role-invite-result",sessionId=session.Id,nonce=session.Nonce,inviteId=invite,accepted};
        viewer.Send(outcome);
        host.Send(outcome);
        if(accepted){
            session.RoleReleaseId=invite;
            session.RoleInviteExpires=Now.AddSeconds(5);
            host.Send(new{type="role-release",sessionId=session.Id,nonce=session.Nonce,inviteId=invite});
        }
    }

    private void FinishRoleRelease(Session s,Peer sender,JsonElement message){
        if(sender!=s.HostPeer || Json.Text(message,"inviteId",32)!=s.RoleReleaseId)
            throw new ProtocolException("Role cleanup binding mismatch");
        if(s.RoleInviteExpires<=Now){End(s,"role-cleanup-timeout");return;}
        if(!message.TryGetProperty("nativeGeneration",out var gen) || gen.ValueKind!=JsonValueKind.Number || !gen.TryGetInt64(out var generation) || generation<=0)
            throw new ProtocolException("Native cleanup generation required");
        var receipt=new ControlHandoff.ReleaseProof(ControlBool(message,"epochFenced"),ControlBool(message,"keysReleased"),
            ControlBool(message,"buttonsReleased"),ControlBool(message,"osLeaseReleased"));
        if(s.ReversePairing!=null)return;
        if(receipt.Complete && s.HostPeer is {RoleReverseSupported:true} oldHost && s.ViewerPeer is {RoleReverseSupported:true} oldViewer &&
           DesktopDirectory.ProductHost(s.Host) && DesktopDirectory.ProductPeer(s.Viewer) && ReverseCredentialsLive(s)){
            var pair=s.ReversePairing=new ReversePairing();
            s.RoleInviteExpires=Now.AddSeconds(15);
            void Notify(Peer peer,string role,string ticket)=>peer.Send(new{type="role-join-ready",sessionId=s.Id,nonce=s.Nonce,
                inviteId=s.RoleReleaseId,role,ticket,expires=s.RoleInviteExpires<s.Expires?s.RoleInviteExpires:s.Expires});
            try{
                Notify(oldHost,"viewer",pair.ViewerTicket);
                Notify(oldViewer,"host",pair.HostTicket);
            }catch(ProtocolException){End(s,"role-change-interrupted");throw;}
            return;
        }
        End(s,receipt.Complete?"role-change-released":"role-cleanup-failed");
    }

    private bool ReverseCredentialsLive(Session s)=>desktop?.Credential(s.Host)!=null && desktop.Credential(s.Viewer)!=null &&
        desktop.Credential(s.Viewer[..^2]+"_h")!=null && desktop.Credential(s.Host[..^2]+"_v")!=null;

    private void JoinReversePair(Peer peer,JsonElement message){
        var id=Json.Text(message,"sessionId",32);
        if(!sessions.TryGetValue(id,out var old) || old.ReversePairing is not {} pair || !peer.RoleReverseSupported ||
           old.Expires<=Now || old.RoleInviteExpires<=Now || !ReverseCredentialsLive(old))
            throw new ProtocolException("Role pairing unavailable");
        var hostId=old.Viewer[..^2]+"_h";
        var viewerId=old.Host[..^2]+"_v";
        var asHost=peer.Role=="host" && peer.Id==hostId && peer.HostSlot!=null;
        if(!asHost && (peer.Role!="viewer" || peer.Id!=viewerId))throw new ProtocolException("Role pairing unavailable");
        var ticket=ControlHex(message,"ticket",64);
        if(!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(ticket),Convert.FromHexString(asHost?pair.HostTicket:pair.ViewerTicket)))
            throw new ProtocolException("Role pairing unavailable");
        ref var participant=ref (asHost?ref pair.Host:ref pair.Viewer);
        if(participant!=null)throw new ProtocolException("Role ticket already used");
        participant=peer;
        if(pair.Host is not {} host || pair.Viewer is not {} viewer)return;
        if(!Live(host) || !Live(viewer) || sessions.Values.Any(s=>s.ViewerPeer==viewer || s.HostPeer==host ||
            (s.Host==hostId && s.Viewer==viewerId)) || sessions.Values.Count(s=>s.Viewer==viewerId)>=settings.MaxSessionsPerViewer ||
            sessions.Values.Count(s=>s.Host==hostId)>=HostCapacity(host)){
            End(old,"role-target-unavailable");return;
        }
        var pendingUntil=Now.AddSeconds(settings.PendingSeconds);
        var next=new Session(hostId,viewerId,pendingUntil<old.Expires?pendingUntil:old.Expires){HostPeer=host,ViewerPeer=viewer,HostSlot=host.HostSlot};
        End(old,"role-change-released");
        sessions.Add(next.Id,next);
        // A dedicated event avoids treating the invitation as a verified product PIN.
        // No media grant until the new Host validates local intent and sends approve.
        try{
            host.Send(new{type="role-request",sessionId=next.Id,previousSessionId=id,inviteId=old.RoleReleaseId,viewerId,expires=next.Expires,
                chatAllowed=old.ChatAllowed && next.HostPeer!.ChatProtocol==1 && next.ViewerPeer!.ChatProtocol==1,
                renewableAvailable=old.Renewable && RenewalAvailable(next)});
            viewer.Send(new{type="pending",sessionId=next.Id,hostId,previousSessionId=id});
        }catch(ProtocolException){End(next,"role-change-interrupted");throw;}
    }
}
