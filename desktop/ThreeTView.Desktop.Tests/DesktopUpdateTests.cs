using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using ThreeTView.Desktop.Services;
using Xunit;

namespace ThreeTView.Desktop.Tests;

public sealed class DesktopUpdateTests
{
    [Fact] public async Task ResolvingPartnerBlocksUpdatesBeforeFirstTabExists(){
        await using var model=new ThreeTView.Desktop.ViewModels.MainViewModel("unused-update-fixture",System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var feed=new Feed("",[]);
        using var service=new DesktopUpdates(156,feed);
        Assert.True(model.IsIdleForUpdate);
        var connecting=model.GetType().GetField("connecting",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        connecting.SetValue(model,true);
        Assert.Empty(model.Sessions);
        Assert.False(model.IsIdleForUpdate);
        Assert.False(await service.CheckAsync(()=>model.IsIdleForUpdate));
        Assert.Empty(feed.Requests);
        connecting.SetValue(model,false);
        Assert.True(model.IsIdleForUpdate);
    }
    private static string Manifest(RSA key,byte[] data,int revision=115){
        var body=$"3TViewer-win-x64-preview-v1|{revision}|{data.Length}|{Convert.ToHexString(SHA256.HashData(data))}";
        return body+"|"+Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes(body),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
    }
    [Fact] public void OlderOrCurrentFeedNeverDowngradesAnInstalledClient(){
        using var key=RSA.Create(2048);
        var signed=Manifest(key,[1],121);
        foreach(var automatic in new[]{true,false}){
            var api=Api(key,signed,automatic);
            Assert.Null(DesktopRelease.ReadApi(api,153,key,automatic));
            Assert.Null(DesktopRelease.ReadApi(api,121,key,automatic));
        }
    }

    [Fact] public void ZipMustHaveOwnSignatureAndSameRevision(){
        using var key=RSA.Create(2048);
        var signed=Manifest(key,[1]);
        var api=Api(key,signed,true);
        string Zip(int rev){
            var body=$"3TViewer-win-x64-zip-v1|{rev}|1|{Convert.ToHexString(SHA256.HashData(new byte[]{2}))}";
            return body+"|"+Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes(body),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        }
        DesktopRelease? Read(string zip)=>DesktopRelease.ReadApi(api.Replace("</item>","<zipManifest>"+zip+"</zipManifest></item>"),114,key,true);
        Assert.Equal("3TViewer-Update-preview115.zip",Read(Zip(115))!.FileName);
        Assert.Throws<InvalidDataException>(()=>Read(signed));
        Assert.Throws<InvalidDataException>(()=>Read(Zip(116)));
        Assert.Throws<CryptographicException>(()=>Read(Zip(116).Replace("|116|","|115|")));
    }
    [Theory][InlineData("../test.dll")][InlineData("engine/../bad.dll")][InlineData("unins000.exe")][InlineData(@"C:\test.dll")]
    public void UnsafeZipNamesRejected(string entry){
        using var data=new MemoryStream();
        using(var zip=new System.IO.Compression.ZipArchive(data,System.IO.Compression.ZipArchiveMode.Create,true))zip.CreateEntry(entry);
        var release=new DesktopRelease(120,data.Length,Convert.ToHexString(SHA256.HashData(data.ToArray())));
        var tmp=Directory.CreateTempSubdirectory();
        try{
            Assert.Throws<InvalidDataException>(()=>ZipUpdate.Extract(data,release,tmp.FullName));
            Assert.Empty(tmp.GetFileSystemInfos());
        }finally{tmp.Delete(true);}
    }
    [Theory][InlineData(0)][InlineData(1)][InlineData(2)]
    public void ZipTransactionRestoresFilesOnLockOrStartupFailure(int mode){
        var tmp=Directory.CreateTempSubdirectory();
        try{
            var stage=tmp.CreateSubdirectory("new");
            var backup=tmp.CreateSubdirectory("old");
            string Local(string name)=>Path.Combine(tmp.FullName,name);
            string[] names=["first.dll","added.dll","last.dll"];
            foreach(var n in names){
                if(n!="added.dll")File.WriteAllText(Local(n),"old");
                File.WriteAllText(Path.Combine(stage.FullName,n),"new");
            }
            File.WriteAllText(Local("unins000.exe"),"keep");
            using var locked=mode==1?File.OpenRead(Local("last.dll")):null;
            void Apply()=>ZipUpdate.Commit(tmp.FullName,stage.FullName,backup.FullName,names,()=>{
                if(mode==2)throw new InvalidOperationException();
            });
            if(mode==0)Apply();
            if(mode==1)Assert.ThrowsAny<IOException>(Apply);
            if(mode==2)Assert.Throws<InvalidOperationException>(Apply);
            Assert.Equal("keep",File.ReadAllText(Local("unins000.exe")));
            Assert.Equal(mode==0,File.Exists(Local("added.dll")));
            foreach(var n in new[]{"first.dll","last.dll"})Assert.Equal(mode==0?"new":"old",File.ReadAllText(Local(n)));
        }finally{tmp.Delete(true);}
    }
    [Fact] public void RejectRollbackTamperingAndWrongKey(){
        using var key=RSA.Create(2048);
        using var actual=DesktopRelease.Publisher();
        var text=Manifest(key,[1,2]);
        Assert.Throws<InvalidDataException>(()=>DesktopRelease.Read(text,115,key));
        Assert.Throws<InvalidDataException>(()=>DesktopRelease.Read(text,116,key));
        Assert.Throws<CryptographicException>(()=>DesktopRelease.Read(text.Replace("|115|","|116|"),114,key));
        Assert.Throws<CryptographicException>(()=>DesktopRelease.Read(text,114,actual));
        Assert.Throws<InvalidDataException>(()=>DesktopRelease.Read(text+"|https://example.invalid",114,key));
    }
    private static string Api(RSA key,string manifest,bool automatic){
        var signature=Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes("3TViewer-install-on-close-v1|"+manifest),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        var mode=automatic?$"<mandatory mode='2'>true</mandatory><installSignature>{signature}</installSignature>":"<mandatory mode='0'>false</mandatory>";
        var revision=manifest.Split('|')[1];
        return $"<item><version>1.0.0.{revision}</version><url>https://3tview.ezsoft.vn/updates/3TViewer-Setup-preview{revision}.exe</url>{mode}<manifest>{manifest}</manifest></item>";
    }
    private sealed class Feed(string manifest,byte[] package,string? api=null):HttpMessageHandler{
        public int Downloads;
        public List<string> Requests {get;}=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            Assert.Equal("https",request.RequestUri!.Scheme);
            Assert.Equal("3tview.ezsoft.vn",request.RequestUri.Host);
            Requests.Add(request.RequestUri.AbsolutePath);
            if(request.RequestUri.AbsolutePath.StartsWith("/api/Plugin/"))
                return Task.FromResult(api==null?new HttpResponseMessage(HttpStatusCode.NotFound):
                    new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(api)});
            if(request.RequestUri.AbsolutePath=="/updates/latest.txt")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(manifest)});
            Assert.Equal(api?.Contains("<zipManifest>")==true ? "/updates/3TViewer-Update-preview157.zip" :
                "/updates/3TViewer-Setup-preview115.exe",request.RequestUri.AbsolutePath);
            Downloads++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(package)});
        }
    }
    [Theory][InlineData(true)][InlineData(false)]
    public async Task StartupAndManualCheckUseSeparateRoutes(bool automatic){
        using var key=RSA.Create(2048);
        byte[] data=[1,2,3,4];
        var manifest=Manifest(key,data);
        var feed=new Feed(manifest,data,Api(key,manifest,automatic));
        using var service=new DesktopUpdates(114,feed);
        var dir=Directory.CreateTempSubdirectory("3tv-api-");
        try{
            var result=await service.FetchAsync(dir.FullName,key,()=>true,default,automatic);
            Assert.True(result.HasValue);
            Assert.Equal(automatic,result.Value.Release.InstallOnClose);
            Assert.Equal(new[]{automatic?"/api/Plugin/Force_Download":"/api/Plugin/Update_Check","/updates/3TViewer-Setup-preview115.exe"},feed.Requests);
            Assert.Null(DesktopRelease.ReadApi(Api(key,manifest,automatic),116,key,automatic));
        }finally{foreach(var file in dir.GetFiles())file.Delete();dir.Delete();}
    }
    [Fact] public async Task ApiRejectsWrongPolicyOrMetadataWithoutLegacyFallback(){
        using var key=RSA.Create(2048);
        var manifest=Manifest(key,[1,2]);
        var xml=Api(key,manifest,true);
        using var other=RSA.Create(2048);
        foreach(var invalid in new[]{Api(other,manifest,true),Api(key,manifest,false),xml.Replace("3tview.ezsoft.vn","example.invalid"),
            xml.Replace("1.0.0.115","1.0.0.116"),"<!DOCTYPE item [<!ENTITY a 'b'>]>"+xml}){
            var feed=new Feed(manifest,[1,2],invalid);
            using var service=new DesktopUpdates(114,feed);
            var error=await Record.ExceptionAsync(()=>service.FetchAsync(Path.GetTempPath(),key,()=>true,default,true));
            Assert.True(error is InvalidDataException or CryptographicException or System.Xml.XmlException);
            Assert.Single(feed.Requests);
        }
    }
    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public async Task OffersRequireConsentBeforeDownloadOrCacheReuse(bool accept,bool cached){
        using var key=RSA.Create(2048);
        byte[] data=[5,7,9];
        var manifest=Manifest(key,data,157);
        var body=$"3TViewer-win-x64-zip-v1|157|{data.Length}|{Convert.ToHexString(SHA256.HashData(data))}";
        var zip=body+"|"+Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes(body),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        var xml=Api(key,manifest,false).Replace("</item>","<zipManifest>"+zip+"</zipManifest></item>");
        var feed=new Feed(manifest,data,xml);
        using var service=new DesktopUpdates(156,feed);
        var dir=Directory.CreateTempSubdirectory("3tv-consent-");
        try{
            var path=Path.Combine(dir.FullName,"3TViewer-Update-preview157.zip");
            if(cached)File.WriteAllBytes(path,data);
            int prompts=0;
            bool Ask(int revision){
                Assert.Equal(157,revision);
                Assert.Equal(0,feed.Downloads);
                prompts++;
                return accept;
            }
            Assert.Null(await service.FetchOfferAsync(dir.FullName,key,()=>false,default,Ask));
            Assert.Empty(feed.Requests);
            for(int i=0;i<2;i++){
                var result=await service.FetchOfferAsync(dir.FullName,key,()=>true,default,Ask);
                Assert.Equal(accept,result.HasValue);
                if(accept)Assert.Equal(path,result!.Value.Path);
            }
            Assert.Equal("/api/Plugin/Update_Check",feed.Requests[0]);
            Assert.Equal(1,prompts);
            Assert.Equal(accept && !cached?1:0,feed.Downloads);
            Assert.Equal(cached || accept,File.Exists(path));
            if(!accept){
                Assert.Single(feed.Requests);
                using var nextRun=new DesktopUpdates(156,new Feed(manifest,data,xml));
                Assert.Null(await nextRun.FetchOfferAsync(dir.FullName,key,()=>true,default,Ask));
                Assert.Equal(2,prompts);
            }
        }finally{dir.Delete(true);}
    }
    [Fact] public async Task ActiveSessionDefersCheckAndInstall(){
        var feed=new Feed("",[]);
        using var service=new DesktopUpdates(114,feed);
        Assert.False(await service.CheckAsync(()=>false));
        Assert.False(service.RequestInstall(()=>false));
        Assert.Empty(feed.Requests);
    }
    [Theory][InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)]
    public async Task VerifyBeforeStagingAndReuseOnlyValidCache(int mode){
        using var key=RSA.Create(2048);
        byte[] data=[7,8,9];
        var feed=new Feed(Manifest(key,data),mode switch{1=>[7,8,0],2=>[7,8],_=>data});
        using var service=new DesktopUpdates(mode==3?115:114,feed);
        var dir=Directory.CreateTempSubdirectory("3tv-update-test-");
        try{
            var task=service.FetchAsync(dir.FullName,key,()=>true,default);
            if(mode is 1 or 2){
                await Assert.ThrowsAsync<InvalidDataException>(()=>task);
                Assert.Empty(dir.GetFiles());
            }else if(mode==3){
                Assert.Null(await task);Assert.Equal(0,feed.Downloads);
            }else{
                var update=await task;
                Assert.True(update.HasValue);
                Assert.False(update.Value.Release.InstallOnClose);
                var path=update.Value.Path;
                Assert.Equal(data,File.ReadAllBytes(path));
                await service.FetchAsync(dir.FullName,key,()=>true,default);
                Assert.Equal(1,feed.Downloads);
                File.WriteAllBytes(path,[7,8,0]);
                await service.FetchAsync(dir.FullName,key,()=>true,default);
                Assert.Equal(2,feed.Downloads);
                Assert.Equal(data,File.ReadAllBytes(path));
            }
        }finally{foreach(var file in dir.GetFiles())file.Delete();dir.Delete();}
    }
}
