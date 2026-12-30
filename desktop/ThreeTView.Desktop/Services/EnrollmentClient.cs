using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace ThreeTView.Desktop.Services;
public sealed record ServiceProfile(string Url,string CertificateSha256,string? TrustedRootFile=null,bool Development=false,string[]? CertificatePins=null,string Environment="production") {
    // A profile may carry the current and next leaf pins so a certificate renewal
    // deployed ahead of time never rejects a trusted server.
    public IReadOnlyList<string> Pins=>CertificatePins is {Length:>0}?CertificatePins:[CertificateSha256];
    public void Validate(){
        if(!Uri.TryCreate(Url,UriKind.Absolute,out var uri) || uri.Scheme!="wss" || uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0 || uri.AbsolutePath!="/ws")throw new InvalidDataException("Cấu hình máy chủ chưa hợp lệ.");
        var pins=Pins;
        if(pins.Count is < 1 or > 4 || pins.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=pins.Count || pins.Any(pin=>pin.Length!=64 || !pin.All(Uri.IsHexDigit)))throw new InvalidDataException("Cấu hình máy chủ chưa hợp lệ.");
        var environment=string.IsNullOrEmpty(Environment)?"production":Environment;
        if(environment is not ("development" or "staging" or "production"))throw new InvalidDataException("Môi trường máy chủ chưa hợp lệ.");
        if(!Development && (uri.IsLoopback || !string.IsNullOrEmpty(TrustedRootFile) || environment=="development"))throw new InvalidDataException("Máy chủ sản phẩm phải dùng TLS công cộng hợp lệ.");
        if(!string.IsNullOrEmpty(TrustedRootFile) && (!Path.IsPathRooted(TrustedRootFile) || !File.Exists(TrustedRootFile)))throw new InvalidDataException("Không tìm thấy CA riêng đã được xác minh.");
    }
    public static ServiceProfile? Load(LocalStore store){var path=Path.Combine(store.Root,"service-profile.json");if(!File.Exists(path))path=Path.Combine(AppContext.BaseDirectory,"service-profile.json");if(!File.Exists(path))return null;var value=JsonSerializer.Deserialize<ServiceProfile>(File.ReadAllText(path),EnrollmentClient.Json)??throw new InvalidDataException("Cấu hình máy chủ trống.");value.Validate();return value;}
    public static ServiceProfile BundledDefault(string applicationDirectory){
        var file=new FileInfo(Path.Combine(applicationDirectory,"service-profile.json"));
        if(!file.Exists || file.Length is <1 or >16384 || (file.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Thiếu cấu hình mặc định hợp lệ của bản cài.");
        var value=JsonSerializer.Deserialize<ServiceProfile>(File.ReadAllText(file.FullName),EnrollmentClient.Json)??throw new InvalidDataException("Cấu hình máy chủ trống.");
        value.Validate();
        if(value.Development || !string.IsNullOrEmpty(value.TrustedRootFile) || value.Environment=="development")throw new InvalidDataException("Cấu hình mặc định phải dùng TLS công cộng.");
        return value;
    }
}
public sealed record Enrollment(string DeviceId,string TemporaryPassword,DateTimeOffset PasswordExpires,DateTimeOffset CredentialExpires,string HostDeviceId,string HostToken,string ViewerDeviceId,string ViewerToken,string? PublicId=null,bool ApplicationPassword=false);
public sealed class EnrollmentClient:IDisposable {
    public static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private readonly HttpClient http;
    private readonly ServiceProfile profile;
    private X509Certificate2? root;
    private string? certificateFailure;
    public string? CertificateFailure=>Volatile.Read(ref certificateFailure);
#if WIN7
    internal Task<System.Net.WebSockets.WebSocket> OpenSignalingAsync(CancellationToken cancellation)=>
        Win7WebSocket.ConnectAsync(new Uri(profile.Url),
            (_,certificate,chain,errors)=>ValidateCertificate(certificate,chain,errors),cancellation);
    internal async Task<bool> ProbeWebSocketAsync(CancellationToken cancellation){
        using var socket=await OpenSignalingAsync(cancellation);
        using var close=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        close.CancelAfter(TimeSpan.FromSeconds(3));
        using var abort=close.Token.Register(socket.Abort);
        await socket.CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure,"",close.Token);
        return true;
    }
    internal async Task<bool> ProbeHealthAsync(CancellationToken cancellation){
        var uri=new UriBuilder(profile.Url){Scheme="https",Path="/health",Query="",Fragment=""}.Uri;
        using var response=await http.GetAsync(uri,cancellation);
        if(!response.IsSuccessStatusCode)return false;
        using var body=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        var item=body.RootElement;
        return item.GetProperty("service").GetString()=="ThreeTView signaling" &&
            item.GetProperty("status").GetString()=="ok" && item.GetProperty("protocol").GetInt32()==2;
    }
#endif
    public EnrollmentClient(ServiceProfile profile){
        profile.Validate();this.profile=profile;
#if WIN7
        if(!string.IsNullOrEmpty(profile.TrustedRootFile))throw new NotSupportedException("Custom trust is unavailable on Windows 7.");
        root=null;
        var handler=Win7Platform.CreatePublicHandler();
        handler.ServerCertificateCustomValidationCallback=(_,certificate,chain,errors)=>ValidateCertificate(certificate,chain,errors);
#else
        if(!string.IsNullOrEmpty(profile.TrustedRootFile)){
            var bytes=File.ReadAllBytes(profile.TrustedRootFile);
            if(X509Certificate2.GetCertContentType(bytes)!=X509ContentType.Cert)
                throw new InvalidDataException("Expected one root certificate");
            root=new X509Certificate2(bytes);
        }
        var handler=new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,Credentials=null,UseProxy=false};
        handler.SslOptions.CertificateRevocationCheckMode=root is null?X509RevocationMode.Online:X509RevocationMode.NoCheck;
        handler.SslOptions.RemoteCertificateValidationCallback=(_,certificate,chain,errors)=>ValidateCertificate(certificate,chain,errors);
#endif
        http=new(handler){Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=16384};
    }
    private bool ValidateCertificate(X509Certificate? certificate,X509Chain? chain,SslPolicyErrors errors){
        bool Reject(string code){Volatile.Write(ref certificateFailure,code);return false;}
        static bool InvalidTime(X509Chain? c)=>c?.ChainStatus.Any(s=>(s.Status&X509ChainStatusFlags.NotTimeValid)!=0)==true;
        if(certificate is null || (errors&SslPolicyErrors.RemoteCertificateNotAvailable)!=0)return Reject("tls-certificate-missing");
        if((errors&SslPolicyErrors.RemoteCertificateNameMismatch)!=0)return Reject("tls-hostname");
        using var leaf=new X509Certificate2(certificate);
        if(root is null){if(errors!=SslPolicyErrors.None)return Reject(InvalidTime(chain)?"tls-validity":"tls-chain");}
#if WIN7
        else return Reject("tls-chain");
#else
        else {
            // Developer profiles only. 3.1 has no CustomRootTrust. Require the
            // exact configured trust anchor and reject every other chain error.
            using var custom=new X509Chain();
            custom.ChainPolicy.ExtraStore.Add(root);
            custom.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;
            custom.ChainPolicy.ApplicationPolicy.Add(new("1.3.6.1.5.5.7.3.1"));
            if(chain is not null)foreach(var element in chain.ChainElements)
                custom.ChainPolicy.ExtraStore.Add(element.Certificate);
            bool valid=custom.Build(leaf);
            var elements=custom.ChainElements;
            if(elements.Count==0 || !elements[elements.Count-1].Certificate.RawData.SequenceEqual(root.RawData)
                || (!valid && (custom.ChainStatus.Length==0 || custom.ChainStatus.Any(s=>s.Status!=X509ChainStatusFlags.UntrustedRoot))))
                return Reject(InvalidTime(custom)?"tls-validity":"tls-chain");
        }
#endif
        if(!profile.Pins.Any(pin=>CryptographicOperations.FixedTimeEquals(SHA256.HashData(leaf.RawData),Convert.FromHexString(pin))))return Reject("tls-pin");
        Volatile.Write(ref certificateFailure,null);return true;
    }
    public async Task<Enrollment> ActivateAsync(DeviceIdentity identity,CancellationToken cancellation){
        var baseUri=new UriBuilder(profile.Url){Scheme="https",Path="/desktop/challenge"}.Uri;
        using var challengeResponse=await http.PostAsJsonAsync(baseUri,new{publicKey=identity.PublicKey},Json,cancellation);
        if(!challengeResponse.IsSuccessStatusCode)throw new InvalidOperationException("Máy chủ chưa cho phép đăng ký ứng dụng desktop.");
        var challenge=await challengeResponse.Content.ReadFromJsonAsync<EnrollmentChallenge>(Json,cancellation)??throw new InvalidDataException("Phản hồi đăng ký không hợp lệ.");
        if(challenge.DeviceId!=identity.DeviceId || challenge.Challenge.Length>1024)throw new InvalidDataException("Danh tính đăng ký không khớp.");
        using var response=await http.PostAsJsonAsync(new Uri(baseUri,"/desktop/register"),new{challengeId=challenge.ChallengeId,signature=identity.Sign(challenge.ChallengeId,challenge.Challenge),applicationPassword=true},Json,cancellation);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Không thể xác thực danh tính thiết bị.");
        var value=await response.Content.ReadFromJsonAsync<Enrollment>(Json,cancellation)??throw new InvalidDataException("Phản hồi kích hoạt không hợp lệ.");
        var validPassword=value.PublicId is null?value.TemporaryPassword.Length==12:NumericId(value.PublicId)&&NumericPassword(value.TemporaryPassword);
        if(value.DeviceId!=identity.DeviceId || value.HostDeviceId!=identity.DeviceId+"_h" || value.ViewerDeviceId!=identity.DeviceId+"_v" || value.HostToken.Length!=64 || value.ViewerToken.Length!=64 || !value.HostToken.All(Uri.IsHexDigit) || !value.ViewerToken.All(Uri.IsHexDigit) || !validPassword || value.PasswordExpires<=DateTimeOffset.UtcNow || value.CredentialExpires<=value.PasswordExpires)throw new InvalidDataException("Thông tin phiên không hợp lệ.");return value;
    }
    public async Task<Enrollment> RenewApplicationAsync(Enrollment current,CancellationToken cancellation){
        if(!current.ApplicationPassword)throw new InvalidOperationException("Máy chủ chưa hỗ trợ mật khẩu theo lượt mở ứng dụng.");
        var uri=new UriBuilder(profile.Url){Scheme="https",Path="/desktop/renew"}.Uri;
        using var response=await http.PostAsJsonAsync(uri,new{deviceId=current.DeviceId,hostToken=current.HostToken},Json,cancellation);
        if(response.StatusCode==HttpStatusCode.Unauthorized)throw new InvalidOperationException("Lượt mở ứng dụng đã kết thúc hoặc bị thu hồi. Hãy tạo mật khẩu mới.");
        response.EnsureSuccessStatusCode();
        var renewed=await response.Content.ReadFromJsonAsync<ApplicationLease>(Json,cancellation)??throw new InvalidDataException("Phản hồi duy trì phiên không hợp lệ.");
        var now=DateTimeOffset.UtcNow;
        if(renewed.PasswordExpires<=now || renewed.CredentialExpires<=renewed.PasswordExpires || renewed.CredentialExpires>now.AddMinutes(2))throw new InvalidDataException("Thời hạn xác thực phiên không hợp lệ.");
        return current with{PasswordExpires=renewed.PasswordExpires,CredentialExpires=renewed.CredentialExpires};
    }
    public async Task EndApplicationAsync(Enrollment current,CancellationToken cancellation){
        if(!current.ApplicationPassword)return;
        var uri=new UriBuilder(profile.Url){Scheme="https",Path="/desktop/end"}.Uri;
        using var response=await http.PostAsJsonAsync(uri,new{deviceId=current.DeviceId,hostToken=current.HostToken},Json,cancellation);
        if(response.StatusCode!=HttpStatusCode.Unauthorized)response.EnsureSuccessStatusCode();
    }
    private sealed record ApplicationLease(DateTimeOffset PasswordExpires,DateTimeOffset CredentialExpires);
    private sealed record EnrollmentChallenge(string ChallengeId,string Challenge,string DeviceId);
    // A bounded preflight keeps a viewer from opening a window when the peer is
    // plainly offline. Servers without the endpoint (legacy builds) return 404 and
    // the check is skipped rather than blocking a valid session request.
    public static bool NumericId(string value)=>value.Length==8 && value[0]!='0' && value.All(c=>c is >= '0' and <= '9');
    public static bool NumericPassword(string value)=>value.Length==4 && value[0]!='0' && value.All(c=>c is >= '0' and <= '9');
    public async Task<bool?> HostOnlineAsync(string requesterId,string token,string hostId,CancellationToken cancellation)=>(await ResolveHostAsync(requesterId,token,hostId,cancellation)).Online;
    public async Task<(string? DeviceId,bool? Online)> ResolveHostAsync(string requesterId,string token,string hostId,CancellationToken cancellation){
        var uri=new UriBuilder(profile.Url){Scheme="https",Path="/desktop/presence"}.Uri;
        using var response=await http.PostAsJsonAsync(uri,new{deviceId=hostId,requesterId,token},Json,cancellation);
        if(response.StatusCode==HttpStatusCode.NotFound){if(NumericId(hostId))throw new InvalidOperationException("Máy chủ chưa hỗ trợ ID 8 số. Cần cập nhật máy chủ kết nối.");return (hostId,null);}
        if(response.StatusCode==HttpStatusCode.Unauthorized)throw new InvalidOperationException("Phiên xác thực thiết bị đã hết hạn. Hãy kích hoạt lại.");
        if((int)response.StatusCode==429)throw new InvalidOperationException("Máy chủ đang giới hạn yêu cầu. Vui lòng thử lại sau ít phút.");
        if(!response.IsSuccessStatusCode){if(NumericId(hostId))throw new InvalidOperationException("Không tra cứu được ID 8 số trên máy chủ.");return (hostId,null);}
        using var document=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation));
        var body=document.RootElement;
        var resolved=body.TryGetProperty("deviceId",out var field) && field.ValueKind==JsonValueKind.String?field.GetString():NumericId(hostId)?null:hostId;
        if(resolved is not null && (resolved.Length!=24 || !resolved.All(Uri.IsHexDigit)))throw new InvalidDataException("Danh tính máy đích không hợp lệ.");
        return (resolved,body.TryGetProperty("online",out var online) && online.ValueKind==JsonValueKind.True);
    }
    public JsonObject NativeConfig(Enrollment enrollment,bool host,string target="",string password="",string mode="balanced") {
        var config=new JsonObject{["url"]=profile.Url,["certificateSha256"]=profile.Pins[0],["deviceId"]=host?enrollment.HostDeviceId:enrollment.ViewerDeviceId,["token"]=host?enrollment.HostToken:enrollment.ViewerToken,["role"]=host?"host":"viewer",["hostId"]=host?"":target+"_h",["iceServers"]=new JsonArray(),["diagnosticOwnership"]=true};
        if(profile.Pins.Count>1)config["certificatePins"]=new JsonArray(profile.Pins.Select(pin=>JsonValue.Create(pin)).ToArray());
        if(!string.IsNullOrEmpty(profile.TrustedRootFile))config["trustedRootFile"]=profile.TrustedRootFile;
        config["concurrentInputProtocol"]=1;
        config["roleInviteProtocol"]=2;
        config["viewerRoomProtocol"]=2;
        if(host) {
            // Apply to primary and additional Host slots. The engine opens audio
            // only for an authenticated view-control grant with a listening peer.
            config["stayOnline"]=true;
            config["shareSystemAudio"]=true;
        }
        else{config["sessionPassword"]=password;config["performanceMode"]=mode;}return config;
    }
    public void Dispose(){http.Dispose();root?.Dispose();}
}
