using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text.Json;
namespace ThreeTView.Signaling;

public sealed record CloudflareTurnSettings(string KeyId,string ApiTokenFile,bool RelayOnly=false,int RenewableCredentialSeconds=0,bool EnableTlsFallback=false){
    internal const int MaximumCredentialSeconds=21600;
}
public sealed record ExternalIceGrant(object[] Servers,DateTimeOffset ValidUntil){
    // Never merge into legacy iceServers. Credentials belong to one participant.
    [System.Text.Json.Serialization.JsonIgnore]
    public object[] TlsServers {get;init;}=[];
}
public interface IExternalIceIssuer {
    Task<ExternalIceGrant> IssueAsync(DateTimeOffset credentialDeadline,CancellationToken cancellation);
}
public enum TurnFailure { InvalidGrant, ProviderUnavailable, RateLimited, ProviderDenied, Timeout, Transport }
public sealed class TurnIssuanceException(TurnFailure reason=TurnFailure.InvalidGrant,TimeSpan? retryAfter=null):Exception("TURN credential issuance unavailable") {
    public TurnFailure Reason {get;}=reason;
    public TimeSpan RetryAfter {get;}=retryAfter??TimeSpan.Zero;
    public bool Transient=>Reason is TurnFailure.ProviderUnavailable or TurnFailure.RateLimited or TurnFailure.Timeout or TurnFailure.Transport;
}

// No third-party SDK. The long-term TURN key is server-only; neither response
// bodies nor Authorization headers are included in exceptions or application logs.
public sealed class CloudflareTurnIssuer: IExternalIceIssuer,IDisposable {
    private readonly HttpClient http;
    private readonly bool ownsHttp,includeTls;
    private readonly string keyId,token;
    private readonly SemaphoreSlim slots=new(4,4);
    public CloudflareTurnIssuer(string keyId,string token,HttpClient? transport=null,bool includeTls=false) {
        this.includeTls=includeTls;
        if(keyId.Length!=32 || !keyId.All(Uri.IsHexDigit) || token.Length!=64 || !token.All(Uri.IsHexDigit))throw new InvalidOperationException("Invalid TURN key format (content omitted)");
        this.keyId=keyId;this.token=token;ownsHttp=transport is null;
        if(transport is null){
            var handler=new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false,Credentials=null};
            handler.SslOptions.CertificateRevocationCheckMode=X509RevocationMode.Online;
            http=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
        }else http=transport;
    }
    public static string ReadProtectedToken(string path) {
        if(!Path.IsPathFullyQualified(path) || !File.Exists(path) || new FileInfo(path).LinkTarget is not null || new FileInfo(path).Length>1024)throw new InvalidOperationException("TURN token file rejected");
        if(OperatingSystem.IsWindows()) {
            var allowed=new[]{WindowsIdentity.GetCurrent().User!.Value,"S-1-5-18","S-1-5-32-544"};
            var rules=new FileInfo(path).GetAccessControl().GetAccessRules(true,true,typeof(SecurityIdentifier));
            foreach(FileSystemAccessRule rule in rules)if(rule.AccessControlType==AccessControlType.Allow && !allowed.Contains(rule.IdentityReference.Value))throw new InvalidOperationException("TURN token file permissions rejected");
        }else if((File.GetUnixFileMode(path)&(UnixFileMode.GroupRead|UnixFileMode.GroupWrite|UnixFileMode.GroupExecute|UnixFileMode.OtherRead|UnixFileMode.OtherWrite|UnixFileMode.OtherExecute))!=0)throw new InvalidOperationException("TURN token file permissions rejected");
        var token=File.ReadAllText(path).Trim();
        if(token.Length!=64 || !token.All(Uri.IsHexDigit))throw new InvalidOperationException("TURN token file format rejected");
        return token;
    }
    public async Task<ExternalIceGrant> IssueAsync(DateTimeOffset credentialDeadline,CancellationToken cancellation) {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var entered=false;
        try {
            await slots.WaitAsync(deadline.Token);entered=true;
            for(int attempt=0;;attempt++){
                var began=DateTimeOffset.UtcNow;
                var remaining=(credentialDeadline-began).TotalSeconds;
                if(remaining<=0 || remaining>CloudflareTurnSettings.MaximumCredentialSeconds+1)throw new TurnIssuanceException();
                // External relative TTL has no exact issuer timestamp. Fifteen seconds
                // covers bounded HTTP transit, without extending media authorization.
                int ttl=Math.Min(CloudflareTurnSettings.MaximumCredentialSeconds,(int)Math.Ceiling(remaining)+15);
                using var request=new HttpRequestMessage(HttpMethod.Post,"https://rtc.live.cloudflare.com/v1/turn/keys/"+keyId+"/credentials/generate-ice-servers");
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                request.Content=JsonContent.Create(new{ttl});
                using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
                if((int)response.StatusCode is 429 or 502 or 503 or 504){
                    var hint=response.Headers.RetryAfter;
                    var delay=hint?.Delta ?? (hint?.Date-DateTimeOffset.UtcNow) ?? TimeSpan.FromMilliseconds(250);
                    if(attempt>0 || delay>TimeSpan.FromSeconds(4))throw new TurnIssuanceException((int)response.StatusCode==429?TurnFailure.RateLimited:TurnFailure.ProviderUnavailable,delay);
                    response.Dispose();
                    await Task.Delay(delay>TimeSpan.Zero?delay:TimeSpan.Zero,deadline.Token);
                    continue;
                }
                if(!response.IsSuccessStatusCode)throw new TurnIssuanceException(TurnFailure.ProviderDenied);
                if(response.Content.Headers.ContentLength is >16384)throw new TurnIssuanceException();
                await using var stream=await response.Content.ReadAsStreamAsync(deadline.Token);
                using var bytes=new MemoryStream();var chunk=new byte[4096];int count;
                while((count=await stream.ReadAsync(chunk,deadline.Token))>0){if(bytes.Length+count>16384)throw new TurnIssuanceException();bytes.Write(chunk,0,count);}
                return Parse(bytes.ToArray(),began.AddSeconds(ttl));
            }
        }catch(Exception error) when(error is HttpRequestException or JsonException or InvalidOperationException or IOException or OperationCanceledException) {
            if(cancellation.IsCancellationRequested)throw new OperationCanceledException(cancellation);
            throw new TurnIssuanceException(error switch { OperationCanceledException=>TurnFailure.Timeout, HttpRequestException or IOException=>TurnFailure.Transport, _=>TurnFailure.InvalidGrant });
        }finally{if(entered)slots.Release();}
    }
    private ExternalIceGrant Parse(byte[] bytes,DateTimeOffset validUntil) {
        using var json=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=8});
        if(!json.RootElement.TryGetProperty("iceServers",out var entries)||entries.ValueKind!=JsonValueKind.Array||entries.GetArrayLength()>8)throw new TurnIssuanceException();
        var servers=new List<object>{new{url="stun:stun.cloudflare.com:3478"}};
        var urls=new HashSet<string>();
        var tls=new Dictionary<string,object>(StringComparer.Ordinal);
        foreach(var entry in entries.EnumerateArray()) {
            if(entry.ValueKind!=JsonValueKind.Object || !entry.TryGetProperty("urls",out var list)||list.ValueKind!=JsonValueKind.Array||list.GetArrayLength()>12)throw new TurnIssuanceException();
            foreach(var value in list.EnumerateArray()) {
                if(value.ValueKind!=JsonValueKind.String)throw new TurnIssuanceException();
                var url=value.GetString()!;
                bool secure=url is "turns:turn.cloudflare.com:443?transport=tcp" or "turns:turn.cloudflare.com:5349?transport=tcp";
                if(secure && !includeTls)continue;
                if(!secure && url is not ("turn:turn.cloudflare.com:3478?transport=udp" or "turn:turn.cloudflare.com:443?transport=udp"))continue;
                if(!entry.TryGetProperty("username",out var user)||user.ValueKind!=JsonValueKind.String||!entry.TryGetProperty("credential",out var password)||password.ValueKind!=JsonValueKind.String)throw new TurnIssuanceException();
                var u=user.GetString()!;var p=password.GetString()!;
                if(u.Length is <1 or >512||p.Length is <1 or >512||u.Any(char.IsControl)||p.Any(char.IsControl))throw new TurnIssuanceException();
                if(secure)tls.TryAdd(url,new{url,username=u,password=p});
                else if(urls.Add(url))servers.Add(new{url,username=u,password=p});
            }
        }
        if(urls.Count==0)throw new TurnIssuanceException();
        return new(servers.ToArray(),validUntil){
            TlsServers=tls.OrderBy(pair=>pair.Key,StringComparer.Ordinal).Select(pair=>pair.Value).ToArray()
        };
    }
    public void Dispose(){if(ownsHttp)http.Dispose();slots.Dispose();}
}
