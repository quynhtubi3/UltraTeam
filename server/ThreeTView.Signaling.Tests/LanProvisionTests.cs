using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class LanProvisionTests {
    [Theory]
    [InlineData("0.0.0.0")][InlineData("127.0.0.1")][InlineData("8.8.8.8")][InlineData("169.254.1.1")][InlineData("::")]
    public void LanRejectsWildcardPublicLoopbackAndLinkLocal(string address)=>Assert.Throws<ArgumentException>(()=>LanAddress.PrivateV4(address));
    [Fact] public void LocalDefaultIsLoopback()=>Assert.Equal(IPAddress.Loopback,LanAddress.Binding(new ServerSettings(8443,"unused","unused",[]).ListenAddress));
    [Fact] public void ProvisionSeparatesSecretsAndBuildsIpDnsCertificate(){
        var directory=Path.Combine(Path.GetTempPath(),"ThreeTViewLanTest-"+Guid.NewGuid().ToString("N"));
        try {
            Provision.CreateLan(directory,"192.168.30.10","192.168.30.20",9443,"3tview-test.lan");
            var settings=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(Path.Combine(directory,"server.json")),Json.Options)!;
            Assert.Equal("192.168.30.10",settings.ListenAddress);Assert.Equal(9443,settings.Port);
            using var leaf=X509CertificateLoader.LoadPkcs12FromFile(settings.CertificateFile,settings.CertificatePassword);
            Assert.True(leaf.HasPrivateKey);
            var san=new X509SubjectAlternativeNameExtension(leaf.Extensions["2.5.29.17"]!.RawData,false);
            Assert.Contains(IPAddress.Parse("192.168.30.10"),san.EnumerateIPAddresses());Assert.Contains("3tview-test.lan",san.EnumerateDnsNames());
            var bundle=Path.Combine(directory,"viewer-package");
            Assert.Equal(new[]{"root.cer","server.cer","viewer.json"},Directory.GetFiles(bundle).Select(Path.GetFileName).Order().ToArray());
            using var publicLeaf=X509CertificateLoader.LoadCertificateFromFile(Path.Combine(bundle,"server.cer"));Assert.False(publicLeaf.HasPrivateKey);
            using var viewer=JsonDocument.Parse(File.ReadAllText(Path.Combine(bundle,"viewer.json")));
            using var host=JsonDocument.Parse(File.ReadAllText(Path.Combine(directory,"host.json")));
            Assert.Equal("wss://3tview-test.lan:9443/ws",viewer.RootElement.GetProperty("url").GetString());
            Assert.Equal("192.168.30.20",viewer.RootElement.GetProperty("bindAddress").GetString());
            Assert.NotEqual(host.RootElement.GetProperty("token").GetString(),viewer.RootElement.GetProperty("token").GetString());
            Assert.Equal(Convert.ToHexString(SHA256.HashData(publicLeaf.RawData)),viewer.RootElement.GetProperty("certificateSha256").GetString());
            using var root=X509CertificateLoader.LoadCertificateFromFile(Path.Combine(bundle,"root.cer"));using var chain=new X509Chain();
            chain.ChainPolicy.TrustMode=X509ChainTrustMode.CustomRootTrust;chain.ChainPolicy.CustomTrustStore.Add(root);chain.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;
            Assert.True(chain.Build(publicLeaf));Assert.False(root.HasPrivateKey);
        }finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
