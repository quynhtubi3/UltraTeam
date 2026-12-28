using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace ThreeTView.Signaling;
public sealed class ProtocolException(string message) : Exception(message);
public sealed class PeerTransportClosedException : IOException;
public sealed record DeviceCredential(string Id, string Role, string TokenSha256);
// STUN/TURN endpoints are operator configuration. TurnSecret authenticates coturn
// REST credentials and is never sent to clients or written to logs.
public sealed record IceSettings(string[] StunUrls,string[] TurnUrls,string TurnSecret,string TurnRealm="ThreeTView",int CredentialSeconds=600);
public sealed record ServerSettings(int Port, string CertificateFile, string CertificatePassword, DeviceCredential[] Devices, int PendingSeconds=30, int SessionSeconds=300, string ListenAddress="127.0.0.1",bool EnableDesktopEnrollment=false,bool AllowLegacyCredentials=true,int DesktopPasswordSeconds=600,string? StateDirectory=null,IceSettings? Ice=null,bool BehindProxy=false,string[]? TrustedProxies=null,string? SignedEndpointFile=null,bool AllowPublicListener=false,CloudflareTurnSettings? CloudflareTurn=null,int MaxSessionsPerViewer=1,int MaxViewersPerHost=1,bool RenewableSessions=false,bool LiveControlHandoff=false,bool ConcurrentControl=false,bool PasswordAccess=false);
public sealed record PresenceRequest(string? DeviceId,string? RequesterId,string? Token);
public sealed record TurnCredential(string Username,string Password,DateTimeOffset Expires);
public static class TurnCredentials {
    // coturn REST convention: username is "<unix-expiry>:<opaque-id>" and the
    // password is base64(HMAC-SHA1(static-auth-secret, username)). Expiry is the
    // earlier of the configured lifetime and the authorization it serves; a
    // caller must never authorize a session longer than the credential lifetime.
    public static TurnCredential Issue(IceSettings ice,string identity,DateTimeOffset notAfter) {
        var expires=DateTimeOffset.UtcNow.AddSeconds(ice.CredentialSeconds);if(notAfter<expires)expires=notAfter;
        var username=expires.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+identity;
        var password=Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(ice.TurnSecret),Encoding.UTF8.GetBytes(username)));
        return new(username,password,expires);
    }
}
public static class Json {
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    public static string Text(JsonElement value,string key,int max=65536) {
        if(!value.TryGetProperty(key,out var property) || property.ValueKind!=JsonValueKind.String) throw new ProtocolException("Missing string");
        var text=property.GetString()!; if(text.Length==0 || text.Length>max) throw new ProtocolException("Invalid string size"); return text;
    }
    public static async Task<JsonElement> Receive(WebSocket socket,CancellationToken cancellation) {
        using var data=new MemoryStream(); var bytes=new byte[4096];
        while(true) {
            var result=await socket.ReceiveAsync(bytes.AsMemory(),cancellation);
            if(result.MessageType==WebSocketMessageType.Close)throw new PeerTransportClosedException();
            if(result.MessageType!=WebSocketMessageType.Text) throw new ProtocolException("Text signaling required");
            if(data.Length+result.Count>65536) throw new ProtocolException("Signaling message too large");
            data.Write(bytes,0,result.Count); if(result.EndOfMessage) break;
        }
        using var document=JsonDocument.Parse(data.ToArray(),new JsonDocumentOptions{MaxDepth=16}); return document.RootElement.Clone();
    }
}
public sealed class Peer(string id,string role,WebSocket socket,int chatProtocol=0,int maxViewers=1,int? hostSlot=null,int sessionLeaseProtocol=0,int controlHandoffProtocol=0,int concurrentInputProtocol=0,int passwordAccessProtocol=0,bool passwordAccessEnabled=false) {
    internal bool PairRejected {get;set;}
    public bool RoleInviteSupported {get;init;}
    public bool HostInviteSupported {get;init;}
    public bool RoleReverseSupported {get;init;}
    public int ViewerRoomVersion {get;init;}
    public int ConcurrentInputProtocol {get;}=concurrentInputProtocol;
    public int PasswordAccessProtocol {get;}=passwordAccessProtocol;
    public bool PasswordAccessEnabled {get;}=passwordAccessEnabled;
    public int ChatProtocol {get;}=chatProtocol;
    public bool TlsFallback {get;init;}
    public bool StreamRenewal {get;init;}
    public int SessionLeaseProtocol {get;}=sessionLeaseProtocol;
    public int ControlHandoffProtocol {get;}=controlHandoffProtocol;
    public string? ControlRecoveryChallenge {get;set;}
    public long? ControlRecoveryStarted {get;set;}
    public long ControlRegistrationEpoch {get;set;}
    // Concurrent viewers this host connection can serve; older engines omit it and stay at one.
    public int MaxViewers {get;}=maxViewers;
    public int? HostSlot {get;}=hostSlot;
    public string Id {get;}=id;
    public string Role {get;}=role;
    public Channel<string> Outbound {get;}=Channel.CreateBounded<string>(new BoundedChannelOptions(64){FullMode=BoundedChannelFullMode.Wait,SingleReader=true});
    private long window=Environment.TickCount64; private int messages;
    public void RateCheck() {
        var now=Environment.TickCount64; if(now-window>=1000) {window=now;messages=0;}
        if(++messages>80) throw new ProtocolException("Message rate exceeded");
    }
    public void Send(object message) { if(!Outbound.Writer.TryWrite(JsonSerializer.Serialize(message,Json.Options))) {socket.Abort(); throw new ProtocolException("Signaling backlog");} }
    public async Task SendLoop(CancellationToken token) {await foreach(var text in Outbound.Reader.ReadAllAsync(token)) await socket.SendAsync(Encoding.UTF8.GetBytes(text),WebSocketMessageType.Text,true,token);}
    public void Close() {Outbound.Writer.TryComplete();socket.Abort();}
}
public sealed class Session(string host,string viewer,DateTimeOffset expires) {
    public bool HostInvited {get;set;}
    public string? RoleInviteId {get;set;}
    public string? RoleReleaseId {get;set;}
    internal ReversePairing? ReversePairing {get;set;}
    public DateTimeOffset RoleInviteExpires {get;set;}
    public string Id {get;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    public string Nonce {get;private set;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string Host {get;}=host; public string Viewer {get;}=viewer;
    // Sessions bind to one signaling connection per side, not to a device ID: a
    // viewer device may hold several connections, each owning at most one session.
    // A null slot means that side dropped and may rebind only via nonce-checked resume.
    public Peer? HostPeer {get;set;} public Peer? ViewerPeer {get;set;}
    public int? HostSlot {get;init;}
    public DateTimeOffset Expires {get;set;}=expires;
    public bool Renewable {get;set;}
    public bool RenewalPending {get;set;}
    public Peer? RenewalOldHost {get;set;}
    public Peer? RenewalOldViewer {get;set;}
    public RenewalProofs? Proofs {get;set;}
    public long LeaseGeneration {get;set;}
    public bool Approved {get;set;}
    public bool ControlHandoff {get;set;}
    public bool ConcurrentControl {get;set;}
    public string ControlToken {get;set;}="";
    public long ControlEpoch {get;set;}
    public long LastControlIntent {get;set;}
    public bool ChatAllowed {get;set;}
    public bool IcePending {get;set;}
    public long IceAttempt {get;set;}
    public DateTimeOffset? RelayRefreshBy {get;set;}
    internal long PreparedGeneration=-1;
    internal ExternalIceGrant[]? PreparedRelay;
    public string Permission {get;set;}="view-only";
    public string? HostFingerprint {get;set;} public string? ViewerFingerprint {get;set;}
    public bool FormatSent {get;set;}
    public int CandidateCount {get;set;}
    public DateTimeOffset? SuspendedUntil {get;set;}
    public HashSet<string> ResumeReady {get;}=[];
    public void RotateCredentials(){Nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));HostFingerprint=null;ViewerFingerprint=null;FormatSent=false;CandidateCount=0;LastControlIntent=0;}
}
public sealed partial class SessionHub(ServerSettings settings,DesktopDirectory? desktop=null,IExternalIceIssuer? externalIce=null,TimeProvider? timeProvider=null,ILogger? logger=null) {
    // Server-owned test clock; production defaults to System. Clients cannot
    // select or advance this dependency through signaling messages.
    private DateTimeOffset Now=>(timeProvider??TimeProvider.System).GetUtcNow();
    public const int ViewerConnectionCeiling=12,HostViewerCeiling=8,GlobalSessionLimit=128;
    private sealed record ApprovalWork(Session Session,string Nonce,Peer Host,Peer Viewer,bool Resumed,long Attempt,DateTimeOffset? ExtendedRelayDeadline,ExternalIceGrant[]? Prepared);
    private readonly object mutex=new();
    private readonly Dictionary<string,List<Peer>> connections=[];
    private readonly Dictionary<string,Session> sessions=[];
    private bool Live(Peer peer)=>connections.TryGetValue(peer.Id,out var list) && list.Contains(peer);
    private Peer? HostConnection(string id)=>connections.TryGetValue(id,out var list)?list.FirstOrDefault(p=>p.Role=="host"):null;
    private int HostCapacity(Peer host)=>host.HostSlot is not null?settings.MaxViewersPerHost:Math.Min(host.MaxViewers,settings.MaxViewersPerHost);
    private Peer? AvailableHost(string id)=>connections.TryGetValue(id,out var peers)?peers.FirstOrDefault(p=>p.Role=="host" &&
        (p.HostSlot is null || !sessions.Values.Any(s=>s.Host==id && s.HostSlot==p.HostSlot))):null;
    public Peer Register(JsonElement message,WebSocket socket) {
        if(Json.Text(message,"type",32)!="register") throw new ProtocolException("Registration required");
        var (id,credential)=AuthenticateDevice(message);
        return RegisterAuthenticated(message,socket,id,credential);
    }
    private (string,DeviceCredential) AuthenticateDevice(JsonElement message){
        var id=Json.Text(message,"deviceId",64); var token=Json.Text(message,"token",128);
        var credential=desktop?.Credential(id) ?? (settings.AllowLegacyCredentials?settings.Devices.SingleOrDefault(d=>d.Id==id):null) ?? throw new ProtocolException("Authentication failed");
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes(token));
        if(!CryptographicOperations.FixedTimeEquals(digest,Convert.FromHexString(credential.TokenSha256))) throw new ProtocolException("Authentication failed");
        return (id,credential);
    }
    private Peer RegisterAuthenticated(JsonElement message,WebSocket socket,string id,DeviceCredential credential){
        lock(mutex) {
            if(settings.LiveControlHandoff)TickControl();
            int? hostSlot=null;
            if(message.TryGetProperty("hostPoolProtocol",out var pool)) {
                if(credential.Role!="host" || pool.ValueKind!=JsonValueKind.Number || !pool.TryGetInt32(out int version) || version!=1 ||
                   !message.TryGetProperty("hostSlot",out var slot) || slot.ValueKind!=JsonValueKind.Number || !slot.TryGetInt32(out int index) ||
                   index<0 || index>=Math.Min(4,settings.MaxViewersPerHost))throw new ProtocolException("Invalid host pool capability");
                hostSlot=index;
            }else if(message.TryGetProperty("hostSlot",out _))throw new ProtocolException("Host pool capability required");
            connections.TryGetValue(id,out var existing);
            if(existing is not null && (existing.Count>=(credential.Role=="viewer"?settings.MaxSessionsPerViewer:hostSlot is null?1:Math.Min(4,settings.MaxViewersPerHost)) ||
                credential.Role=="host" && (hostSlot is null || existing.Any(p=>p.HostSlot is null || p.HostSlot==hostSlot))))throw new ProtocolException("Device already connected");
            int chatProtocol=0;
            if(message.TryGetProperty("chatProtocol",out var capability)) {
                if(capability.ValueKind!=JsonValueKind.Number || !capability.TryGetInt32(out chatProtocol) || chatProtocol is <0 or >1)throw new ProtocolException("Invalid chat protocol");
            }
            int maxViewers=1;
            if(message.TryGetProperty("maxViewers",out var viewers)) {
                if(viewers.ValueKind!=JsonValueKind.Number || !viewers.TryGetInt32(out maxViewers) || maxViewers is <1 or >HostViewerCeiling)throw new ProtocolException("Invalid viewer capacity");
            }
            if(hostSlot is not null && maxViewers!=1)throw new ProtocolException("One participant per isolated host slot");
            int leaseProtocol=0;
            if(message.TryGetProperty("sessionLeaseProtocol",out var leaseCapability)){
                if(leaseCapability.ValueKind!=JsonValueKind.Number || !leaseCapability.TryGetInt32(out leaseProtocol) || leaseProtocol is <0 or >1)throw new ProtocolException("Invalid session lease protocol");
            }
            int handoffProtocol=0;
            if(message.TryGetProperty("controlHandoffProtocol",out var handoffCapability) &&
               (handoffCapability.ValueKind!=JsonValueKind.Number || !handoffCapability.TryGetInt32(out handoffProtocol) || handoffProtocol is <0 or >1))throw new ProtocolException("Invalid control handoff capability");
            int tlsProtocol=0;
            if(message.TryGetProperty("turnTlsProtocol",out var tls) &&
               (tls.ValueKind!=JsonValueKind.Number || !tls.TryGetInt32(out tlsProtocol) || tlsProtocol is <0 or >1))
                throw new ProtocolException("Invalid TURN TLS capability");
            int concurrentProtocol=0;
            if(message.TryGetProperty("concurrentInputProtocol",out var concurrentCapability) &&
               (concurrentCapability.ValueKind!=JsonValueKind.Number || !concurrentCapability.TryGetInt32(out concurrentProtocol) || concurrentProtocol is <0 or >1))throw new ProtocolException("Invalid concurrent input capability");
            int passwordProtocol=0;bool passwordEnabled=false;
            if(message.TryGetProperty("passwordAccessProtocol",out var passwordCapability) && (passwordCapability.ValueKind!=JsonValueKind.Number||!passwordCapability.TryGetInt32(out passwordProtocol)||passwordProtocol is <0 or >1))throw new ProtocolException("Invalid password access capability");
            if(message.TryGetProperty("passwordAccessEnabled",out var passwordMode)){
                if(passwordMode.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new ProtocolException("Invalid password access mode");
                passwordEnabled=passwordMode.GetBoolean();
            }
            if(passwordEnabled&&(passwordProtocol!=1||credential.Role!="host"||!DesktopDirectory.ProductHost(id)))throw new ProtocolException("Password access requires product Host capability");
            int inviteVersion=0;
            if(message.TryGetProperty("roleInviteProtocol",out var inviteCapability)){
                if(inviteCapability.ValueKind!=JsonValueKind.Number || !inviteCapability.TryGetInt32(out inviteVersion) || inviteVersion is <0 or >2)
                    throw new ProtocolException("Invalid role invitation capability");
            }
            var reverse=inviteVersion==2 || inviteVersion==1 && message.TryGetProperty("roleReverseProtocol",out var capabilityReverse) &&
                capabilityReverse.ValueKind==JsonValueKind.Number && capabilityReverse.TryGetInt32(out var rv) && rv==1;
            var peer=new Peer(id,credential.Role,socket,chatProtocol,maxViewers,hostSlot,leaseProtocol,handoffProtocol,concurrentInputProtocol:concurrentProtocol,passwordAccessProtocol:passwordProtocol,passwordAccessEnabled:passwordEnabled){
                TlsFallback=tlsProtocol==1 && settings.CloudflareTurn?.EnableTlsFallback==true,
                StreamRenewal=message.TryGetProperty("streamRenewal",out var stream) && stream.ValueKind==JsonValueKind.True,RoleInviteSupported=inviteVersion>=1,RoleReverseSupported=reverse,HostInviteSupported=message.TryGetProperty("hostRoleInvite",out var hostInvite) && hostInvite.ValueKind==JsonValueKind.True,
                ViewerRoomVersion=message.TryGetProperty("viewerRoomProtocol",out var room) && room.ValueKind==JsonValueKind.Number && room.TryGetInt32(out var roomVersion) && roomVersion is 1 or 2?roomVersion:0};
            if(settings.LiveControlHandoff && peer.Role=="host" && hostSlot is not null && handoffProtocol==1){
                if(controlRegistrationEpoch==long.MaxValue)throw new ProtocolException("Control registration epoch exhausted");
                peer.ControlRegistrationEpoch=++controlRegistrationEpoch;peer.ControlRecoveryStarted=(timeProvider??TimeProvider.System).GetTimestamp();
                peer.ControlRecoveryChallenge=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            }
            if(existing is null)connections.Add(id,existing=[]);
            existing.Add(peer);
            peer.Send(new{type="registered",deviceId=id,role=peer.Role,protocol=2,maxViewers=peer.Role=="host"?HostCapacity(peer):0,maxSessions=peer.Role=="viewer"?settings.MaxSessionsPerViewer:0,hostPoolCapacity=peer.Role=="host" && hostSlot is not null?Math.Min(4,settings.MaxViewersPerHost):1,sessionLeaseProtocol=1,controlHandoffProtocol=settings.LiveControlHandoff?1:0,concurrentInputProtocol=settings.ConcurrentControl && concurrentProtocol==1?1:0,passwordAccessProtocol=settings.PasswordAccess&&peer.Role=="host"&&passwordProtocol==1?1:0,controlRecoveryChallenge=peer.ControlRecoveryChallenge}); return peer;
        }
    }
    public void Handle(Peer peer,JsonElement message) {
        if(settings.CloudflareTurn is not null)throw new InvalidOperationException("External ICE requires asynchronous handling");
        HandleCore(peer,message,null);
    }
    public async Task HandleAsync(Peer peer,JsonElement message,CancellationToken cancellation=default) {
        if(settings.CloudflareTurn is not null && externalIce is null)throw new InvalidOperationException("External ICE issuer required");
        ApprovalWork? work=null;
        HandleCore(peer,message,value=>work=value);
        if(work is null)return;
        try {
            var grants=work.Prepared??await Task.WhenAll(IssueForPeerAsync(work,"host",cancellation),IssueForPeerAsync(work,"viewer",cancellation));
            lock(mutex) {
                var s=work.Session;
                if(!CurrentIceWork(work))return;
                cancellation.ThrowIfCancellationRequested();
                if(s.Expires<=Now||s.HostPeer!=work.Host||s.ViewerPeer!=work.Viewer||
                    (DesktopDirectory.ProductPeer(s.Host)&&desktop?.Credential(s.Host) is null)||
                    (DesktopDirectory.ProductPeer(s.Viewer)&&desktop?.Credential(s.Viewer) is null)||grants.Any(g=>g.ValidUntil<s.Expires)) {End(s,"expired");return;}
                s.RelayRefreshBy=work.ExtendedRelayDeadline is null ? null : grants.Min(g=>g.ValidUntil);
                if(work.Resumed)s.RotateCredentials();
                TrackControlSession(s);
                var participants=new[]{work.Host,work.Viewer};
                for(int i=0;i<participants.Length;i++) {
                    var approved=Approval(s,participants[i].Id,work.Resumed);
                    approved["iceServers"]=grants[i].Servers;approved["relayOnly"]=settings.CloudflareTurn!.RelayOnly;
                    if(participants[i].TlsFallback && grants[i].TlsServers.Length>0)
                        approved["turnTlsServers"]=grants[i].TlsServers;
                    // Diagnostic estimate only. Never use relay lifetime as an authorization.
                    approved["turnEstimateMs"]=Math.Max(0L,(long)(grants[i].ValidUntil-Now).TotalMilliseconds);
                    participants[i].Send(approved);
                }
                s.IcePending=false;
            }
        }catch(Exception error) when(error is TurnIssuanceException or OperationCanceledException) {
            lock(mutex){
                if(!CurrentIceWork(work))return;
                if(error is OperationCanceledException && cancellation.IsCancellationRequested && work.Resumed && work.Session.Expires>Now){
                    Suspend(work.Session,"relay-cancelled");
                    return;
                }
                End(work.Session,work.Session.Expires<=Now?"expired":"relay-unavailable");
            }
        }
    }
    // Called under mutex. A suspended or replaced peer must never complete old issuance work.
    private bool CurrentIceWork(ApprovalWork work){
        var session=work.Session;
        return sessions.GetValueOrDefault(session.Id)==session && session.IcePending && session.SuspendedUntil is null &&
            session.IceAttempt==work.Attempt && session.Nonce==work.Nonce && session.HostPeer==work.Host && session.ViewerPeer==work.Viewer;
    }
    private async Task<ExternalIceGrant> IssueForPeerAsync(ApprovalWork work,string role,CancellationToken cancellation){
        var expires=work.Session.Expires;
        for(int attempt=0;;attempt++){
            cancellation.ThrowIfCancellationRequested();
            lock(mutex){
                if(!CurrentIceWork(work) || Now>=expires)throw new OperationCanceledException();
            }
            try{return await externalIce!.IssueAsync(work.ExtendedRelayDeadline??expires,cancellation);}
            catch(TurnIssuanceException error){
                // Spread simultaneous resumed peers. Respect provider backoff and
                // leave an extra attempt only for transport faults, never 429.
                var delay=TimeSpan.FromMilliseconds((attempt==0?500:1000)+Random.Shared.Next(0,201));
                if(error.RetryAfter>delay)delay=error.RetryAfter;
                bool extra=attempt==1 && (error.Reason is TurnFailure.Timeout or TurnFailure.Transport)
                    && expires-Now>delay+TimeSpan.FromSeconds(5);
                bool retry=work.Resumed && (attempt==0 || extra) && error.Transient &&
                    delay<=TimeSpan.FromSeconds(4) && expires-Now>delay;
                logger?.LogWarning("TURN issuance failed: role={Role} resume={Resume} attempt={Attempt} category={Category} retry={Retry}",role,work.Resumed,attempt+1,error.Reason,retry);
                if(!retry)throw;
                await Task.Delay(delay,cancellation);
            }
        }
    }
    private void BeginApprovals(Session session,bool resumed,Action<ApprovalWork>? defer) {
        if(settings.LiveControlHandoff && !ControlCredentialsLive(session)){End(session,"expired");return;}
        if(settings.CloudflareTurn is null){TrackControlSession(session);foreach(var peer in new[]{session.HostPeer!,session.ViewerPeer!})peer.Send(Approval(session,peer.Id,resumed));return;}
        if(defer is null)throw new InvalidOperationException("Asynchronous approval required");
        // Capture one relay deadline for both issuances and retries. A relay grant
        // never extends the authorization deadline checked by HandleAsync.
        var duration=settings.CloudflareTurn.RenewableCredentialSeconds;
        DateTimeOffset? extended=duration>0 && session.Renewable && !session.ControlHandoff &&
            session.HostPeer!.StreamRenewal && session.ViewerPeer!.StreamRenewal
            ? Now.AddSeconds(duration) : null;
        // Single use after both fresh authenticated resumes. Retain all approval checks.
        var prepared=session.PreparedRelay;
        session.PreparedRelay=null;
        if(!resumed || extended is null || session.PreparedGeneration!=session.LeaseGeneration-1 ||
           prepared is null || prepared.Any(g=>g.ValidUntil<=session.Expires.AddSeconds(10)))prepared=null;
        session.IcePending=true;
        defer(new(session,session.Nonce,session.HostPeer!,session.ViewerPeer!,resumed,++session.IceAttempt,extended,prepared));
    }
    private void HandleCore(Peer peer,JsonElement message,Action<ApprovalWork>? defer) {
        peer.RateCheck(); var type=Json.Text(message,"type",32);
        lock(mutex) {
            if(!Live(peer)) throw new ProtocolException("Stale device");
            if(type=="role-join"){JoinReversePair(peer,message);return;}
            if(type=="control-recovered"){RecoverControlHost(peer,message);return;}
            if(type=="control-released"){ControlReleased(peer,message);return;}
            if(type=="request") {
                if(peer.PairRejected || peer.Role!="viewer" || sessions.Count>=GlobalSessionLimit || sessions.Values.Any(s=>s.ViewerPeer==peer) || sessions.Values.Count(s=>s.Viewer==peer.Id)>=settings.MaxSessionsPerViewer) throw new ProtocolException("Session request denied");
                var hostId=Json.Text(message,"hostId",64);
                if(DesktopDirectory.ProductPeer(peer.Id) && DesktopDirectory.ProductHost(hostId) &&
                   sessions.Values.Any(existing=>existing.Host==peer.Id[..24]+"_h" && existing.Viewer==hostId[..24]+"_v" && existing.Expires>Now))
                    throw new ProtocolException("Reverse connection already active");
                var pairReason="unavailable";
                if(DesktopDirectory.ProductHost(hostId) && (desktop is null || !desktop.Pair(hostId,peer.Id,message,out pairReason))){
                    // Legacy viewers retain the generic response. No new attempt on this connection.
                    if(message.TryGetProperty("pairResultProtocol",out var protocol) && protocol.ValueKind==JsonValueKind.Number &&
                       protocol.TryGetInt32(out var revision) && revision==1){
                        peer.PairRejected=true;
                        if(message.TryGetProperty("pairReason",out var detail) && detail.ValueKind==JsonValueKind.True)
                            peer.Send(new{type="pair-rejected",reason=pairReason});
                        else peer.Send(new{type="pair-rejected"});
                        return;
                    }
                    throw new ProtocolException("Connection authorization rejected");
                }
                // Pending, approved and suspended sessions all hold a viewer slot so a
                // reconnecting viewer can never be displaced by a new request.
                var host=AvailableHost(hostId);
                if(host is null || sessions.Values.Any(s=>s.Host==hostId && s.Viewer==peer.Id) || sessions.Values.Count(s=>s.Host==hostId)>=HostCapacity(host)) throw new ProtocolException("Host unavailable");
                var session=new Session(hostId,peer.Id,Now.AddSeconds(settings.PendingSeconds)){HostPeer=host,ViewerPeer=peer,HostSlot=host.HostSlot}; sessions.Add(session.Id,session);
                string? mode=null;if(message.TryGetProperty("performanceMode",out var choice)){mode=choice.GetString();if(mode is not ("balanced" or "low-latency" or "high-quality")){sessions.Remove(session.Id);throw new ProtocolException("Invalid performance mode");}}
                var viewerPublicId=DesktopDirectory.ProductPeer(peer.Id)?desktop?.PublicId(peer.Id[..24]):null;
                host.Send(new{type="request",sessionId=session.Id,viewerId=peer.Id,viewerPublicId,expires=session.Expires,performanceMode=mode,renewableAvailable=RenewalAvailable(session),passwordAccessAuthorized=settings.PasswordAccess && host.PasswordAccessEnabled && host.PasswordAccessProtocol==1 && DesktopDirectory.ProductHost(hostId) && desktop is {Persistent:true,PersistenceError:null}});
                peer.Send(new{type="pending",sessionId=session.Id,hostId,expires=session.Expires}); return;
            }
            var id=Json.Text(message,"sessionId",32);
            if(!sessions.TryGetValue(id,out var s) || s.Expires<=Now) throw new ProtocolException("Invalid/expired session");
            // Only the bound connection may act on a session. A sibling connection of
            // the same viewer device, or a forged session ID, is rejected; a dropped
            // side may claim its own empty slot only through a nonce-checked resume.
            bool fromHost=peer==s.HostPeer,claim=false;
            if(!fromHost && peer!=s.ViewerPeer) {
                claim=type=="resume" && (peer.Id==s.Host?s.HostPeer is null && peer.HostSlot==s.HostSlot:peer.Id==s.Viewer && s.ViewerPeer is null && !sessions.Values.Any(x=>x.ViewerPeer==peer));
                if(!claim) throw new ProtocolException("Invalid/expired session");
                fromHost=peer.Id==s.Host;
            }
            if(type=="approve" || type=="deny") {
                if(!fromHost || peer.Role!="host" || s.Approved) throw new ProtocolException("Only pending host may approve");
                if(type=="deny") {End(s,"denied");return;}
                var permission="view-only";
                if(message.TryGetProperty("permission",out var requested)) {
                    if(requested.ValueKind!=JsonValueKind.String) throw new ProtocolException("Invalid permission");
                    permission=requested.GetString()!;
                    if(permission is not ("view-only" or "view-control")) throw new ProtocolException("Invalid permission");
                }
                // A suspended controller keeps its reservation. An OS-level native
                // lease additionally prevents overlap while old input is released.
                bool concurrent=permission=="view-control" && ConcurrentAvailable(s);
                if(permission=="view-control" && (ControlReservationBusy(s.Host) || sessions.Values.Any(other=>other!=s && other.Host==s.Host && other.Approved && other.Permission=="view-control" && (!concurrent || !other.ConcurrentControl)))) {
                    peer.Send(new{type="control-unavailable",sessionId=s.Id});return;
                }
                // Optional capability: absent/old clients remain denied. Validate before
                // mutating the grant; chat never follows from view/control permission.
                bool chatAllowed=false;
                if(message.TryGetProperty("chatAllowed",out var chat)) {
                    if(chat.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new ProtocolException("Invalid chat permission");
                    chatAllowed=chat.GetBoolean();
                }
                bool renewable=false;
                if(message.TryGetProperty("renewable",out var requestedLease)){
                    if(requestedLease.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new ProtocolException("Invalid renewal consent");
                    renewable=requestedLease.GetBoolean();
                }
                if(renewable && !RenewalAvailable(s))throw new ProtocolException("Renewable session not supported by both peers/operator");
                s.Renewable=renewable;s.ChatAllowed=chatAllowed;s.ConcurrentControl=concurrent;
                s.Approved=true; s.Permission=permission; s.Expires=Now.AddSeconds(settings.SessionSeconds);
                BeginApprovals(s,false,defer);
                return;
            }
            if(!s.Approved || Json.Text(message,"nonce",64)!=s.Nonce) throw new ProtocolException("Approval/session credential required");
            if(s.RoleReleaseId is not null){
                if(type=="role-released")FinishRoleRelease(s,peer,message);
                else if(type is "disconnect" or "suspend" or "renew")End(s,"role-change-interrupted");
                return;
            }
            if(type is "role-invite" or "role-answer" or "role-cancel"){
                HandleRoleInvitation(s,peer,type,message);
                return;
            }
            if(type=="disconnect") {End(s,"peer-disconnected");return;}
            if(type is "control-request" or "control-select" or "control-ready"){HandleControl(peer,s,message,type,fromHost);return;}
            if(type=="renew"){
                if(!fromHost || !s.Renewable || !RenewalAvailable(s) || s.SuspendedUntil is not null || s.IcePending ||
                    s.HostFingerprint is null || s.ViewerFingerprint is null || s.RenewalPending ||
                    (s.Expires-Now).TotalSeconds>Math.Min(60,settings.SessionSeconds/3.0))throw new ProtocolException("Renewal denied");
                if(s.Proofs is not null)return;
                // A retained connection must have enough relay lifetime for the next lease,
                // including the proof window. Otherwise rotate via authenticated resume.
                bool canRetainRelay=s.RelayRefreshBy is not {} deadline || deadline>Now.AddSeconds(settings.SessionSeconds+10);
                if(canRetainRelay && s.HostPeer is {StreamRenewal:true} h && s.ViewerPeer is {StreamRenewal:true} v &&
                   !s.ControlHandoff && s.Expires-Now>TimeSpan.FromSeconds(12)){
                    var proof=new RenewalProofs(h,v,Now.AddSeconds(8));
                    s.Proofs=proof;
                    h.Send(proof.Challenge(s,true));
                    v.Send(proof.Challenge(s,false));
                    return;
                }
                // No expiry extension on a one-sided request. Both freshly
                // authenticated peers must resume before the old lease expires.
                s.RenewalPending=true;s.RenewalOldHost=s.HostPeer;s.RenewalOldViewer=s.ViewerPeer;
                Suspend(s,canRetainRelay?"renewal-reconnect":"relay-rotation");return;
            }
            if(type=="lease-confirm"){
                if(!s.Renewable || s.SuspendedUntil is not null || s.IcePending)throw new ProtocolException("Lease confirmation denied");
                peer.Send(new{type="lease-confirmed",sessionId=s.Id,nonce=s.Nonce,leaseGeneration=s.LeaseGeneration,validForMs=Math.Max(0,(long)(s.Expires-Now).TotalMilliseconds)});return;
            }
            if(type=="suspend"){Suspend(s,fromHost?"host-request":"viewer-request");return;}
            if(type=="resume") {
                if(s.RenewalPending && (peer==s.RenewalOldHost || peer==s.RenewalOldViewer))throw new ProtocolException("Renewal requires fresh authenticated connections");
                if(s.SuspendedUntil is null || s.SuspendedUntil<=Now)throw new ProtocolException("Session not resumable");
                if(claim){if(fromHost)s.HostPeer=peer;else s.ViewerPeer=peer;}
                s.ResumeReady.Add(peer.Id);
                if(s.ResumeReady.Contains(s.Host) && s.ResumeReady.Contains(s.Viewer) && s.HostPeer is not null && s.ViewerPeer is not null) {
                    if(s.ConcurrentControl && !ConcurrentAvailable(s))throw new ProtocolException("Concurrent input capability lost on resume");
                    if(s.RenewalPending){
                        if(!s.Renewable || !RenewalAvailable(s) || s.LeaseGeneration==long.MaxValue)throw new ProtocolException("Renewal no longer permitted");
                        if((DesktopDirectory.ProductPeer(s.Host)&&desktop?.Credential(s.Host) is null) ||
                           (DesktopDirectory.ProductPeer(s.Viewer)&&desktop?.Credential(s.Viewer) is null)){End(s,"expired");return;}
                        ++s.LeaseGeneration;s.Expires=Now.AddSeconds(settings.SessionSeconds);s.RenewalPending=false;s.RenewalOldHost=null;s.RenewalOldViewer=null;
                    }
                    if(settings.CloudflareTurn is null)s.RotateCredentials();
                    s.SuspendedUntil=null;s.ResumeReady.Clear();
                    BeginApprovals(s,true,defer);
                }
                return;
            }
            if(s.SuspendedUntil is not null || s.IcePending)throw new ProtocolException("Media negotiation suspended");
            var recipient=(fromHost?s.ViewerPeer:s.HostPeer) ?? throw new ProtocolException("Media negotiation suspended");
            if(type=="format") {
                if(!fromHost || s.FormatSent) throw new ProtocolException("Invalid format sender/state");
                int w=message.GetProperty("width").GetInt32(),h=message.GetProperty("height").GetInt32(),fps=message.GetProperty("fps").GetInt32();
                if(w<2 || h<2 || w>3840 || h>2160 || w%2!=0 || h%2!=0 || fps<1 || fps>60) throw new ProtocolException("Unsupported video format");
                var profile=Json.Text(message,"profile",6);
                if(profile.Length!=6 || profile.Any(c=>!Uri.IsHexDigit(c))) throw new ProtocolException("Invalid H264 profile");
                s.FormatSent=true;
            } else if(type=="sdp") {
                var kind=Json.Text(message,"kind",16); var sdp=Json.Text(message,"sdp",60000);
                if(!s.FormatSent || kind!=(fromHost?"offer":"answer") || !sdp.Contains("H264/90000",StringComparison.OrdinalIgnoreCase)) throw new ProtocolException("H264 negotiation required");
                var fingerprints=Fingerprint().Matches(sdp).Select(m=>m.Groups[1].Value.ToUpperInvariant()).Distinct().ToArray();
                if(fingerprints.Length!=1 || (fromHost?s.HostFingerprint:s.ViewerFingerprint)!=null || (!fromHost && s.HostFingerprint==null)) throw new ProtocolException("Fingerprint/session negotiation rejected");
                if(fromHost) s.HostFingerprint=fingerprints[0]; else s.ViewerFingerprint=fingerprints[0];
            } else if(type=="ice") {
                if(++s.CandidateCount>128) throw new ProtocolException("ICE candidate limit");
                Json.Text(message,"candidate",4096); Json.Text(message,"mid",64);
            } else throw new ProtocolException("Unsupported signaling message");
            recipient.Send(message);
        }
    }
    private bool RenewalAvailable(Session s)=>settings.RenewableSessions && s.HostPeer?.SessionLeaseProtocol==1 && s.ViewerPeer?.SessionLeaseProtocol==1;
    private bool ConcurrentAvailable(Session s)=>settings.ConcurrentControl && !settings.LiveControlHandoff && s.HostPeer?.HostSlot is not null && s.HostPeer.ConcurrentInputProtocol==1 && s.ViewerPeer?.ConcurrentInputProtocol==1 && connections.TryGetValue(s.Host,out var hosts) && hosts.All(h=>h.ConcurrentInputProtocol==1);
    private void End(Session s,string reason) {
        s.Proofs=null;
        PauseControlSession(s);
        sessions.Remove(s.Id);
        foreach(var peer in new[]{s.HostPeer,s.ViewerPeer}) if(peer is not null) {
            try {peer.Send(new{type="ended",sessionId=s.Id,reason});}
            catch(ProtocolException) {peer.Close();} // A stalled peer must not kill expiration/revocation.
        }
    }
    // ICE endpoints are scoped to one participant and one session generation. A
    // renewed approval receives fresh TURN credentials; nothing is embedded in the
    // client or persisted by the server. Local coturn credentials expire with
    // the grant. An external issuer uses a documented short transit margin;
    // media authorization always keeps the original session expiry on resume.
    private Dictionary<string,object?> Approval(Session s,string participant,bool resumed) {
        var message=new Dictionary<string,object?>{["type"]="approved",["sessionId"]=s.Id,["nonce"]=s.Nonce,["hostId"]=s.Host,["viewerId"]=s.Viewer,["permission"]=s.Permission,["chatAllowed"]=s.ChatAllowed,["expires"]=s.Expires,["validForMs"]=Math.Max(0,(long)(s.Expires-Now).TotalMilliseconds),["renewable"]=s.Renewable,["leaseGeneration"]=s.LeaseGeneration,["controlHandoff"]=s.ControlHandoff,["controlToken"]=s.ControlToken,["controlEpoch"]=s.ControlEpoch};
        // Negotiated channels cannot discover an older peer's application support.
        // Only two authenticated current endpoints advertising v1 can use chat.
        message["chatAllowed"]=s.ChatAllowed && s.HostPeer!.ChatProtocol==1 && s.ViewerPeer!.ChatProtocol==1;
        message["concurrentControl"]=s.ConcurrentControl;
        if(s.ChatAllowed && s.HostPeer!.ChatProtocol==1 && s.ViewerPeer!.ChatProtocol==1 && s.HostPeer.ViewerRoomVersion>0 && s.HostPeer.ViewerRoomVersion==s.ViewerPeer.ViewerRoomVersion)message["viewerRoomProtocol"]=s.HostPeer.ViewerRoomVersion;
        if(!s.ControlHandoff && s.HostSlot is not null && s.Permission=="view-control" && s.HostPeer!.RoleInviteSupported && s.ViewerPeer!.RoleInviteSupported)
            message["roleInviteProtocol"]=s.HostPeer.RoleReverseSupported && s.ViewerPeer.RoleReverseSupported &&
                DesktopDirectory.ProductHost(s.Host) && DesktopDirectory.ProductPeer(s.Viewer) && ReverseCredentialsLive(s)?2:1;
        if(message.GetValueOrDefault("roleInviteProtocol") is 2 && s.HostPeer!.HostInviteSupported && s.ViewerPeer!.HostInviteSupported)message["hostRoleInvite"]=true;
        if(resumed)message["resumed"]=true;
        if(settings.Ice is { } ice) {
            var servers=new List<object>(ice.StunUrls.Length+ice.TurnUrls.Length);
            foreach(var url in ice.StunUrls)servers.Add(new{url});
            if(ice.TurnUrls.Length>0) {
                var issued=TurnCredentials.Issue(ice,participant+"."+s.Id[..16],s.Expires);
                foreach(var url in ice.TurnUrls)servers.Add(new{url,username=issued.Username,password=issued.Password});
            }
            message["iceServers"]=servers;
        }
        return message;
    }
    public bool HostOnline(string deviceId) {lock(mutex){return HostConnection(deviceId+"_h") is not null;}}
    public int PeerCount {get{lock(mutex)return connections.Values.Sum(list=>list.Count);}}
    public int SessionCount {get{lock(mutex)return sessions.Count;}}
    private void Suspend(Session s,string suspendCause) {
        if(s.RoleReleaseId is not null){End(s,"role-change-interrupted");return;}
        if(s.SuspendedUntil is not null)return;
        // Challenges belong to the interrupted sockets and nonce. Leaving their
        // deadline armed would suspend the replacement stream on the next tick.
        // Keep RenewalPending and its fresh-connection checks intact.
        s.Proofs=null;
        if(suspendCause!="relay-rotation")s.PreparedRelay=null;
        PauseControlSession(s);
        s.RoleInviteId=null;
        var recoveryDeadline=Now.AddSeconds(90);
        s.SuspendedUntil=s.Expires<recoveryDeadline?s.Expires:recoveryDeadline;
        s.ResumeReady.Clear();
        foreach(var peer in new[]{s.HostPeer,s.ViewerPeer})if(peer is not null) {
            try{peer.Send(new{type="suspended",sessionId=s.Id,nonce=s.Nonce,suspendCause});}catch(ProtocolException){peer.Close();}
        }
    }
    public void Disconnect(Peer peer,bool allowResume=false) {lock(mutex){
        if(!connections.TryGetValue(peer.Id,out var list) || !list.Remove(peer))return;
        if(list.Count==0)connections.Remove(peer.Id);
        foreach(var pairing in sessions.Values.Where(s=>s.ReversePairing?.Host==peer || s.ReversePairing?.Viewer==peer).ToArray())
            End(pairing,"role-change-interrupted");
        foreach(var s in sessions.Values.Where(s=>s.HostPeer==peer || s.ViewerPeer==peer).ToArray()) {
            if(s.HostPeer==peer)s.HostPeer=null;else s.ViewerPeer=null;
            s.ResumeReady.Remove(peer.Id);
            if(allowResume && s.Approved && s.Expires>Now)Suspend(s,peer.Role=="host"?"host-signal-lost":"viewer-signal-lost");else End(s,"signaling-disconnected");
        }
        peer.Close();
    }}
    private Peer[] AllConnections()=>connections.Values.SelectMany(list=>list).ToArray();
    public void Expire() {lock(mutex){foreach(var peer in AllConnections().Where(p=>DesktopDirectory.ProductPeer(p.Id) && desktop?.Credential(p.Id) is null))Disconnect(peer);foreach(var s in sessions.Values.Where(s=>s.Expires<=Now || s.SuspendedUntil<=Now).ToArray())End(s,s.Expires<=Now?"expired":"reconnect-timeout");
        foreach(var s in sessions.Values.Where(s=>s.RoleReleaseId!=null && s.RoleInviteExpires<=Now).ToArray())End(s,"role-cleanup-timeout");
        foreach(var s in sessions.Values.Where(s=>s.Proofs?.Deadline<=Now).ToArray()){
            s.RenewalPending=true;s.RenewalOldHost=s.HostPeer;s.RenewalOldViewer=s.ViewerPeer;
            Suspend(s,"renewal-proof-timeout");
        }
        TickControl();foreach(var peer in AllConnections()){try{peer.Send(new{type="heartbeat"});}catch(ProtocolException){peer.Close();}}
    }}
    public void Close() {lock(mutex){foreach(var p in AllConnections())p.Close();connections.Clear();sessions.Clear();controlHosts.Clear();}}
    public void RevokeDevice(string deviceId) {lock(mutex){foreach(var session in sessions.Values.Where(s=>s.Host==deviceId+"_h" || s.Viewer==deviceId+"_v").ToArray())End(session,"credentials-rotated");foreach(var id in new[]{deviceId+"_h",deviceId+"_v"})if(connections.TryGetValue(id,out var list))foreach(var peer in list.ToArray())Disconnect(peer);}}
    [GeneratedRegex(@"a=fingerprint:sha-256 ([0-9a-fA-F]{2}(?::[0-9a-fA-F]{2}){31})(?:\r?\n|$)")]
    private static partial Regex Fingerprint();
}
