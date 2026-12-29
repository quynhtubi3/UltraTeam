using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace ThreeTView.Desktop.Services;

internal sealed record DesktopRelease(int Revision, long Size, string Hash)
{
    // Both the location and the signed domain must match the running app.
    // A missing x86 feed must never fall back to an x64 installer or ZIP.
    internal static string Feed => Environment.Is64BitProcess ? "https://3tview.ezsoft.vn/updates/" : "https://3tview.ezsoft.vn/updates/win-x86/";
    private static string Platform => Environment.Is64BitProcess ? "win-x64" : "win-x86";
    internal const string Modulus="obTQUCrzFzin3yBqCxEn1RYWKOz15axpti34UnV1r8yzXAndt6fn0cVmTWT1MWZNgnqF66Pa1rNt70yUml0S+1NTfsM7qMVpdALT9ViDEOCmj0g3HBsAhax70JD60NKjpinug/pH8dhRCgFSEE6M19vJ25lNe+s+DfQOJ3riDsEKQlKPCQf97if3y4uE/ckK9G2Q1G9fkQfT6w0xLhJlSSsUaWLyR3T1kY5zsVNSmJnVYkd/WEUTafVG/SpVwEy+mlH7C5vL+sPVi7tt1nZyasz7ahmJwhhJnDeFaRKNRSOZzJe2QtiBnH+vihBK5Vziz3isE/dURz0zKYL10wBxy4JKMNblVOjTSIlB+AuHElpPWPKAOX0RF+WmcKL3zo58a95tGWgt1/Gg0Go798R4iGhNOSz4CDyLEjACtP7GWXqhbMi7mt9NOAO7GBSgGsbH+8ojQykk8NAvR0F9LHmzdhe7pp/49o59pd2+RTxcbbbrEmq2DiRRfKCZ+uX4pHoJ";
    internal string? ZipManifest {get;init;}
    internal string FileName => ZipManifest!=null ? $"3TViewer-Update-preview{Revision}.zip" : $"3TViewer-Setup-preview{Revision}.exe";
    internal bool InstallOnClose {get;init;}
    internal static DesktopRelease? ReadApi(string xml,int current,RSA publisher,bool automatic){
        using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4096
        });
        var item=XDocument.Load(reader).Root;
        if(item?.Name!="item")throw new InvalidDataException("Invalid release item");
        XElement Field(string name)=>item.Elements(name).Single();
        var signed=Field("manifest").Value;
        var release=Read(signed,0,publisher);
        var mode=Field("mandatory");
        if(Field("version").Value!=$"1.0.0.{release.Revision}" ||
           Field("url").Value!=Feed+release.FileName ||
           mode.Attribute("mode")?.Value!=(automatic?"2":"0") || mode.Value!=(automatic?"true":"false"))
            throw new InvalidDataException("Inconsistent release item");
        // The publisher explicitly signs automatic installation separately from
        // the legacy download. Neither URLs nor command lines are taken from XML.
        if(automatic && !publisher.VerifyData(Encoding.ASCII.GetBytes("3TViewer-install-on-close-v1|"+signed),
            Convert.FromBase64String(Field("installSignature").Value),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
            throw new CryptographicException("Untrusted install policy");
        if(item.Element("zipManifest")!=null){
            var zip=ReadZip(Field("zipManifest").Value,0,publisher);
            if(zip.Revision!=release.Revision)throw new InvalidDataException("ZIP version mismatch");
            release=zip;
        }
        return release.Revision>current ? release with {InstallOnClose=automatic} : null;
    }
    internal static RSA Publisher(){
        var rsa=RSA.Create();
        rsa.ImportParameters(new RSAParameters{Modulus=Convert.FromBase64String(Modulus),Exponent=[1,0,1]});
        return rsa;
    }

    internal static DesktopRelease Read(string text,int current,RSA publisher)=>
        Parse(text,current,publisher,$"3TViewer-{Platform}-preview-v1");
    internal static DesktopRelease ReadZip(string text,int current,RSA publisher)=>
        Parse(text,current,publisher,$"3TViewer-{Platform}-zip-v1") with {ZipManifest=text};
    private static DesktopRelease Parse(string text,int current,RSA publisher,string domain){
        var fields=text.TrimEnd('\r','\n').Split('|');
        if(text.Length>2048 || fields.Length!=5 || fields[0]!=domain ||
           !int.TryParse(fields[1],out var revision) || revision<=current || revision>65535 ||
           !long.TryParse(fields[2],out var size) || size is <1 or >268435456 ||
           fields[3].Length!=64 || !fields[3].All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid or older update");
        var signed=Encoding.ASCII.GetBytes(string.Join("|",fields,0,4));
        if(!publisher.VerifyData(signed,Convert.FromBase64String(fields[4]),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
            throw new CryptographicException("Untrusted update");
        return new(revision,size,fields[3]);
    }
    internal bool Matches(Stream content) => content.Length==Size &&
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(content),Convert.FromHexString(Hash));
}

// Installed per-user copies only. No update service, credentials, redirect or arbitrary URL.
internal sealed class DesktopUpdates : IDisposable
{
    private readonly CancellationTokenSource lifetime=new();
    private readonly string cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"3TViewerUpdates");
    private readonly HttpClient client;
    private readonly int current;
    private (DesktopRelease Release,string Path)? pending;
    internal DesktopUpdates(int revision,HttpMessageHandler handler){
        current=revision;
        client=new(handler){BaseAddress=new Uri(DesktopRelease.Feed),Timeout=TimeSpan.FromMinutes(5)};
    }
    internal static DesktopUpdates? Start(Func<bool> idle,Func<int,bool> confirm,Action<string> notify,Action restart){
        try{
            if(!Installed())return null;
            var service=new DesktopUpdates(FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FilePrivatePart,
                new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
            service.confirm=confirm;
            service.notify=notify;
            service.RestartWhenIdle=restart;
            _=service.PollAsync(idle);
            return service;
        }catch(Exception ex){Trace.WriteLine("Update startup: "+ex.GetType().Name);return null;}
    }
    internal static string? Installation(){
        using var identity=WindowsIdentity.GetCurrent();
        if(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))return null;
        const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\{BFF493CF-1254-4E79-82AA-DAA150B4D3F1}_is1";
        return Registry.GetValue(key,"InstallLocation",null) is string dir && Path.IsPathFullyQualified(dir)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) : null;
    }
    private static bool Installed(){
        return Installation() is string dir && string.Equals(Path.Combine(dir,"3TViewer.exe"),Environment.ProcessPath,StringComparison.OrdinalIgnoreCase);
    }
    private Func<int,bool> confirm=_=>false;
    private Action<string> notify=_=>{};
    private bool deferred;
    private string? acceptedManifest;
    private bool checking,installRequested;
    internal bool RequestInstall(Func<bool> idle){
        if(pending is not {} update || acceptedManifest is null || update.Release.ZipManifest!=acceptedManifest || !idle() || lifetime.IsCancellationRequested)return false;
        return installRequested=true;
    }
    internal Action? RestartWhenIdle {get;set;}
    private async Task PollAsync(Func<bool> idle){
        var token=lifetime.Token;
        var delay=TimeSpan.FromSeconds(3);
        try{
            while(!token.IsCancellationRequested && pending is null && !deferred){
                await Task.Delay(delay,token);
                if(checking || !idle()){delay=TimeSpan.FromSeconds(10);continue;}
                var checkedFeed=await CheckAsync(idle);
                delay=!idle()?TimeSpan.FromSeconds(10):
                    checkedFeed?TimeSpan.FromMinutes(30):TimeSpan.FromMinutes(5);
            }
            if(pending is null || deferred)return;
            while(!token.IsCancellationRequested){
                if(RequestInstall(idle)){
                    notify("Đang cập nhật…");
                    RestartWhenIdle?.Invoke();
                    return;
                }
                notify("Chờ hết phiên…");
                await Task.Delay(1000,token);
            }
        }catch(Exception ex){if(!token.IsCancellationRequested)Trace.WriteLine("Update paused: "+ex.GetType().Name);}
    }
    internal async Task<bool> CheckAsync(Func<bool> idle){
        if(deferred || checking || pending!=null || lifetime.IsCancellationRequested)return false;
        if(!idle())return false;
        checking=true;
        var token=lifetime.Token;
        try{
            using var publisher=DesktopRelease.Publisher();
            var result=await FetchOfferAsync(cache,publisher,idle,token,confirm);
            if(result==null && !deferred && !idle())return false;
            if(token.IsCancellationRequested)return false;
            pending=result;
            return true;
        }catch(Exception ex){
            if(!token.IsCancellationRequested){
                Trace.WriteLine("Update check: "+ex.GetType().Name);
                if(acceptedManifest!=null)notify("Sẽ thử lại");
            }
            return false;
        }finally{checking=false;}
    }

    private async Task<DesktopRelease?> ReadReleaseAsync(RSA publisher,bool automatic,CancellationToken token){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var operation=automatic?"Force_Download":"Update_Check";
        using var request=new HttpRequestMessage(HttpMethod.Get,
            Environment.Is64BitProcess?"/api/Plugin/"+operation:operation+".xml");
        request.Headers.CacheControl=new(){NoCache=true};
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,limit.Token);
        if(response.StatusCode!=System.Net.HttpStatusCode.NotFound){
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(4096,limit.Token);
            return DesktopRelease.ReadApi(await response.Content.ReadAsStringAsync(limit.Token),current,publisher,automatic);
        }
        if(!Environment.Is64BitProcess)return null;
        // A server without the API still supplies the signed, interactive feed.
        using var legacy=new HttpRequestMessage(HttpMethod.Get,"latest.txt");
        legacy.Headers.CacheControl=new(){NoCache=true};
        using var fallback=await client.SendAsync(legacy,HttpCompletionOption.ResponseHeadersRead,limit.Token);
        fallback.EnsureSuccessStatusCode();
        await fallback.Content.LoadIntoBufferAsync(2048,limit.Token);
        var release=DesktopRelease.Read(await fallback.Content.ReadAsStringAsync(limit.Token),0,publisher);
        return release.Revision>current?release:null;
    }
    internal async Task<(DesktopRelease Release,string Path)?> FetchAsync(string root,RSA publisher,Func<bool> idle,CancellationToken token,bool automatic=false){
        var release=await ReadReleaseAsync(publisher,automatic,token);
        if(release==null || (current>=120 && release.ZipManifest==null))return null;
        return await DownloadAsync(root,release,idle,token);
    }

    // Ask before using even a previously cached ZIP. Consent lasts for one
    // exact signed package in this process and never follows a newer release.
    internal async Task<(DesktopRelease Release,string Path)?> FetchOfferAsync(string root,RSA publisher,
        Func<bool> idle,CancellationToken token,Func<int,bool> ask){
        if(deferred || !idle())return null;
        var release=await ReadReleaseAsync(publisher,false,token);
        token.ThrowIfCancellationRequested();
        if(release?.ZipManifest is not string manifest || !idle())return null;
        if(acceptedManifest!=manifest){
            acceptedManifest=null;
            if(!ask(release.Revision)){
                deferred=true;
                return null;
            }
            acceptedManifest=manifest;
        }
        token.ThrowIfCancellationRequested();
        notify("Đang tải…");
        return await DownloadAsync(root,release,idle,token);
    }

    private async Task<(DesktopRelease Release,string Path)> DownloadAsync(string root,DesktopRelease release,
        Func<bool> idle,CancellationToken token){
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMinutes(5));
        var ct=budget.Token;
        Directory.CreateDirectory(root);
        var target=Path.Combine(root,release.FileName);
        if(File.Exists(target) && await Task.Run(()=>Valid(target,release),ct))return (release,target);
        async Task WaitIdle(){
            while(!idle()){
                await Task.Delay(2000,ct);
            }
        }
        await WaitIdle();
        using var package=await client.GetAsync(release.FileName,HttpCompletionOption.ResponseHeadersRead,ct);
        package.EnsureSuccessStatusCode();
        if(package.Content.Headers.ContentLength is long length && length!=release.Size)throw new InvalidDataException();
        var temp=target+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            await using(var stream=await package.Content.ReadAsStreamAsync(ct))
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                var buffer=new byte[65536];
                long total=0;
                while(true){
                    await WaitIdle();
                    var read=await stream.ReadAsync(buffer,ct);
                    if(read==0)break;
                    if((total+=read)>release.Size)throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0,read),ct);
                }
            }
            if(!await Task.Run(()=>Valid(temp,release),ct))throw new InvalidDataException();
            File.Move(temp,target,true);
            return (release,target);
        }finally{File.Delete(temp);}
    }
    private static bool Valid(string path,DesktopRelease release){
        using var file=File.OpenRead(path);
        return release.Matches(file);
    }
    internal void InstallOnExit(){
        lifetime.Cancel();
        if(!installRequested || acceptedManifest is null || pending is not {} update ||
            update.Release.ZipManifest!=acceptedManifest)return;
        try{
            if(!Installed())return;
            using var file=File.OpenRead(update.Path);
            if(!update.Release.Matches(file))return;
            ZipUpdate.Launch(update.Release,file,true);
        }catch(Exception ex){Trace.WriteLine("Update deferred: "+ex.GetType().Name);}
    }
    public void Dispose(){lifetime.Cancel();client.Dispose();lifetime.Dispose();}
}
