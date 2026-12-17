using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ThreeTView.Signaling;
public sealed record DesktopChallengeRequest(string PublicKey);
public sealed record DesktopChallengeReply(string ChallengeId,string Challenge,string DeviceId);
public sealed record DesktopEnrollmentRequest(string ChallengeId,string Signature,bool ApplicationPassword=false);
public sealed record DesktopLeaseRequest(string DeviceId,string HostToken);
public sealed record DesktopLeaseReply(DateTimeOffset PasswordExpires,DateTimeOffset CredentialExpires);
public sealed record DesktopEnrollmentReply(string DeviceId,string TemporaryPassword,DateTimeOffset PasswordExpires,
    DateTimeOffset CredentialExpires,string HostDeviceId,string HostToken,string ViewerDeviceId,string ViewerToken,string? PublicId=null,bool ApplicationPassword=false);

// Opt-in product enrollment. No caller-selected IDs, reusable enrollment nonce,
// plaintext password storage, static test token or automatic approval. When a
// state path is configured, only hashes/PBKDF2 digests and expiry metadata are
// persisted so device credentials survive a normal service restart.
public sealed class DesktopDirectory {
    private const int StateVersion=1,MaxDevices=1024,MaxAliases=16384,StateLimit=4*1024*1024;
    private readonly object gate=new();
    private readonly TimeProvider clock;
    private readonly TimeSpan passwordLifetime;
    private readonly string? stateFile;
    private sealed record Challenge(byte[] PublicKey,byte[] Payload,string DeviceId,DateTimeOffset Expires);
    private sealed class Device(string id,byte[] salt,byte[] digest,DeviceCredential host,DeviceCredential viewer,DateTimeOffset passwordExpires,DateTimeOffset expires) {
        public string Id=id;public byte[] Salt=salt,Digest=digest;
        public DeviceCredential Host=host,Viewer=viewer;public DateTimeOffset PasswordExpires=passwordExpires,Expires=expires;
        public DateTimeOffset AttemptsSince;public int FailedAttempts;
        public int PasswordLength=4;
        public bool ApplicationPassword;
    }
    private sealed record StoredDevice(string Id,string Salt,string Digest,string HostId,string HostTokenSha256,string ViewerId,string ViewerTokenSha256,DateTimeOffset PasswordExpires,DateTimeOffset Expires,DateTimeOffset AttemptsSince,int FailedAttempts,int PasswordLength=12,bool ApplicationPassword=false);
    private sealed record StoredState(int Version,StoredDevice[] Devices,Dictionary<string,string>? Aliases=null);
    private readonly Dictionary<string,Challenge> challenges=[];
    private readonly Dictionary<string,Device> devices=[];
    // Reserve IDs for the lifetime of this directory, including offline devices.
    // Public aliases are routing information, never authentication credentials.
    private readonly Dictionary<string,string> aliases=[];
    public static bool NumericId(string value)=>value.Length==8 && value[0]!='0' && value.All(c=>c is >= '0' and <= '9');
    public static bool NumericPassword(string value)=>value.Length==4 && value[0]!='0' && value.All(c=>c is >= '0' and <= '9');
    public string? ResolveId(string value){lock(gate){if(value.Length==24 && value.All(Uri.IsHexDigit))return value;return NumericId(value)?aliases.GetValueOrDefault(value):null;}}
    public string? PublicId(string canonical){lock(gate){foreach(var pair in aliases)if(pair.Value==canonical)return pair.Key;return null;}}
    private string ReserveId(string id){
        foreach(var pair in aliases)if(pair.Value==id)return pair.Key;
        if(aliases.Count>=MaxAliases)throw new ProtocolException("Device ID capacity reached");
        for(int attempt=0;attempt<128;attempt++){
            var candidate=RandomNumberGenerator.GetInt32(10_000_000,100_000_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if(aliases.TryAdd(candidate,id))return candidate;
        }
        throw new ProtocolException("Device ID allocation unavailable");
    }
    public SemaphoreSlim EnrollmentGate {get;}=new(1,1);
    public bool Persistent=>stateFile is not null;
    public string? PersistenceError {get;private set;}
    public DesktopDirectory(TimeProvider? time=null,int passwordSeconds=600,string? statePath=null) {
        clock=time??TimeProvider.System;
        passwordLifetime=TimeSpan.FromSeconds(passwordSeconds is >=5 and <=3600?passwordSeconds:600);
        if(statePath is not null){stateFile=Path.GetFullPath(statePath);Load();}
    }
    public DesktopChallengeReply Begin(DesktopChallengeRequest request) {
        try {
            if(request.PublicKey.Length>512)throw new ProtocolException("Enrollment rejected");
            using var key=ECDsa.Create();var bytes=Convert.FromBase64String(request.PublicKey);
            key.ImportSubjectPublicKeyInfo(bytes,out int consumed);
            if(consumed!=bytes.Length || key.KeySize!=256 || key.ExportParameters(false).Curve.Oid.Value!="1.2.840.10045.3.1.7")throw new ProtocolException("Enrollment rejected");
            var canonical=key.ExportSubjectPublicKeyInfo();var id=Convert.ToHexString(SHA256.HashData(canonical))[..24];
            lock(gate) {
                Expire();if(challenges.Count>=512 || devices.Count>=MaxDevices && !devices.ContainsKey(id))throw new ProtocolException("Enrollment capacity reached");
                var nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                var payload=Encoding.UTF8.GetBytes("NovaRemote.Desktop.Enroll.v1\0"+nonce+"\0"+Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))+"\0"+id);
                challenges.Add(nonce,new(canonical,payload,id,clock.GetUtcNow().AddSeconds(30)));
                return new(nonce,Convert.ToBase64String(payload),id);
            }
        }catch(Exception e) when(e is CryptographicException or FormatException or ArgumentException){throw new ProtocolException("Enrollment rejected");}
    }
    public string Verify(DesktopEnrollmentRequest request) {
        lock(gate) {
            if(!challenges.Remove(request.ChallengeId,out var challenge) || challenge.Expires<=clock.GetUtcNow())throw new ProtocolException("Enrollment challenge expired or consumed");
            try {
                using var key=ECDsa.Create();key.ImportSubjectPublicKeyInfo(challenge.PublicKey,out _);
                var signature=Convert.FromBase64String(request.Signature);
                if(signature.Length!=64 || !key.VerifyData(challenge.Payload,signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation))throw new ProtocolException("Enrollment proof rejected");
            }catch(Exception e) when(e is CryptographicException or FormatException or ArgumentException){throw new ProtocolException("Enrollment proof rejected");}
            return challenge.DeviceId;
        }
    }
    // Called only after Verify by the enrollment API, serialized around hub revocation.
    public DesktopEnrollmentReply Activate(string id,bool applicationPassword=false) {
        lock(gate) {
            Expire();if(devices.Count>=MaxDevices && !devices.ContainsKey(id))throw new ProtocolException("Enrollment capacity reached");
            var publicId=ReserveId(id);
            string password;
            // Rotation must invalidate the previous PIN even in the small PIN space.
            while(true){
                password=RandomNumberGenerator.GetInt32(1000,10000).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if(!devices.TryGetValue(id,out var previous))break;
                var oldCandidate=Rfc2898DeriveBytes.Pbkdf2(password,previous.Salt,100_000,HashAlgorithmName.SHA256,32);
                try{if(!CryptographicOperations.FixedTimeEquals(oldCandidate,previous.Digest))break;}
                finally{CryptographicOperations.ZeroMemory(oldCandidate);}
            }
            var hostToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));var viewerToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            string Hash(string token)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            var salt=RandomNumberGenerator.GetBytes(16);var digest=Rfc2898DeriveBytes.Pbkdf2(password,salt,100_000,HashAlgorithmName.SHA256,32);
            var expires=clock.GetUtcNow()+(applicationPassword?TimeSpan.FromSeconds(90):TimeSpan.FromMinutes(30));
            var passwordExpires=applicationPassword?expires.AddSeconds(-1):clock.GetUtcNow()+passwordLifetime;
            if(devices.Remove(id,out var old))CryptographicOperations.ZeroMemory(old.Digest);
            devices[id]=new(id,salt,digest,new(id+"_h","host",Hash(hostToken)),new(id+"_v","viewer",Hash(viewerToken)),passwordExpires,expires){ApplicationPassword=applicationPassword};
            Persist();
            return new(id,password,passwordExpires,expires,id+"_h",hostToken,id+"_v",viewerToken,publicId,applicationPassword);
        }
    }
    private Device? ApplicationDevice(DesktopLeaseRequest request){
        if(request.DeviceId is not {Length:24} || request.HostToken is not {Length:64} || !request.DeviceId.All(Uri.IsHexDigit) || !request.HostToken.All(Uri.IsHexDigit) ||
           !devices.TryGetValue(request.DeviceId,out var device) || !device.ApplicationPassword || device.Expires<=clock.GetUtcNow() || device.PasswordExpires<=clock.GetUtcNow())return null;
        var hash=SHA256.HashData(Encoding.UTF8.GetBytes(request.HostToken));
        try{return CryptographicOperations.FixedTimeEquals(hash,Convert.FromHexString(device.Host.TokenSha256))?device:null;}
        finally{CryptographicOperations.ZeroMemory(hash);}
    }
    public DesktopLeaseReply? RenewApplication(DesktopLeaseRequest request){
        lock(gate){
            var device=ApplicationDevice(request);if(device is null)return null;
            if(device.Expires-clock.GetUtcNow()>TimeSpan.FromSeconds(60))return new(device.PasswordExpires,device.Expires);
            device.Expires=clock.GetUtcNow().AddSeconds(90);device.PasswordExpires=device.Expires.AddSeconds(-1);
            Persist();return new(device.PasswordExpires,device.Expires);
        }
    }
    public bool EndApplication(DesktopLeaseRequest request){
        lock(gate){
            var device=ApplicationDevice(request);if(device is null)return false;
            devices.Remove(device.Id);CryptographicOperations.ZeroMemory(device.Digest);Persist();return true;
        }
    }
    public DeviceCredential? Credential(string id) {
        lock(gate) {
            if(id.Length!=26 || id[^2]!='_' || !devices.TryGetValue(id[..24],out var device) || device.Expires<=clock.GetUtcNow())return null;
            return id==device.Host.Id?device.Host:id==device.Viewer.Id?device.Viewer:null;
        }
    }
    public static bool ProductHost(string id)=>id.Length==26 && id.EndsWith("_h",StringComparison.Ordinal) && id[..24].All(Uri.IsHexDigit);
    public static bool ProductPeer(string id)=>id.Length==26 && (id.EndsWith("_h",StringComparison.Ordinal)||id.EndsWith("_v",StringComparison.Ordinal)) && id[..24].All(Uri.IsHexDigit);
    public bool Pair(string hostId,string viewerId,JsonElement message)=>Pair(hostId,viewerId,message,out _);
    internal bool Pair(string hostId,string viewerId,JsonElement message,out string reason) {
        reason="unavailable";
        lock(gate) {
            if(!ProductHost(hostId) || Credential(viewerId)?.Role!="viewer" ||
               !devices.TryGetValue(hostId[..24],out var device) || device.Expires<=clock.GetUtcNow())return false;
            if(device.PasswordExpires<=clock.GetUtcNow()){reason="expired";return false;}
            var now=clock.GetUtcNow();if(device.PasswordLength==12 && now-device.AttemptsSince>=TimeSpan.FromMinutes(1)){device.AttemptsSince=now;device.FailedAttempts=0;}
            if(device.FailedAttempts>=5 && (device.PasswordLength!=4 || now-device.AttemptsSince<TimeSpan.FromMinutes(15))){reason="cooldown";return false;}
            bool RejectAttempt(out string failure){
                failure="incorrect";
                device.FailedAttempts=Math.Min(device.FailedAttempts,4)+1;
                if(device.PasswordLength==4)device.AttemptsSince=now;
                Persist();
                return false;
            }
            if(!message.TryGetProperty("password",out var field) || field.ValueKind!=JsonValueKind.String || field.GetString() is not {} password || password.Length!=device.PasswordLength || device.PasswordLength==4 && !NumericPassword(password))return RejectAttempt(out reason);
            var candidate=Rfc2898DeriveBytes.Pbkdf2(password,device.Salt,100_000,HashAlgorithmName.SHA256,32);
            try{
                if(!CryptographicOperations.FixedTimeEquals(candidate,device.Digest))return RejectAttempt(out reason);
                reason="";return true;
            }
            finally{CryptographicOperations.ZeroMemory(candidate);}
        }
    }
    public void Expire() {
        lock(gate) {
            var now=clock.GetUtcNow();foreach(var key in challenges.Where(p=>p.Value.Expires<=now).Select(p=>p.Key).ToArray())challenges.Remove(key);
            var removed=false;
            foreach(var key in devices.Where(p=>p.Value.Expires<=now).Select(p=>p.Key).ToArray()){CryptographicOperations.ZeroMemory(devices[key].Digest);devices.Remove(key);removed=true;}
            if(removed)Persist();
        }
    }
    private void Persist() {
        if(stateFile is null)return;
        try {
            var rows=devices.Values.Select(d=>new StoredDevice(d.Id,Convert.ToBase64String(d.Salt),Convert.ToBase64String(d.Digest),d.Host.Id,d.Host.TokenSha256,d.Viewer.Id,d.Viewer.TokenSha256,d.PasswordExpires,d.Expires,d.AttemptsSince,d.FailedAttempts,d.PasswordLength,d.ApplicationPassword)).ToArray();
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new StoredState(StateVersion,rows,aliases),Json.Options);
            if(bytes.Length>StateLimit)throw new InvalidDataException("Device state too large");
            var directory=Path.GetDirectoryName(stateFile)!;Directory.CreateDirectory(directory);
            var temporary=stateFile+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes);stream.Flush(true);}
                if(!OperatingSystem.IsWindows())File.SetUnixFileMode(temporary,UnixFileMode.UserRead|UnixFileMode.UserWrite);
                File.Move(temporary,stateFile,true);
                if(!OperatingSystem.IsWindows())File.SetUnixFileMode(stateFile,UnixFileMode.UserRead|UnixFileMode.UserWrite);
            } finally {if(File.Exists(temporary))File.Delete(temporary);}
            PersistenceError=null;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException) {
            // Keep serving from memory, but readiness reports degraded so an
            // operator can fix permissions/disk before a restart loses grants.
            PersistenceError="device-state-write-failed";
        }
    }
    private void Load() {
        if(stateFile is null)return;
        try {
            if(!File.Exists(stateFile) || new FileInfo(stateFile).Length>StateLimit)return;
            var state=JsonSerializer.Deserialize<StoredState>(File.ReadAllBytes(stateFile),Json.Options);
            if(state is null || state.Version!=StateVersion || state.Devices.Length>MaxDevices)throw new InvalidDataException("Device state rejected");
            if(state.Aliases is { } saved){
                if(saved.Count>MaxAliases || saved.Any(p=>!NumericId(p.Key) || p.Value.Length!=24 || !p.Value.All(Uri.IsHexDigit)) || saved.Values.Distinct(StringComparer.Ordinal).Count()!=saved.Count)throw new InvalidDataException("Device aliases rejected");
                foreach(var pair in saved)aliases.Add(pair.Key,pair.Value);
            }
            var now=clock.GetUtcNow();
            foreach(var row in state.Devices) {
                if(row.Id.Length!=24 || !row.Id.All(Uri.IsHexDigit) || row.HostId!=row.Id+"_h" || row.ViewerId!=row.Id+"_v" || row.HostTokenSha256.Length!=64 || row.ViewerTokenSha256.Length!=64 || row.PasswordLength is not (4 or 12))continue;
                var salt=Convert.FromBase64String(row.Salt);var digest=Convert.FromBase64String(row.Digest);
                if(salt.Length<16 || salt.Length>64 || digest.Length!=32)continue;
                if(row.Expires<=now){CryptographicOperations.ZeroMemory(digest);continue;}
                devices[row.Id]=new(row.Id,salt,digest,new(row.HostId,"host",row.HostTokenSha256),new(row.ViewerId,"viewer",row.ViewerTokenSha256),row.PasswordExpires,row.Expires){FailedAttempts=Math.Max(0,row.FailedAttempts),AttemptsSince=row.AttemptsSince,PasswordLength=row.PasswordLength,ApplicationPassword=row.ApplicationPassword};
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidDataException) {
            PersistenceError="device-state-unreadable";
            try{File.Move(stateFile,stateFile+".corrupt-"+clock.GetUtcNow().ToUnixTimeSeconds(),true);}catch(Exception move) when(move is IOException or UnauthorizedAccessException){}
        }
    }
}
