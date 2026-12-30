using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ThreeTView.Endpoint;

// A signed endpoint document lets an operator rotate signaling pins and URLs
// without rebuilding every installed client. The document contains only public
// routing data; its ECDSA public key is shipped with the application.
public sealed record EndpointPayload(
    [property: JsonPropertyOrder(0)] string Url,
    [property: JsonPropertyOrder(1)] string[] Pins,
    [property: JsonPropertyOrder(2)] string Environment,
    [property: JsonPropertyOrder(3)] DateTimeOffset NotBefore,
    [property: JsonPropertyOrder(4)] DateTimeOffset NotAfter,
    [property: JsonPropertyOrder(5)] long Serial);

public sealed record SignedEndpoint(
    [property: JsonPropertyOrder(0)] string Payload,
    [property: JsonPropertyOrder(1)] string Signature);

public static class EndpointBootstrap {
    public static bool IsP256(ECDsa key) {
        if(key.KeySize!=256)return false;
        var curve=key.ExportParameters(false).Curve;
#if WIN7
        // Framework CNG may identify P-256 by its canonical name only.
        // The Win7 import path also checks the exact curve OID in the DER.
        if(curve.IsNamed && string.IsNullOrEmpty(curve.Oid.Value))
            return curve.Oid.FriendlyName is "nistP256" or "ECDSA_P256";
#endif
        return curve.Oid.Value=="1.2.840.10045.3.1.7";
    }
    public const int MaximumDocumentBytes=16384;
    public static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private static readonly byte[] Domain=Encoding.UTF8.GetBytes("NovaRemote.Endpoint.v1\n");
    public static string Sign(EndpointPayload payload,ECDsa key) {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(payload,Json);
#if NETCOREAPP3_1
        var signature=key.SignData(SigningBytes(bytes),HashAlgorithmName.SHA256);
#else
        var signature=key.SignData(SigningBytes(bytes),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
#endif
        return JsonSerializer.Serialize(new SignedEndpoint(Convert.ToBase64String(bytes),Convert.ToBase64String(signature)),Json);
    }
    public static bool TryVerify(string document,string publicKeyBase64,DateTimeOffset now,out EndpointPayload? payload,out string error) {
        payload=null;error="endpoint-rejected";
        try {
            if(document.Length>MaximumDocumentBytes)return false;
            var signed=JsonSerializer.Deserialize<SignedEndpoint>(document,Json);
            if(signed is null || signed.Payload.Length>MaximumDocumentBytes || signed.Signature.Length>128)return false;
            var bytes=Convert.FromBase64String(signed.Payload);
            var signature=Convert.FromBase64String(signed.Signature);
            if(bytes.Length is < 2 or > MaximumDocumentBytes || signature.Length!=64)return false;
            using var key=ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64),out _);
            if(!IsP256(key))return false;
#if NETCOREAPP3_1
            if(!key.VerifyData(SigningBytes(bytes),signature,HashAlgorithmName.SHA256))return false;
#else
            if(!key.VerifyData(SigningBytes(bytes),signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation))return false;
#endif
            var value=JsonSerializer.Deserialize<EndpointPayload>(bytes,Json);
            if(value is null || !TryValidate(value,now,out error))return false;
            payload=value;error="";return true;
        }catch(Exception e) when(e is CryptographicException or FormatException or JsonException or ArgumentException) {
            return false;
        }
    }
    public static bool TryValidate(EndpointPayload payload,DateTimeOffset now,out string error) {
        error="endpoint-invalid";
        if(payload.Url.Length>2048 || payload.Pins is null || payload.Pins.Length is < 1 or > 4)return false;
        if(!Uri.TryCreate(payload.Url,UriKind.Absolute,out var uri) || uri.Scheme!="wss" || uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0 || uri.AbsolutePath!="/ws" || uri.IsLoopback || string.IsNullOrEmpty(uri.Host))return false;
        if(payload.Environment is not ("staging" or "production"))return false;
        foreach(var pin in payload.Pins)if(pin.Length!=64 || !pin.All(Uri.IsHexDigit))return false;
        if(payload.Pins.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=payload.Pins.Length)return false;
        if(payload.Serial<1)return false;
        if(payload.NotAfter<now || payload.NotBefore>now.AddMinutes(5))return false;
        if(payload.NotAfter-payload.NotBefore>TimeSpan.FromDays(400))return false;
        error="";return true;
    }
    private static byte[] SigningBytes(byte[] payload) {
        var bytes=new byte[Domain.Length+payload.Length];
        Domain.CopyTo(bytes,0);payload.CopyTo(bytes,Domain.Length);
        return bytes;
    }
}
