using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using ThreeTView.Desktop.Services;

// Run against a freshly provisioned loopback fixture, never an installed profile.
if(Environment.Version.Major!=3 || Environment.Version.Minor!=1)
    throw new InvalidOperationException("Expected .NET Core 3.1");
var server=Path.GetFullPath("server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll");
if(!File.Exists(server))throw new FileNotFoundException("Build the Release signaling project first");
var root=Path.Combine(Path.GetTempPath(),"Viewer31-"+Guid.NewGuid().ToString("N"));
Process Start(bool provision) {
    var start=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    start.ArgumentList.Add(server);
    if(provision){
        start.ArgumentList.Add("--provision");
        start.ArgumentList.Add(root);
    }else start.Environment["NOVA_SIGNAL_CONFIG"]=Path.Combine(root,"server.json");
    var process=Process.Start(start)??throw new IOException("Could not start local fixture");
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();
    return process;
}
try {
    using(var provision=Start(true)){
        if(!provision.WaitForExit(30000)){provision.Kill();provision.WaitForExit();throw new TimeoutException();}
        if(provision.ExitCode!=0)throw new IOException("Local provisioning failed");
    }
    var config=Path.Combine(root,"server.json");
    var settings=JsonNode.Parse(File.ReadAllText(config))!;
    var listener=new TcpListener(IPAddress.Loopback,0);
    listener.Start();
    var port=((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    settings["port"]=port;
    settings["enableDesktopEnrollment"]=true;
    settings["allowLegacyCredentials"]=false;
    settings["stateDirectory"]=Path.Combine(root,"state");
    File.WriteAllText(config,settings.ToJsonString());
    var pin=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"host.json")))!["certificateSha256"]!.GetValue<string>();
    var profile=new ServiceProfile($"wss://localhost:{port}/ws",pin,Path.Combine(root,"root.cer"),true);
    using var serverProcess=Start(false);
    try {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token=timeout.Token;
        while(true){
            if(serverProcess.HasExited)throw new IOException("Local server stopped");
            using var probe=new TcpClient();
            try{await probe.ConnectAsync(IPAddress.Loopback,port);break;}
            catch(SocketException){await Task.Delay(150,token);}
        }
        var store=new LocalStore(Path.Combine(root,"device"));
        using var first=new DeviceIdentity(store);
        using var second=new DeviceIdentity(store);
        if(first.DeviceId!=second.DeviceId)throw new IOException("Device identity changed");
        using var client=new EnrollmentClient(profile);
        var enrollment=await client.ActivateAsync(first,token);
        await client.RenewApplicationAsync(enrollment,token);
        Console.WriteLine($"PASS .NET {Environment.Version}: identity, local TLS, registration and renewal");
        async Task Reject(ServiceProfile invalid,string expected) {
            using var test=new EnrollmentClient(invalid);
            try{await test.ActivateAsync(second,token);}
            catch(HttpRequestException) when(test.CertificateFailure==expected){Console.WriteLine("PASS reject "+expected);return;}
            throw new InvalidOperationException("Expected rejection "+expected);
        }
        await Reject(profile with {CertificateSha256=new string('0',64)},"tls-pin");
        await Reject(profile with {TrustedRootFile=null},"tls-chain");
    }finally{
        if(!serverProcess.HasExited){serverProcess.Kill();serverProcess.WaitForExit();}
    }
}finally{
    if(Directory.Exists(root))Directory.Delete(root,true);
}
