using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ThreeTView.Signaling;
// Startup validation fails closed: an operator typo must never silently disable
// TLS, proxy trust, desktop enrollment separation or TURN transport restrictions.
public static class ServerConfiguration {
    internal const int MaximumSessionSeconds = 5 * 60 * 60;
    // Public binding is independent of LAN provisioning. Never relax RFC1918
    // validation or turn a typo into a wildcard listener.
    public static IPAddress ListenerAddress(ServerSettings settings) {
        if(!settings.AllowPublicListener) {
            try{return LanAddress.Binding(settings.ListenAddress);}
            catch(ArgumentException){throw new InvalidOperationException("Direct public binding requires explicit AllowPublicListener");}
        }
        if(settings.BehindProxy)throw new InvalidOperationException("Public listener cannot be combined with BehindProxy");
        if(!IPAddress.TryParse(settings.ListenAddress,out var address) || address.AddressFamily!=AddressFamily.InterNetwork || address.ToString()!=settings.ListenAddress)
            throw new InvalidOperationException("Explicit unicast IPv4 required for public listener");
        var bytes=address.GetAddressBytes();
        if(bytes[0]==0 || bytes[0]==127 || bytes[0]>=224 || bytes[0]==169 && bytes[1]==254)
            throw new InvalidOperationException("Wildcard, loopback, link-local, multicast and reserved listeners are forbidden");
        return address;
    }
    public static void Validate(ServerSettings settings) {
        if(settings.AllowPublicListener && settings.BehindProxy)throw new InvalidOperationException("Public listener cannot be combined with BehindProxy");
        if(settings.AllowPublicListener && (!settings.EnableDesktopEnrollment || settings.AllowLegacyCredentials || string.IsNullOrWhiteSpace(settings.StateDirectory)))
            throw new InvalidOperationException("Public listener requires desktop enrollment, persistent state and disabled legacy credentials");
        if(!settings.BehindProxy)ListenerAddress(settings);
        if(settings.Port is < 1024 or > 65535)throw new InvalidOperationException("Port must be 1024..65535");
        if(settings.BehindProxy) {
            if(settings.TrustedProxies is not {Length:>0})throw new InvalidOperationException("BehindProxy requires explicit TrustedProxies; forwarded headers are never trusted implicitly");
            if(settings.ListenAddress is not ("127.0.0.1" or "::1"))throw new InvalidOperationException("A proxied service must bind loopback only");
        } else if(string.IsNullOrWhiteSpace(settings.CertificateFile) || string.IsNullOrWhiteSpace(settings.CertificatePassword)) {
            throw new InvalidOperationException("A direct TLS listener requires CertificateFile and CertificatePassword");
        }
        if(settings.SessionSeconds is < 1 or > MaximumSessionSeconds || settings.PendingSeconds is < 5 or > 120)throw new InvalidOperationException("Session/pending lifetime out of range");
        if(settings.RenewableSessions && (!settings.EnableDesktopEnrollment || settings.AllowLegacyCredentials || string.IsNullOrWhiteSpace(settings.StateDirectory)))throw new InvalidOperationException("Renewable sessions require product enrollment and persistent state");
        if(settings.RenewableSessions && settings.SessionSeconds<60)throw new InvalidOperationException("Renewable leases must be 60..18000 seconds");
        if(settings.LiveControlHandoff && (!settings.EnableDesktopEnrollment || settings.AllowLegacyCredentials || string.IsNullOrWhiteSpace(settings.StateDirectory) || settings.MaxViewersPerHost>4 || settings.RenewableSessions))throw new InvalidOperationException("Live control handoff requires persistent product enrollment, at most four viewers and finite sessions");
        if(settings.ConcurrentControl && (!settings.EnableDesktopEnrollment || settings.AllowLegacyCredentials || string.IsNullOrWhiteSpace(settings.StateDirectory) || settings.LiveControlHandoff || settings.MaxViewersPerHost>4))throw new InvalidOperationException("Concurrent control requires persistent product enrollment, at most four viewers and no live control handoff");
        if(settings.PasswordAccess && (!settings.EnableDesktopEnrollment || settings.AllowLegacyCredentials || string.IsNullOrWhiteSpace(settings.StateDirectory)))throw new InvalidOperationException("Password access requires persistent product enrollment and no legacy credentials");
        if(settings.MaxSessionsPerViewer is < 1 or > SessionHub.ViewerConnectionCeiling || settings.MaxViewersPerHost is < 1 or > SessionHub.HostViewerCeiling)throw new InvalidOperationException("Multi-session limits out of range");
        if(settings.EnableDesktopEnrollment && settings.AllowLegacyCredentials)throw new InvalidOperationException("Desktop enrollment requires AllowLegacyCredentials=false; development tokens must not authorize product devices");
        if(settings.StateDirectory is {Length:>0} state && !Path.IsPathFullyQualified(state))throw new InvalidOperationException("StateDirectory must be an absolute path");
        if(settings.SignedEndpointFile is {Length:>0} endpoint && !Path.IsPathFullyQualified(endpoint))throw new InvalidOperationException("SignedEndpointFile must be an absolute path");
        if(settings.CloudflareTurn is { } cloudflare) {
            if(cloudflare.RenewableCredentialSeconds!=0 && (!settings.RenewableSessions ||
               cloudflare.RenewableCredentialSeconds<settings.SessionSeconds+60 ||
               cloudflare.RenewableCredentialSeconds>CloudflareTurnSettings.MaximumCredentialSeconds))
                throw new InvalidOperationException("Renewable TURN credential must cover the session plus 60 seconds and be at most 21600 seconds");
            if(settings.Ice is not null)throw new InvalidOperationException("Choose coturn/STUN ICE or Cloudflare TURN, not both");
            if(cloudflare.KeyId is null || cloudflare.KeyId.Length!=32 || !cloudflare.KeyId.All(Uri.IsHexDigit))throw new InvalidOperationException("Cloudflare TURN key ID must be 32 hex characters");
            if(string.IsNullOrEmpty(cloudflare.ApiTokenFile)||!Path.IsPathFullyQualified(cloudflare.ApiTokenFile))throw new InvalidOperationException("Cloudflare TURN requires an absolute protected token-file path");
        }
        if(settings.Ice is not { } ice)return;
        if(ice.StunUrls is null || ice.TurnUrls is null || ice.TurnUrls.Length>2 || ice.StunUrls.Length>1 || ice.StunUrls.Length+ice.TurnUrls.Length==0)throw new InvalidOperationException("ICE requires at most one STUN and two TURN URLs, with at least one endpoint");
        foreach(var url in ice.StunUrls)ValidateIceUrl(url,"stun");
        foreach(var url in ice.TurnUrls)ValidateIceUrl(url,"turn");
        // Explicit direct-only deployment: no fabricated TURN secret or relay
        // credentials. A configured TURN URL always follows full validation below.
        if(ice.TurnUrls.Length==0) {
            if(!string.IsNullOrEmpty(ice.TurnSecret))throw new InvalidOperationException("STUN-only mode must not contain a TURN secret");
            return;
        }
        if(Encoding.UTF8.GetByteCount(ice.TurnSecret) < 32 || ice.TurnSecret.Trim().Length<32)throw new InvalidOperationException("TURN shared secret must be at least 32 bytes");
        if(ice.TurnRealm.Length is < 1 or > 64 || ice.TurnRealm.Any(char.IsControl))throw new InvalidOperationException("TURN realm is invalid");
        if(ice.CredentialSeconds is < 60 or > MaximumSessionSeconds)throw new InvalidOperationException("TURN credential lifetime must be 60..18000 seconds");
        // A libjuice TURN allocation refreshes with the credentials it received at
        // allocation time; it cannot re-authenticate mid-session. Credentials that
        // expire before the authorized session would kill relayed media while the
        // session is still valid, so fail closed instead of accepting that config.
        if(ice.CredentialSeconds < settings.SessionSeconds)throw new InvalidOperationException("TURN credentials must remain valid for the whole authorized session: credentialSeconds must be at least sessionSeconds");
    }
    public static void ValidateIceUrl(string url,string scheme) {
        // ICE servers use the opaque "stun:host:port" form. Normalize it before
        // parsing so host/port/query checks are identical for both spellings.
        if(string.IsNullOrEmpty(url) || url.Length>1024 || url.Any(char.IsWhiteSpace))throw new InvalidOperationException($"Invalid {scheme.ToUpperInvariant()} URL");
        var prefix=scheme+":";
        if(!url.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException($"Invalid {scheme.ToUpperInvariant()} URL");
        var rest=url[prefix.Length..];
        if(rest.StartsWith("//",StringComparison.Ordinal))rest=rest[2..];
        if(!Uri.TryCreate(scheme+"://"+rest,UriKind.Absolute,out var uri) || uri.Scheme!=scheme || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length!=0 || uri.Fragment.Length!=0 || uri.AbsolutePath!="/")throw new InvalidOperationException($"Invalid {scheme.ToUpperInvariant()} URL");
        if(scheme=="turn" && uri.Query is not ("" or "?transport=udp"))throw new InvalidOperationException("Only turn:...?transport=udp is supported; TCP/TLS TURN must not be silently downgraded");
        if(scheme=="stun" && uri.Query.Length!=0)throw new InvalidOperationException("STUN URL must not override UDP transport");
        if(uri.Port is 0 or >65535)throw new InvalidOperationException("ICE port must be 1..65535");
    }
}
