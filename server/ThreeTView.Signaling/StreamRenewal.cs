using System.Security.Cryptography;
using System.Text.Json;

namespace ThreeTView.Signaling;

// Independent, single-use challenges for fresh pinned TLS connections. The
// existing DTLS transport nonce stays bound to its original media channels.
public sealed class RenewalProofs(Peer host, Peer viewer, DateTimeOffset deadline)
{
    public Peer Host { get; } = host;
    public Peer Viewer { get; } = viewer;
    public DateTimeOffset Deadline { get; } = deadline;
    private string? hostKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private string? viewerKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public object Challenge(Session s, bool isHost) => new {
        type="lease-challenge", sessionId=s.Id, nonce=s.Nonce,
        leaseGeneration=s.LeaseGeneration, challenge=isHost ? hostKey : viewerKey
    };

    public bool Consume(string id, string key)
    {
        if (id == Host.Id && key == hostKey) hostKey = null;
        else if (id == Viewer.Id && key == viewerKey) viewerKey = null;
        else throw new ProtocolException("Renewal proof rejected");
        return hostKey is null && viewerKey is null;
    }
}

public sealed partial class SessionHub
{
    public void ProveRenewal(JsonElement message)
    {
        var (id, credential) = AuthenticateDevice(message);
        var sessionId = Json.Text(message,"sessionId",64);
        var key = Json.Text(message,"challenge",64);
        lock (mutex)
        {
            var now = Now;
            if (Json.Text(message,"type",32)!="lease-proof" ||
                !sessions.TryGetValue(sessionId,out var s) || s.Proofs is not {} proof ||
                !s.Approved || !s.Renewable || !RenewalAvailable(s) || s.RenewalPending ||
                s.SuspendedUntil != null || s.RoleReleaseId != null || s.IcePending ||
                s.Expires <= now || proof.Deadline <= now || s.LeaseGeneration == long.MaxValue ||
                s.HostPeer != proof.Host || s.ViewerPeer != proof.Viewer ||
                credential.Role != (id==s.Host ? "host" : "viewer") ||
                s.Nonce != Json.Text(message,"nonce",64) ||
                !message.GetProperty("leaseGeneration").TryGetInt64(out var generation) ||
                generation != s.LeaseGeneration)
                throw new ProtocolException("Inactive renewal challenge");

            if (!proof.Consume(id,key)) return;
            s.Proofs = null;
            ++s.LeaseGeneration;
            s.Expires = now.AddSeconds(settings.SessionSeconds);
            var notice = new {type="lease-advanced", sessionId=s.Id, nonce=s.Nonce,
                              leaseGeneration=s.LeaseGeneration};
            // Only the original authenticated sockets receive the grant notice.
            // Each separately requests a fresh, conservatively timed confirmation.
            foreach (var peer in new[]{proof.Host,proof.Viewer}) {
                try { peer.Send(notice); }
                catch (ProtocolException) { peer.Close(); }
            }
        }
    }
}
