using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
namespace ThreeTView.Desktop.Services;

public sealed record PartnerEntry(string Id,string Name,DateTimeOffset LastConnected,string? DeviceId=null) {
    public string CredentialStatus=>"Mã đã nhớ có thể hết hiệu lực nếu máy đích tạo mã mới";
    public DateTimeOffset LocalTime=>LastConnected.ToLocalTime();
    public string DisplayId=>Id.Length==8?Id[..4]+" "+Id[4..]:"ID cũ";
    public string DisplayName=>string.IsNullOrWhiteSpace(Name)?"Máy đã kết nối":Name;
    public string RelativeTime {get{var age=DateTimeOffset.UtcNow-LastConnected;return age.TotalMinutes<1?UiLanguage.Text("Vừa xong"):age.TotalHours<1?UiLanguage.Count("{0} phút trước",(int)age.TotalMinutes):age.TotalDays<1?UiLanguage.Count("{0} giờ trước",(int)age.TotalHours):UiLanguage.Count("{0} ngày trước",(int)age.TotalDays);}}
}
// Partner IDs are encrypted at rest with the current Windows user's DPAPI.
// Temporary PINs are deliberately never accepted by this API.
public sealed class PartnerStore(LocalStore store) {
    private static readonly byte[] Domain="3TView.Partners.v1"u8.ToArray();
    public const int MaximumPartners=10;
    public IReadOnlyList<PartnerEntry> Load(){
        byte[]? plain=null;
        try{var file=new FileInfo(Path.Combine(store.Root,"partners.dpapi"));if(!file.Exists||file.Length>131072)return [];
            plain=ProtectedData.Unprotect(File.ReadAllBytes(file.FullName),Domain,DataProtectionScope.CurrentUser);
            return (JsonSerializer.Deserialize<List<PartnerEntry>>(plain)??[]).Where(e=>e is not null&&ValidId(e.Id)&&e.Name is {Length:<=100}).OrderByDescending(e=>e.LastConnected).DistinctBy(e=>e.Id).Take(MaximumPartners).ToArray();
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or CryptographicException){return [];}
        finally{if(plain is not null)CryptographicOperations.ZeroMemory(plain);}
    }
    public void Connected(string id,string? deviceId=null,string? name=null){if(!ValidId(id)||deviceId is not null&&!ValidId(deviceId))return;var previous=Load();
        // Reverse sessions identify the authenticated device, without necessarily providing its public alias.
        var existing=previous.FirstOrDefault(p=>p.DeviceId==(deviceId??id) && EnrollmentClient.NumericId(p.Id));
        if(!EnrollmentClient.NumericId(id) && existing is not null){deviceId=existing.DeviceId;id=existing.Id;}
        Save(previous.Where(p=>p.Id!=id && (deviceId is null || p.Id!=deviceId&&p.DeviceId!=deviceId)).Prepend(new(id,PeerDisplayName.Valid(name)?name!:previous.FirstOrDefault(p=>p.Id==id)?.Name??"",DateTimeOffset.UtcNow,deviceId)).Take(MaximumPartners));}
    public void UpdateName(string id,string name){if(PeerDisplayName.Valid(name))Save(Load().Select(p=>p.Id==id?p with{Name=name}:p));}
    public void Remove(string id)=>Save(Load().Where(p=>p.Id!=id));
    public void Clear()=>Save([]);
    private void Save(IEnumerable<PartnerEntry> rows){var plain=JsonSerializer.SerializeToUtf8Bytes(rows);try{store.Write("partners.dpapi",ProtectedData.Protect(plain,Domain,DataProtectionScope.CurrentUser));}finally{CryptographicOperations.ZeroMemory(plain);}}
    private static bool ValidId(string? id)=>id is not null&&(EnrollmentClient.NumericId(id)||id.Length==24&&id.All(Uri.IsHexDigit));
}
