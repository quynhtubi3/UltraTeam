using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using ThreeTView.Endpoint;
namespace ThreeTView.Desktop.Services;
// Build-time trust anchor. Only public routing data and the endpoint signing
// public key are embedded; no token, TURN secret or private key is shipped.
public sealed record EmbeddedEndpointDocument(string Environment,string Url,string[] Pins,string SigningPublicKey);
public sealed record EndpointResolution(ServiceProfile Profile,string Source);
public sealed record CachedEndpoint(string Document,DateTimeOffset FetchedAt);
internal sealed record VerifiedCache(EndpointPayload Payload,DateTimeOffset FetchedAt);
public static class EmbeddedEndpoint {
    public const string ResourceName="ThreeTView.Desktop.embedded-endpoint.json";
    public static string? Read(){using var stream=typeof(EmbeddedEndpoint).Assembly.GetManifestResourceStream(ResourceName);if(stream is null)return null;using var reader=new StreamReader(stream);return reader.ReadToEnd();}
}
public static class EndpointResolver {
    public static readonly TimeSpan CacheLifetime=TimeSpan.FromHours(24);
    // Resolution order: explicit operator profile, fresh signed cache, signed fetch
    // over standard public TLS, older signed cache, then build-time pins. The signed
    // document may rotate leaf pins and the WSS URL; its signature covers both.
    public static async Task<EndpointResolution?> ResolveAsync(LocalStore store,ServiceProfile? manual,string? embeddedJson,CancellationToken cancellation,HttpClient? transport=null) {
        if(manual is not null){manual.Validate();return new(manual,"manual");}
        if(Parse(embeddedJson) is not { } embedded)return null;
        var cached=ReadCache(store,embedded);
        if(cached is not null && DateTimeOffset.UtcNow-cached.FetchedAt<CacheLifetime)return new(BuildProfile(cached.Payload),"signed-cache");
        try {
            using var owned=transport is null?CreateClient():null;
            var document=await FetchAsync(transport??owned!,embedded,cancellation);
            if(EndpointBootstrap.TryVerify(document,embedded.SigningPublicKey,DateTimeOffset.UtcNow,out var payload,out _) && payload is not null && payload.Environment==embedded.Environment) {
                var bytes=JsonSerializer.SerializeToUtf8Bytes(new CachedEndpoint(document,DateTimeOffset.UtcNow),EnrollmentClient.Json);
                if(bytes.Length<=EndpointBootstrap.MaximumDocumentBytes)store.Write("endpoint-cache.json",bytes);
                return new(BuildProfile(payload),"signed-fetched");
            }
        }catch(Exception e) when(e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException) { }
        if(cached is not null)return new(BuildProfile(cached.Payload),"signed-cache");
        if(embedded.Pins.Length>0 && Uri.TryCreate(embedded.Url,UriKind.Absolute,out _))return new(new ServiceProfile(embedded.Url,embedded.Pins[0],null,false,embedded.Pins,embedded.Environment),"embedded");
        return null;
    }
    public static async Task<string> FetchAsync(HttpClient client,EmbeddedEndpointDocument embedded,CancellationToken cancellation) {
        var uri=new UriBuilder(embedded.Url){Scheme="https",Path="/desktop/endpoint",Query="",Fragment=""}.Uri;
        using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseContentRead,cancellation);
        if(!response.IsSuccessStatusCode)throw new HttpRequestException("Endpoint document unavailable");
        if(response.Content.Headers.ContentLength is > EndpointBootstrap.MaximumDocumentBytes)throw new InvalidDataException("Endpoint document too large");
        var bytes=await response.Content.ReadAsByteArrayAsync(cancellation);
        if(bytes.Length is < 2 or > EndpointBootstrap.MaximumDocumentBytes)throw new InvalidDataException("Endpoint document rejected");
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
    // Standard public TLS only: system trust, hostname and revocation. The pin set
    // applies to the signaling leaf, not to this bootstrap fetch.
    public static HttpClient CreateClient() {
#if WIN7
        var handler=Win7Platform.CreatePublicHandler();
#else
        var handler=new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,Credentials=null,UseProxy=false};
        handler.SslOptions.CertificateRevocationCheckMode=X509RevocationMode.Online;
#endif
        return new HttpClient(handler){Timeout=TimeSpan.FromSeconds(10)};
    }
    private static EmbeddedEndpointDocument? Parse(string? json) {
        if(string.IsNullOrWhiteSpace(json))return null;
        try {
            var value=JsonSerializer.Deserialize<EmbeddedEndpointDocument>(json!,EnrollmentClient.Json);
            if(value is null || value.Environment is not ("staging" or "production"))return null;
            if(value.Url.Length==0 || value.Pins.Length==0 || value.SigningPublicKey.Length==0)return null; // explicitly unconfigured build
            if(!Uri.TryCreate(value.Url,UriKind.Absolute,out var uri) || uri.Scheme!="wss" || uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0 || uri.AbsolutePath!="/ws" || uri.IsLoopback || string.IsNullOrEmpty(uri.Host))return null;
            if(!IsPinSet(value.Pins))return null;
            using var key=ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(value.SigningPublicKey),out _);
            if(!EndpointBootstrap.IsP256(key))return null;
            return value;
        }catch(Exception e) when(e is JsonException or FormatException or CryptographicException or ArgumentException) { return null; }
    }
    private static VerifiedCache? ReadCache(LocalStore store,EmbeddedEndpointDocument embedded) {
        try {
            var path=Path.Combine(store.Root,"endpoint-cache.json");
            if(!File.Exists(path) || new FileInfo(path).Length>EndpointBootstrap.MaximumDocumentBytes)return null;
            var entry=JsonSerializer.Deserialize<CachedEndpoint>(File.ReadAllText(path),EnrollmentClient.Json);
            if(entry is null || entry.Document.Length>EndpointBootstrap.MaximumDocumentBytes)return null;
            if(!EndpointBootstrap.TryVerify(entry.Document,embedded.SigningPublicKey,DateTimeOffset.UtcNow,out var payload,out _) || payload is null || payload.Environment!=embedded.Environment)return null;
            return new(payload,entry.FetchedAt);
        }catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
    private static ServiceProfile BuildProfile(EndpointPayload payload)=>new(payload.Url,payload.Pins[0],null,false,payload.Pins,payload.Environment);
    private static bool IsPinSet(string[] pins)=>pins.Length is >=1 and <=4 && pins.Distinct(StringComparer.OrdinalIgnoreCase).Count()==pins.Length && pins.All(pin=>pin.Length==64 && pin.All(Uri.IsHexDigit));
}
