using System.Security.Cryptography;
using System.Text.Json;
using ThreeTView.Endpoint;
using Xunit;

namespace ThreeTView.Signaling.Tests;

public sealed class EndpointToolTests {
    private static (string Directory,string Private,string Public) NewKeyPair() {
        var directory=System.IO.Directory.CreateTempSubdirectory("3tview-endpoint-").FullName;
        var privatePath=System.IO.Path.Combine(directory,"endpoint-key.pem");
        EndpointTool.GenerateKey(privatePath,privatePath+".pub");
        return (directory,privatePath,privatePath+".pub");
    }

    private static EndpointPayload NewPayload(params string[] pins) {
        var now=DateTimeOffset.UtcNow;
        return new EndpointPayload("wss://signal.example.com/ws",pins,"production",now.AddHours(-1),now.AddDays(200),3);
    }

    private static string SignPayload(EndpointPayload payload,string privatePath,string directory) {
        var payloadPath=System.IO.Path.Combine(directory,"payload.json");
        System.IO.File.WriteAllText(payloadPath,JsonSerializer.Serialize(payload,EndpointBootstrap.Json));
        var documentPath=System.IO.Path.Combine(directory,"signed-endpoint.json");
        EndpointTool.Sign(payloadPath,privatePath,documentPath);
        return documentPath;
    }

    [Fact]
    public void VerifyAcceptsSignedDocumentAndRefusesPrivateKey() {
        var (directory,privatePath,publicPath)=NewKeyPair();
        try {
            var document=SignPayload(NewPayload(new string('a',64),new string('b',64)),privatePath,directory);
            Assert.True(EndpointTool.Verify(document,publicPath));
            Assert.False(EndpointTool.Verify(document,privatePath));
        } finally {
            System.IO.Directory.Delete(directory,true);
        }
    }

    [Fact]
    public void VerifyRejectsTamperedOrForeignDocument() {
        var (directory,privatePath,publicPath)=NewKeyPair();
        var (otherDirectory,otherPrivate,_)=NewKeyPair();
        try {
            var document=SignPayload(NewPayload(new string('a',64)),privatePath,directory);
            var foreign=SignPayload(NewPayload(new string('b',64)),otherPrivate,otherDirectory);
            Assert.False(EndpointTool.Verify(foreign,publicPath));
            var signed=JsonSerializer.Deserialize<SignedEndpoint>(System.IO.File.ReadAllText(document),EndpointBootstrap.Json)!;
            var bytes=Convert.FromBase64String(signed.Payload);
            bytes[^2]^=0x5a;
            var tampered=Path.Combine(directory,"tampered.json");
            System.IO.File.WriteAllText(tampered,JsonSerializer.Serialize(new SignedEndpoint(Convert.ToBase64String(bytes),signed.Signature),EndpointBootstrap.Json));
            Assert.False(EndpointTool.Verify(tampered,publicPath));
        } finally {
            System.IO.Directory.Delete(directory,true);
            System.IO.Directory.Delete(otherDirectory,true);
        }
    }

    [Fact]
    public void VerifyEmbeddedRequiresMatchingEnvironmentAndSharedPins() {
        var (directory,privatePath,publicPath)=NewKeyPair();
        try {
            var publicKey=System.IO.File.ReadAllText(publicPath).Trim();
            var payload=NewPayload(new string('a',64),new string('b',64));
            var document=SignPayload(payload,privatePath,directory);
            var embeddedPath=System.IO.Path.Combine(directory,"embedded-endpoint.json");
            var embedded=new EndpointTool.EmbeddedDocument("production",payload.Url,payload.Pins,publicKey);
            System.IO.File.WriteAllText(embeddedPath,JsonSerializer.Serialize(embedded,EndpointBootstrap.Json));
            Assert.True(EndpointTool.VerifyEmbedded(embeddedPath,document));

            var wrongEnvironment=embedded with{Environment="staging"};
            System.IO.File.WriteAllText(embeddedPath,JsonSerializer.Serialize(wrongEnvironment,EndpointBootstrap.Json));
            Assert.False(EndpointTool.VerifyEmbedded(embeddedPath,document));

            var disjoint=embedded with{Pins=[new string('c',64)]};
            System.IO.File.WriteAllText(embeddedPath,JsonSerializer.Serialize(disjoint,EndpointBootstrap.Json));
            Assert.False(EndpointTool.VerifyEmbedded(embeddedPath,document));

            var unconfigured=embedded with{Url="",Pins=[]};
            System.IO.File.WriteAllText(embeddedPath,JsonSerializer.Serialize(unconfigured,EndpointBootstrap.Json));
            Assert.False(EndpointTool.VerifyEmbedded(embeddedPath,document));
        } finally {
            System.IO.Directory.Delete(directory,true);
        }
    }

    [Fact]
    public void SignRefusesSerialZeroExpiredFutureAndOverlongPayloads() {
        var (directory,privatePath,_)=NewKeyPair();
        try {
            var now=DateTimeOffset.UtcNow;
            var payloadPath=System.IO.Path.Combine(directory,"payload.json");
            var invalidPayloads=new[] {
                NewPayload(new string('a',64)) with{Serial=0},
                NewPayload(new string('a',64)) with{NotAfter=now.AddMinutes(-1)},
                NewPayload(new string('a',64)) with{NotBefore=now.AddHours(1)},
                NewPayload(new string('a',64)) with{NotBefore=now.AddDays(-1),NotAfter=now.AddDays(400)},
                NewPayload("short-pin"),
                NewPayload(new string('a',64),new string('A',64)),
            };
            foreach(var invalid in invalidPayloads) {
                System.IO.File.WriteAllText(payloadPath,JsonSerializer.Serialize(invalid,EndpointBootstrap.Json));
                Assert.Throws<InvalidOperationException>(()=>EndpointTool.Sign(payloadPath,privatePath,System.IO.Path.Combine(directory,"out.json")));
            }
        } finally {
            System.IO.Directory.Delete(directory,true);
        }
    }

    [Fact]
    public void VerifyRejectsSerialZeroExpiredAndMalformedPins() {
        var (directory,privatePath,publicPath)=NewKeyPair();
        try {
            using var key=ECDsa.Create();
            key.ImportFromPem(System.IO.File.ReadAllText(privatePath));
            var publicKey=System.IO.File.ReadAllText(publicPath).Trim();
            var now=DateTimeOffset.UtcNow;
            var invalidPayloads=new[] {
                NewPayload(new string('a',64)) with{Serial=0},
                NewPayload(new string('a',64)) with{NotAfter=now.AddMinutes(-1)},
                NewPayload(new string('g',64)),
                NewPayload(new string('a',63),new string('b',64)),
            };
            foreach(var invalid in invalidPayloads) {
                var document=EndpointBootstrap.Sign(invalid,key);
                Assert.False(EndpointBootstrap.TryVerify(document,publicKey,now,out var rejected,out var error),error);
                Assert.Null(rejected);
            }
            Assert.True(EndpointBootstrap.TryVerify(EndpointBootstrap.Sign(NewPayload(new string('a',64)),key),publicKey,now,out var accepted,out var acceptedError),acceptedError);
            Assert.NotNull(accepted);
        } finally {
            System.IO.Directory.Delete(directory,true);
        }
    }
}
