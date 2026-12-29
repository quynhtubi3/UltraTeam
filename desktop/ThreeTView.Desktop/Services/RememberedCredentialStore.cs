using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
namespace ThreeTView.Desktop.Services;
// Explicit preview54 user request: remember successful credentials across app
// restarts. Separate from diagnostics/history metadata; CurrentUser DPAPI only.
public sealed class RememberedCredentialStore(LocalStore store) {
    private const string FileName="remembered-partners.dpapi";
    private static readonly byte[] Domain="3TView.RememberedPartners.v1"u8.ToArray();
    private sealed class Entry {public string Id{get;set;}="";public string Password{get;set;}="";}
    private static bool Valid(Entry e)=>e.Id is not null&&e.Password is not null&&EnrollmentClient.NumericId(e.Id)&&EnrollmentClient.NumericPassword(e.Password);
    private List<Entry> Load(){
        byte[]? bytes=null;
        try{
            var path=Path.Combine(store.Root,FileName);if(!File.Exists(path)||new FileInfo(path).Length>16384)return [];
            bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),Domain,DataProtectionScope.CurrentUser);
            return (JsonSerializer.Deserialize<List<Entry>>(bytes)??[]).Where(e=>e is not null&&Valid(e)).DistinctBy(e=>e.Id).Take(10).ToList();
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or CryptographicException){return [];}
        finally{if(bytes is not null)CryptographicOperations.ZeroMemory(bytes);}
    }
    public bool TryGet(string id,out string password){var entry=Load().FirstOrDefault(e=>e.Id==id);password=entry?.Password??"";return entry is not null;}
    public void Remember(string id,string password,IReadOnlyCollection<string> retainedIds){
        var entry=new Entry{Id=id,Password=password};if(!Valid(entry))return;
        Save(Load().Where(e=>e.Id!=id&&retainedIds.Contains(e.Id)).Prepend(entry).Take(10));
    }
    public void Clear()=>Save([]);
    private void Save(IEnumerable<Entry> entries){var bytes=JsonSerializer.SerializeToUtf8Bytes(entries);try{store.Write(FileName,ProtectedData.Protect(bytes,Domain,DataProtectionScope.CurrentUser));}finally{CryptographicOperations.ZeroMemory(bytes);}}
}
