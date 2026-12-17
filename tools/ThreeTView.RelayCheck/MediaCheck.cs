using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeTView.Signaling;

namespace ThreeTView.TurnCheck;

// Local diagnostic. The native worker receives only ephemeral TURN credentials
// for its two peers through an anonymous pipe. It cannot read the config via argv.
internal static class MediaCheck {
    private static void PrintTrace(int port,string value) {
        if(!value.StartsWith($"{port}=",StringComparison.Ordinal) ||
           value[(value.IndexOf('=')+1)..].Split(',') is not [var step,var sent,var response,var os] ||
           !uint.TryParse(step,out var phase) || phase is 0 or >5 ||
           !uint.TryParse(sent,out var count) || count>100 ||
           !uint.TryParse(response,out var reply) || reply>699 ||
           !uint.TryParse(os,out var error))return;
        string state=phase switch{1=>"init",2=>"socket",3=>"connect",4=>"handshake",_=>"tls-ready"};
        Console.WriteLine($"TLS_TRACE port={port} state={state} allocate_count={count} last_reply={reply} os=0x{error:X8}");
    }
    internal static async Task<int> RunAsync(IExternalIceIssuer issuer) {
        string stage="verify-worker";
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var ct=timeout.Token;
        try {
            string path=Path.Combine(AppContext.BaseDirectory,"ThreeTView.RelayMedia.exe");
            string? pin=typeof(MediaCheck).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .SingleOrDefault(a=>a.Key=="MediaProbeSha256")?.Value;
            using var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            var digest=await SHA256.HashDataAsync(locked,ct);
            if(pin is not {Length:64} || !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(pin),digest))throw new InvalidDataException();
            var input=new List<string>();
            foreach(int port in new[]{443,5349}) {
                stage=$"grant-{port}";
                var grant=await issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(2),ct);
                var server=grant.TlsServers.Select(s=>JsonSerializer.SerializeToElement(s)).Single(s=>
                    s.GetProperty("url").GetString()==$"turns:turn.cloudflare.com:{port}?transport=tcp");
                foreach(string key in new[]{"username","password"}) {
                    var value=server.GetProperty(key).GetString();
                    if(value is not {Length:>0 and <=512} || value.Any(c=>c<'!' || c>'~')) throw new InvalidDataException();
                    input.Add(value);
                }
            }
            stage="worker";
            using var worker=new Process {StartInfo=new ProcessStartInfo(path,"--tls-media"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=AppContext.BaseDirectory,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardInputEncoding=new UTF8Encoding(false)
            }};
            if(!worker.Start())throw new InvalidOperationException();
            try {
                var output=worker.StandardOutput.ReadLineAsync(ct);
                var drain=worker.StandardError.BaseStream.CopyToAsync(Stream.Null,ct);
                foreach(var line in input)await worker.StandardInput.WriteLineAsync(line.AsMemory(),ct);
                worker.StandardInput.Close();
                await worker.WaitForExitAsync(ct);
                await drain;
                string? report=await output;
                if(worker.ExitCode==0 && report=="VIDEO_OK frames=150 relay=both reverse=ok") {
                    Console.WriteLine("TURN_TLS_VIDEO_OK frames=150/150 reverse=ok ports=443,5349");
                    return 0;
                }
                foreach(string reason in new[]{"start","routes","allocate443","allocate5349","ice-dtls","verify-route","reverse","h264"})
                    if(report?.StartsWith($"VIDEO_FAILED stage={reason} ",StringComparison.Ordinal)==true)stage=reason;
                if(report?.Split(' ') is [_,_,_,_,var left,var right]) {
                    PrintTrace(443,left);
                    PrintTrace(5349,right);
                }
                if(stage=="h264" && report?.Split(' ') is [_,_,var count,var invalid,..] &&
                   count.StartsWith("frames=",StringComparison.Ordinal) && int.TryParse(count[7..],out var received) &&
                   received is >=0 and <=150 && invalid is "invalid=0" or "invalid=1")
                    Console.WriteLine($"MEDIA_RECEIVED={received}/150 {invalid}");
            } finally {
                if(!worker.HasExited) {
                    worker.Kill();
                    worker.WaitForExit(3000);
                }
            }
        } catch(Exception) {
            // Never print provider responses, paths, child exceptions, SDP or secrets.
        }
        Console.WriteLine($"TURN_TLS_VIDEO_FAILED stage={stage} timeout={ct.IsCancellationRequested}");
        return 1;
    }
}
