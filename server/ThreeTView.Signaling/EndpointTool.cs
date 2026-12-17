using System.Security.Cryptography;
using System.Text.Json;
using ThreeTView.Endpoint;

namespace ThreeTView.Signaling;
// Offline operator tooling. The signing key is read from an explicit path and is
// never copied into the application package or the repository.
public static class EndpointTool {
    public static void GenerateKey(string privatePath,string publicPath) {
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        WritePrivate(privatePath,key.ExportPkcs8PrivateKeyPem());
        File.WriteAllText(publicPath,Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        Console.WriteLine("Endpoint signing key generated. Publish only the public key file; keep the private key offline.");
    }
    public static void Sign(string payloadPath,string privatePath,string outputPath) {
        var payload=JsonSerializer.Deserialize<EndpointPayload>(File.ReadAllText(payloadPath),EndpointBootstrap.Json) ?? throw new InvalidOperationException("Endpoint payload is empty");
        if(!EndpointBootstrap.TryValidate(payload,DateTimeOffset.UtcNow,out var invalid))throw new InvalidOperationException("Endpoint payload rejected: "+invalid);
        using var key=ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(privatePath));
        var publicKey=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var document=EndpointBootstrap.Sign(payload,key);
        if(!EndpointBootstrap.TryVerify(document,publicKey,DateTimeOffset.UtcNow,out _,out var error))throw new InvalidOperationException("Signed endpoint failed verification: "+error);
        File.WriteAllText(outputPath,document);
        Console.WriteLine("Signed endpoint document written. Public key (safe to embed): "+publicKey);
    }
    // Verifies a signed document against the operator's public key and prints the
    // verified payload as JSON on stdout. Never accepts a private key.
    public static bool Verify(string documentPath,string publicKeyPath) {
        if(!TryReadPublicKey(publicKeyPath,out var publicKey,out var keyError))return Fail(keyError);
        if(!TryReadDocument(documentPath,out var document,out var readError))return Fail(readError);
        if(!EndpointBootstrap.TryVerify(document,publicKey,DateTimeOffset.UtcNow,out var payload,out var error) || payload is null)return Fail("Endpoint document rejected: "+error);
        Console.WriteLine(JsonSerializer.Serialize(payload,EndpointBootstrap.Json));
        return true;
    }
    // Verifies a release's embedded trust anchor against the document it expects
    // to serve. The embedded file contains only the WSS URL, initial pins and the
    // endpoint signing public key.
    public static bool VerifyEmbedded(string embeddedPath,string documentPath) {
        EmbeddedDocument? embedded;
        try { embedded=JsonSerializer.Deserialize<EmbeddedDocument>(File.ReadAllText(embeddedPath),EndpointBootstrap.Json); }
        catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException) { return Fail("Cannot read embedded endpoint file: "+e.Message); }
        if(embedded is null)return Fail("Embedded endpoint file is empty");
        if(!TryValidateEmbedded(embedded,out var shapeError))return Fail(shapeError);
        if(!TryReadDocument(documentPath,out var document,out var readError))return Fail(readError);
        if(!EndpointBootstrap.TryVerify(document,embedded.SigningPublicKey,DateTimeOffset.UtcNow,out var payload,out var error) || payload is null)return Fail("Signed document does not verify with the embedded public key: "+error);
        if(payload.Environment!=embedded.Environment)return Fail($"Embedded environment '{embedded.Environment}' does not match document environment '{payload.Environment}'");
        var shared=payload.Pins.Intersect(embedded.Pins,StringComparer.OrdinalIgnoreCase).Count();
        if(shared==0)return Fail("Embedded pins and signed document pins do not overlap; clients without a cached document could not verify the rotation");
        Console.WriteLine(JsonSerializer.Serialize(payload,EndpointBootstrap.Json));
        Console.WriteLine($"Embedded endpoint verified (environment={embedded.Environment}, shared pins={shared}).");
        return true;
    }
    internal static bool TryValidateEmbedded(EmbeddedDocument embedded,out string error) {
        error="embedded-endpoint-invalid";
        if(embedded.Environment is not ("staging" or "production"))return false;
        if(!TryValidateWssUrl(embedded.Url))return false;
        if(embedded.Pins is null || embedded.Pins.Length is < 1 or > 4)return false;
        if(embedded.Pins.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=embedded.Pins.Length)return false;
        if(!embedded.Pins.All(pin=>pin.Length==64 && pin.All(Uri.IsHexDigit)))return false;
        if(string.IsNullOrWhiteSpace(embedded.SigningPublicKey))return false;
        try {
            using var key=ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(embedded.SigningPublicKey),out _);
            if(key.KeySize!=256 || key.ExportParameters(false).Curve.Oid.Value!="1.2.840.10045.3.1.7")return false;
        }catch(Exception e) when(e is CryptographicException or FormatException) { return false; }
        error="";return true;
    }
    private static bool TryValidateWssUrl(string url) {
        if(string.IsNullOrEmpty(url) || url.Length>2048)return false;
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri))return false;
        return uri.Scheme=="wss" && uri.UserInfo.Length==0 && uri.Query.Length==0 && uri.Fragment.Length==0 && uri.AbsolutePath=="/ws" && uri.IsLoopback==false && !string.IsNullOrEmpty(uri.Host);
    }
    private static bool TryReadPublicKey(string path,out string publicKey,out string error) {
        publicKey="";error="";
        string text;
        try { text=File.ReadAllText(path).Trim(); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { error="Cannot read public key file: "+e.Message;return false; }
        if(text.Contains("PRIVATE KEY",StringComparison.Ordinal)) { error="Refusing to read a private key; pass the public key produced by --generate-endpoint-key.";return false; }
        try {
            if(text.Contains("BEGIN PUBLIC KEY",StringComparison.Ordinal)) {
                using var pem=ECDsa.Create();
                pem.ImportFromPem(text);
                publicKey=Convert.ToBase64String(pem.ExportSubjectPublicKeyInfo());
            } else {
                publicKey=text;
                using var key=ECDsa.Create();
                key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey),out _);
            }
        }catch(Exception e) when(e is CryptographicException or FormatException or ArgumentException) { error="Public key is not a valid P-256 SubjectPublicKeyInfo: "+e.Message;return false; }
        return true;
    }
    private static bool TryReadDocument(string path,out string document,out string error) {
        error="";
        try { document=File.ReadAllText(path); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { document="";error="Cannot read signed endpoint document: "+e.Message;return false; }
        if(document.Length is < 2 or > EndpointBootstrap.MaximumDocumentBytes) { error="Signed endpoint document has an invalid size";return false; }
        return true;
    }
    private static bool Fail(string message) {
        Console.Error.WriteLine(message);
        return false;
    }
    private static void WritePrivate(string path,string pem) {
        File.WriteAllText(path,pem);
        if(!OperatingSystem.IsWindows())File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite);
    }
    public sealed record EmbeddedDocument(string Environment,string Url,string[] Pins,string SigningPublicKey);
}
