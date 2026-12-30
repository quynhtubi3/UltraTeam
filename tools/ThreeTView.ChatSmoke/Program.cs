using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using ThreeTView.Signaling;

// Explicit, visible, same-machine diagnostic. No automatic connection or approval.
if(args.Length!=1 || args[0]!="--launch-local"){
    Console.WriteLine("Build native Release first, then run this tool with --launch-local. Opens two separate WPF processes for MANUAL approval. No physical LAN/Internet acceptance.");return;
}
var repo=new DirectoryInfo(Directory.GetCurrentDirectory());
while(repo is not null && !File.Exists(Path.Combine(repo.FullName,"AGENTS.md")))repo=repo.Parent;
if(repo is null)throw new InvalidOperationException("Run inside the repository.");
var dotnet=Path.Combine(repo.FullName,".tools","dotnet10","dotnet.exe");
var app=Path.Combine(repo.FullName,"desktop","ThreeTView.Desktop","bin","Release","netcoreapp3.1","3TViewer.dll");
var signaling=Path.Combine(repo.FullName,"server","ThreeTView.Signaling","bin","Release","net10.0","ThreeTView.Signaling.dll");
if(!File.Exists(dotnet))dotnet="dotnet";
if(!File.Exists(app)||!File.Exists(signaling))throw new InvalidOperationException("Build desktop and signaling Release first.");
var root=Path.Combine(repo.FullName,"artifacts","desktop","chat-manual-"+Guid.NewGuid().ToString("N"));
Provision.Create(root); // Existing scoped certificate + restricted ACL implementation.
var config=Path.Combine(root,"server.json");
int port;using(var listener=new TcpListener(IPAddress.Loopback,0)){listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;}
var settings=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(config),ThreeTView.Signaling.Json.Options)!;
File.WriteAllText(config,JsonSerializer.Serialize(settings with{Port=port,EnableDesktopEnrollment=true,AllowLegacyCredentials=false,StateDirectory=Path.Combine(root,"state")},ThreeTView.Signaling.Json.Options));
using var host=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"host.json")));
var profile=new ServiceProfile($"wss://localhost:{port}/ws",host.RootElement.GetProperty("certificateSha256").GetString()!,Path.Combine(root,"root.cer"),true);
foreach(var name in new[]{"host-client","viewer-client"})new LocalStore(Path.Combine(root,name)).Write("service-profile.json",JsonSerializer.SerializeToUtf8Bytes(profile,EnrollmentClient.Json));
Process Launch(string dll,string? client=null){
    var start=new ProcessStartInfo(dotnet){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    start.ArgumentList.Add(dll);
    if(client is null)start.Environment["NOVA_SIGNAL_CONFIG"]=config;
    else{start.ArgumentList.Add("--diagnostic-profile");start.ArgumentList.Add(Path.Combine(root,client));}
    var process=Process.Start(start)??throw new IOException("Cannot launch diagnostic process.");
    process.OutputDataReceived+=(_,_)=>{};process.ErrorDataReceived+=(_,_)=>{};process.BeginOutputReadLine();process.BeginErrorReadLine();return process;
}
var children=new List<Process>();
try{
    var server=Launch(signaling);children.Add(server);await Task.Delay(1500);
    if(server.HasExited)throw new IOException("Diagnostic signaling exited; no existing server was changed.");
    var a=Launch(app,"host-client");children.Add(a);var b=Launch(app,"viewer-client");children.Add(b);
    await TestWindows.Position(a,"3TView — CHAT TEST: Host",20);
    await TestWindows.Position(b,"3TView — CHAT TEST: Viewer",740);
    File.WriteAllText(Path.Combine(root,"processes.json"),JsonSerializer.Serialize(new{root,server=server.Id,host=a.Id,viewer=b.Id,started=DateTimeOffset.UtcNow}));
    Console.WriteLine($"CHAT_MANUAL_READY root={root} host_pid={a.Id} viewer_pid={b.Id}");
    Console.WriteLine("Operator: connect using the credentials visible in these TEST windows, enable chat in the Host request, manually approve VIEW ONLY, then exchange text. Do not send credentials to support/chat.");
    Console.WriteLine("No host approved, no desktop captured by this tool. Test windows close after 15 minutes. Close both to end early.");
    var until=DateTimeOffset.UtcNow.AddMinutes(15);
    while(DateTimeOffset.UtcNow<until&&!server.HasExited&&(!a.HasExited||!b.HasExited))await Task.Delay(500);
}finally{
    // Only the exact Process instances launched above; no name-based termination.
    foreach(var process in children.AsEnumerable().Reverse()){
        try{if(!process.HasExited){process.CloseMainWindow();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(7));try{await process.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException){if(!process.HasExited){process.Kill();await process.WaitForExitAsync();}}}}finally{process.Dispose();}
    }
    Console.WriteLine("CHAT_MANUAL_STOPPED. Protected diagnostics retained locally; never transfer this directory.");
}
static class TestWindows {
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SetWindowText(nint window,string text);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    public static async Task Position(Process process,string title,int left){
        for(int i=0;i<60;i++){
            if(process.HasExited)return;process.Refresh();var handle=process.MainWindowHandle;
            if(handle!=0){SetWindowText(handle,title);SetWindowPos(handle,0,left,70,700,500,0x14);return;}
            await Task.Delay(100);
        }
    }
}
