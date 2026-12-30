using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
namespace ThreeTView.Desktop.Services;
public sealed class LocalStore {
    public string Root {get;}
    public LocalStore(string root){Root=Path.GetFullPath(root);Directory.CreateDirectory(Root);var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));new DirectoryInfo(Root).SetAccessControl(acl);}
    public void Write(string name,byte[] bytes){if(Path.GetFileName(name)!=name || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new InvalidDataException("Invalid local store name");var path=Path.Combine(Root,name);var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(temporary,bytes);File.Move(temporary,path,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}}
}
public sealed class DeviceIdentity:IDisposable {
    private readonly ECDsa key;
    public string DeviceId {get;}
    public string PublicKey=>Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    public DeviceIdentity(LocalStore store){
        byte[]? plain=null;var path=Path.Combine(store.Root,"identity.dpapi");
        key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try{
            if(File.Exists(path)){if(new FileInfo(path).Length>16384)throw new InvalidDataException("Identity file too large");plain=ProtectedData.Unprotect(File.ReadAllBytes(path),"NovaRemote.identity.v1"u8.ToArray(),DataProtectionScope.CurrentUser);key.ImportPkcs8PrivateKey(plain,out int consumed);if(consumed!=plain.Length || !ThreeTView.Endpoint.EndpointBootstrap.IsP256(key))throw new CryptographicException("Identity rejected");}
            else{plain=key.ExportPkcs8PrivateKey();store.Write("identity.dpapi",ProtectedData.Protect(plain,"NovaRemote.identity.v1"u8.ToArray(),DataProtectionScope.CurrentUser));}
            DeviceId=Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()))[..24];
        }catch{key.Dispose();throw;}finally{if(plain is not null)CryptographicOperations.ZeroMemory(plain);}
    }
    public string Sign(string challengeId,string challenge){var bytes=Convert.FromBase64String(challenge);var fields=System.Text.Encoding.UTF8.GetString(bytes).Split('\0');if(fields.Length!=4 || fields[0]!="NovaRemote.Desktop.Enroll.v1" || fields[1]!=challengeId || challengeId.Length!=32 || !challengeId.All(Uri.IsHexDigit) || fields[3]!=DeviceId || Convert.FromBase64String(fields[2]).Length!=32)throw new InvalidDataException("Enrollment challenge domain rejected");
#if NETCOREAPP3_1
        // The 3.1 ECDsa overload already returns fixed-width IEEE P1363.
        var signature=key.SignData(bytes,HashAlgorithmName.SHA256);
        if(signature.Length!=64)throw new CryptographicException();
        return Convert.ToBase64String(signature);
#else
        return Convert.ToBase64String(key.SignData(bytes,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
#endif
    }
    public void Dispose()=>key.Dispose();
}
public sealed record HistoryEntry(DateTimeOffset Time,string PeerTag,string Role,string Result){public string RoleLabel=>Role=="host"?"Chia sẻ":"Xem từ xa";}
public sealed class HistoryStore(LocalStore store) {
    public IReadOnlyList<HistoryEntry> Load(){try{return JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(Path.Combine(store.Root,"history.json")))?.TakeLast(100).Reverse().ToArray()??[];}catch(Exception e) when(e is IOException or JsonException){return [];}}
    public void Add(string peer,string role,string result){var rows=Load().Reverse().ToList();rows.Add(new(DateTimeOffset.UtcNow,Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(peer)))[..8],role,result));store.Write("history.json",JsonSerializer.SerializeToUtf8Bytes(rows.TakeLast(100)));}
}
