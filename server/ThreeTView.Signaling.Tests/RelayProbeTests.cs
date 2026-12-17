using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ThreeTView.TurnCheck;
using Xunit;

namespace ThreeTView.Signaling.Tests;
public class RelayProbeTests {
    [Fact]
    public void Rfc5769Section21WithTrailingFingerprint() {
        var packet=Convert.FromHexString("000100582112a442b7e7a701bc34d686fa87dfae"+
            "802200105354554e207465737420636c69656e74002400046e0001ff80290008932ff9b151263b36"+
            "000600096576746a3a68367659202020000800149aeaa70cbfd8cb56781ef2b5b2d3f249c1b571a280280004e57a3bcf");
        var key="VOkJxbRl1RmTxUk/WvJxBt"u8.ToArray();
        RelayProbe.Parse(packet,key);
        packet[32]^=1;
        Assert.Throws<InvalidDataException>(()=>RelayProbe.Parse(packet,key));
    }

    [Theory]
    [InlineData("success","complete")]
    [InlineData("nonce","challenge")]
    [InlineData("wrong-id","allocate")]
    [InlineData("mac","allocate")]
    [InlineData("no-address","allocate")]
    [InlineData("expired","refresh")]
    [InlineData("disconnect","refresh")]
    [InlineData("stall","refresh")]
    [InlineData("still-active","release")]
    public async Task LoopbackTls(string fault,string expected) {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct=limit.Token;
        using var key=RSA.Create(2048);
        var req=new CertificateRequest("CN=localhost",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var san=new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());
        using var generated=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1),DateTimeOffset.UtcNow.AddHours(1));
        // Schannel requires a non-ephemeral key. PFX remains in memory and
        // the imported temporary key is disposed along with the certificate.
        using var cert=X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx),null);
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var client=new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint,ct);
        using var peer=await listener.AcceptTcpClientAsync(ct);
        using var tls=new SslStream(client.GetStream());
        using var server=new SslStream(peer.GetStream());
        await Task.WhenAll(
            server.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=cert,EnabledSslProtocols=System.Security.Authentication.SslProtocols.Tls12},ct),
            tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
                TargetHost="localhost",
                CertificateChainPolicy=new X509ChainPolicy {
                    TrustMode=X509ChainTrustMode.CustomRootTrust,CustomTrustStore={cert},
                    RevocationMode=X509RevocationMode.NoCheck
                }
            },ct));
        var probe=new RelayProbe();
        var run=probe.RunAsync(tls,"test","pass",ct);
        var challenge=await TurnStream.ReadAsync(server,ct);
        byte[] reply=[1,0x13,0,24,..challenge[4..20],0,9,0,4,0,0,4,1,
            0,20,0,4,116,101,115,116,0,21,0,4,1,2,3,4];
        if (fault=="nonce") reply[^5]=0;
        await TurnStream.WriteAsync(server,reply,ct);
        var secret=MD5.HashData("test:test:pass"u8);
        var transactions=new HashSet<string>();
        if (fault!="nonce") for(int step=0;step<3;step++) {
            var request=await TurnStream.ReadAsync(server,ct);
            Assert.True(transactions.Add(Convert.ToHexString(request[8..20])));
            Assert.Equal(step==0?3:4,request[1]);
            Assert.Equal(HMACSHA1.HashData(secret,request[..^24]),request[^20..]);
            Assert.Equal(step==2?0:60,request[step==0?35:27]);
            if (step==1 && fault=="stall") {
                limit.Cancel();
                break;
            }
            if (step==1 && fault=="disconnect") {
                await server.ShutdownAsync();
                break;
            }
            byte life=(byte)(step==2?0:60);
            if (step==1 && fault=="expired") life=0;
            if (step==2 && fault=="still-active") life=60;
            byte[] addr=step==0 && fault!="no-address"?[0,22,0,8,0,1,1,2,3,4,5,6]:[];
            byte[] data=[1,request[1],0,(byte)(32+addr.Length),..request[4..20],0,13,0,4,0,0,0,life,..addr];
            if (fault=="wrong-id") data[8]^=1;
            byte[] result=[..data,0,8,0,20,..HMACSHA1.HashData(secret,data)];
            if (fault=="mac") result[^1]^=1;
            await server.WriteAsync(result.AsMemory(0,7),ct);
            await server.WriteAsync(result.AsMemory(7),ct);
            if (step==0 && expected=="allocate" || step==1 && expected=="refresh") break;
        }
        if (fault=="success") await run;
        else if (fault=="stall") await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>run);
        else if (fault=="disconnect") await Assert.ThrowsAsync<EndOfStreamException>(()=>run);
        else await Assert.ThrowsAsync<InvalidDataException>(()=>run);
        Assert.Equal(expected,probe.Stage);
    }
}
