using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using ThreeTView.Endpoint;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class EndpointResolverTests {
    private static readonly string PinA=new('a',64);
    private static readonly string PinB=new('b',64);
    [Fact] public void ShippedEndpointTemplateIsExplicitlyUnconfigured() {
        var json=EmbeddedEndpoint.Read();
        Assert.NotNull(json);
        using var document=JsonDocument.Parse(json!);
        Assert.Equal("",document.RootElement.GetProperty("url").GetString());
        Assert.Equal(0,document.RootElement.GetProperty("pins").GetArrayLength());
    }
    [Fact] public async Task UnconfiguredEmbeddedEndpointResolvesToNothing() {
        using var folder=new Folder();var store=new LocalStore(folder.Path);
        Assert.Null(await EndpointResolver.ResolveAsync(store,null,EmbeddedEndpoint.Read(),CancellationToken.None));
        Assert.Null(await EndpointResolver.ResolveAsync(store,null,null,CancellationToken.None));
    }
    [Fact] public async Task ManualOperatorProfileWinsOverBootstrap() {
        using var folder=new Folder();var store=new LocalStore(folder.Path);
        var rootFile=System.IO.Path.Combine(folder.Path,"root.cer");File.WriteAllBytes(rootFile,new byte[]{1});
        var manual=new ServiceProfile("wss://localhost:8443/ws",PinA,rootFile,true);
        var resolution=await EndpointResolver.ResolveAsync(store,manual,null,CancellationToken.None);
        Assert.Equal("manual",resolution!.Source);
        Assert.Same(manual,resolution.Profile);
    }
    [Fact] public async Task SignedEndpointIsFetchedVerifiedThenServedFromCache() {
        using var folder=new Folder();var store=new LocalStore(folder.Path);
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var embedded=Embedded(key,PinA);
        var payload=Payload([PinA,PinB],3);
        var stub=new Stub(EndpointBootstrap.Sign(payload,key));
        var first=await EndpointResolver.ResolveAsync(store,null,embedded,CancellationToken.None,new HttpClient(stub));
        Assert.Equal("signed-fetched",first!.Source);
        Assert.Equal(new[]{PinA,PinB},first.Profile.Pins);
        Assert.Equal("wss://signal.example.com/ws",first.Profile.Url);
        Assert.False(first.Profile.Development);
        Assert.Equal(1,stub.Calls);
        var second=await EndpointResolver.ResolveAsync(store,null,embedded,CancellationToken.None,new HttpClient(new Offline()));
        Assert.Equal("signed-cache",second!.Source);
        Assert.Equal(new[]{PinA,PinB},second.Profile.Pins);
    }
    [Fact] public async Task TamperedOrForeignSignedDocumentFallsBackToEmbeddedPins() {
        using var folder=new Folder();var store=new LocalStore(folder.Path);
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var embedded=Embedded(signer,PinA);
        using var attacker=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var forged=EndpointBootstrap.Sign(Payload([new string('c',64)],9),attacker);
        var resolution=await EndpointResolver.ResolveAsync(store,null,embedded,CancellationToken.None,new HttpClient(new Stub(forged)));
        Assert.Equal("embedded",resolution!.Source);
        Assert.Equal(new[]{PinA},resolution.Profile.Pins);
        var expired=await EndpointResolver.ResolveAsync(store,null,embedded,CancellationToken.None,new HttpClient(new Stub(EndpointBootstrap.Sign(Payload([PinB],4) with{NotAfter=DateTimeOffset.UtcNow.AddDays(-1)},signer))));
        Assert.Equal("embedded",expired!.Source);
    }
    [Fact] public async Task StagingDocumentCannotCrossEnvironmentBoundary() {
        using var folder=new Folder();var store=new LocalStore(folder.Path);
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var embedded=Embedded(key,PinA);
        var staging=EndpointBootstrap.Sign(Payload([PinB],5) with{Environment="staging"},key);
        var resolution=await EndpointResolver.ResolveAsync(store,null,embedded,CancellationToken.None,new HttpClient(new Stub(staging)));
        Assert.Equal("embedded",resolution!.Source);
    }
    [Fact] public async Task ForgedCacheFileIsIgnored() {
        using var folder=new Folder();var store=new LocalStore(folder.Path);
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var attacker=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var embedded=Embedded(signer,PinA);
        var forged=EndpointBootstrap.Sign(Payload([new string('d',64)],99),attacker);
        store.Write("endpoint-cache.json",JsonSerializer.SerializeToUtf8Bytes(new CachedEndpoint(forged,DateTimeOffset.UtcNow),EnrollmentClient.Json));
        var resolution=await EndpointResolver.ResolveAsync(store,null,embedded,CancellationToken.None,new HttpClient(new Offline()));
        Assert.Equal("embedded",resolution!.Source);
    }
    [Fact] public void ProfileValidationRequiresExplicitDevelopmentMode() {
        Assert.Throws<InvalidDataException>(()=>new ServiceProfile("wss://localhost:8443/ws",PinA).Validate());
        Assert.Throws<InvalidDataException>(()=>new ServiceProfile("wss://signal.example.com/ws",PinA,null,false,[PinA,PinA]).Validate());
        Assert.Throws<InvalidDataException>(()=>new ServiceProfile("wss://signal.example.com/ws",PinA,null,false,Enumerable.Range(0,5).Select(i=>new string((char)('a'+i),64)).ToArray()).Validate());
        Assert.Throws<InvalidDataException>(()=>new ServiceProfile("wss://signal.example.com/ws",PinA,null,true,["short"]).Validate());
        Assert.Throws<InvalidDataException>(()=>new ServiceProfile("wss://signal.example.com/ws",PinA,null,false,[PinA],"development").Validate());
        Assert.Throws<InvalidDataException>(()=>new ServiceProfile("wss://localhost:8443/ws",PinA,null,false,[PinA],"production").Validate());
        new ServiceProfile("wss://signal.example.com/ws",PinA,null,false,[PinA,PinB],"staging").Validate();
        new ServiceProfile("wss://localhost:8443/ws",PinA,null,true,[PinA],"development").Validate();
    }
    private static string Embedded(ECDsa key,string pin)=>JsonSerializer.Serialize(new EmbeddedEndpointDocument("production","wss://signal.example.com/ws",[pin],Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())),EnrollmentClient.Json);
    private static EndpointPayload Payload(string[] pins,long serial,DateTimeOffset? notBefore=null)=>new("wss://signal.example.com/ws",pins,"production",notBefore??DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddDays(300),serial);
    private sealed class Stub(string body):HttpMessageHandler {
        public int Calls {get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation){++Calls;if(request.RequestUri!.AbsolutePath!="/desktop/endpoint")throw new InvalidOperationException("Unexpected bootstrap path");return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")});}
    }
    private sealed class Offline:HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)=>Task.FromException<HttpResponseMessage>(new HttpRequestException("offline"));
    }
    private sealed class Folder:IDisposable {
        public string Path {get;}=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ThreeTViewBootstrapTests-"+Guid.NewGuid().ToString("N"));
        public Folder()=>Directory.CreateDirectory(Path);
        public void Dispose(){if(Directory.Exists(Path))Directory.Delete(Path,true);}
    }
}
