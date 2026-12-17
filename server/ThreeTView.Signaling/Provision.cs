using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ThreeTView.Signaling;
public static class Provision {
    public static void Create(string directory)=>CreateCore(directory,null,null,8443,null);
    public static void CreateLan(string directory,string server,string viewer,int port,string? dns=null) {
        var a=LanAddress.PrivateV4(server);var b=LanAddress.PrivateV4(viewer);
        if(a.Equals(b) || port<1024 || port>65535)throw new ArgumentException("Distinct computers and port 1024..65535 required");
        if(dns is not null && (Uri.CheckHostName(dns)!=UriHostNameType.Dns || dns.Equals("localhost",StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("Valid LAN DNS name required");
        CreateCore(directory,a.ToString(),b.ToString(),port,dns);
    }
    private static void CreateCore(string directory,string? server,string? viewer,int port,string? dns) {
        Directory.CreateDirectory(directory);
        if(Directory.EnumerateFileSystemEntries(directory).Any()) throw new InvalidOperationException("Provisioning directory must be empty");
        if(OperatingSystem.IsWindows()) {
            var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            new DirectoryInfo(directory).SetAccessControl(acl);
        } else { File.SetUnixFileMode(directory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute); }
        using var rootKey=RSA.Create(3072);
        var rootRequest=new CertificateRequest("CN=3TView local test CA",rootKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,false,0,true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign|X509KeyUsageFlags.CrlSign,true));
        using var root=rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2),DateTimeOffset.UtcNow.AddDays(8));
        var rootFile=Path.GetFullPath(Path.Combine(directory,"root.cer"));
        File.WriteAllBytes(rootFile,root.Export(X509ContentType.Cert));
        using var key=RSA.Create(3072);
        var request=new CertificateRequest("CN="+(dns??server??"localhost"),key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new System.Security.Cryptography.OidCollection{new("1.3.6.1.5.5.7.3.1")},true));
        var san=new SubjectAlternativeNameBuilder();
        if(server is null){san.AddDnsName("localhost");san.AddIpAddress(IPAddress.Loopback);}
        else {san.AddIpAddress(IPAddress.Parse(server));if(dns is not null)san.AddDnsName(dns);}
        request.CertificateExtensions.Add(san.Build());
        using var signed=request.Create(root,DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddDays(7),RandomNumberGenerator.GetBytes(16));
        using var cert=signed.CopyWithPrivateKey(key);
        var password=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var certificateFile=Path.GetFullPath(Path.Combine(directory,"server.pfx")); File.WriteAllBytes(certificateFile,cert.Export(X509ContentType.Pfx,password));
        var pin=Convert.ToHexString(SHA256.HashData(cert.RawData));
        var hostToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));var viewerToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        string Digest(string token)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        void Save(string name,object value)=>File.WriteAllText(Path.Combine(directory,name),JsonSerializer.Serialize(value,Json.Options));
        Save("server.json",new ServerSettings(port,certificateFile,password,[new("host-a","host",Digest(hostToken)),new("viewer-a","viewer",Digest(viewerToken))],ListenAddress:server??"127.0.0.1"));
        var url=$"wss://{dns??server??"localhost"}:{port}/ws";
        if(server is null) {
            Save("host.json",new{url,trustedRootFile=rootFile,certificateSha256=pin,deviceId="host-a",token=hostToken,role="host",hostId="",iceServers=Array.Empty<object>()});
            Save("viewer.json",new{url,trustedRootFile=rootFile,certificateSha256=pin,deviceId="viewer-a",token=viewerToken,role="viewer",hostId="host-a",iceServers=Array.Empty<object>()});
        } else {
            Save("host.json",new{url,trustedRootFile=rootFile,certificateSha256=pin,deviceId="host-a",token=hostToken,role="host",hostId="",bindAddress=server,icePortBegin=50000,icePortEnd=50009,diagnosticOwnership=true,iceServers=Array.Empty<object>()});
            var bundle=Path.Combine(directory,"viewer-package");Directory.CreateDirectory(bundle);
            File.WriteAllBytes(Path.Combine(bundle,"root.cer"),root.Export(X509ContentType.Cert));
            File.WriteAllBytes(Path.Combine(bundle,"server.cer"),cert.Export(X509ContentType.Cert));
            File.WriteAllText(Path.Combine(bundle,"viewer.json"),JsonSerializer.Serialize(new{url,trustedRootFile="root.cer",certificateSha256=pin,deviceId="viewer-a",token=viewerToken,role="viewer",hostId="host-a",bindAddress=viewer,icePortBegin=50000,icePortEnd=50009,diagnosticOwnership=true,iceServers=Array.Empty<object>()},Json.Options));
            Console.WriteLine($"Root SHA256: {Convert.ToHexString(SHA256.HashData(root.RawData))}\nServer leaf SHA256: {pin}\nTransfer ONLY viewer-package through an authenticated confidential channel. Never transfer server.pfx/server.json/host.json.");
        }
        Console.WriteLine("Provisioned protected development credentials. No trust-store or firewall change made.");
    }
}
