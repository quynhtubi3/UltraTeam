using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ThreeTView.Desktop.Services;
using ThreeTView.Endpoint;

internal static class Program
{
    static byte[] Challenge(string id,string device) =>
        Encoding.UTF8.GetBytes(string.Join("\0","NovaRemote.Desktop.Enroll.v1",id,Convert.ToBase64String(new byte[32]),device));

    static int Main(string[] args)
    {
#if NETFRAMEWORK
        if(args is ["--worker",var binary])return WorkerTests.Run(binary).GetAwaiter().GetResult();
        if(args is ["--probe-service"])
        {
            using var probe=new EnrollmentClient(ThreeTView.Win7.PlatformChecks.PublicProfile());
            try
            {
                bool health=probe.ProbeHealthAsync(default).GetAwaiter().GetResult();
                Console.WriteLine("HTTPS="+health);
                if(!health)return 6;
                bool wss=probe.ProbeWebSocketAsync(default).GetAwaiter().GetResult();
                Console.WriteLine("WSS="+wss);
                return wss ? 0 : 6;
            }
            catch(Exception ex)
            {
                Console.WriteLine(probe.CertificateFailure??ConnectionFailure.Classify(ex));
                return 7;
            }
        }
        if(IntPtr.Size!=4 || args.Length!=1 || !Guid.TryParseExact(args[0],"N",out _))return 2;
        UpgradeTests.Run().GetAwaiter().GetResult();
        string folder=Path.Combine(Path.GetTempPath(),"3TViewer-Interop-"+args[0]);
        using var client=new EnrollmentClient(new ServiceProfile("wss://test.invalid/ws",new string('B',64)));
        var docs=File.ReadAllLines(Path.Combine(folder,"endpoint.txt"));
        if(!EndpointBootstrap.TryVerify(docs[0],docs[1],DateTimeOffset.UtcNow,out _,out _))return 3;
        if(EndpointBootstrap.TryVerify(docs[0],docs[2],DateTimeOffset.UtcNow,out _,out _))return 4;
        if(EndpointBootstrap.TryVerify(docs[0],docs[1],DateTimeOffset.UtcNow.AddDays(1),out _,out _))return 5;
        foreach(string name in new[]{"modern","legacy"})
        {
            var store=new LocalStore(Path.Combine(folder,name));
            using var identity=new DeviceIdentity(store);
            var proof=identity.Sign(args[0],Convert.ToBase64String(Challenge(args[0],identity.DeviceId)));
            File.WriteAllLines(Path.Combine(folder,name+".txt"),new[]{identity.DeviceId,identity.PublicKey,proof});
        }
#else
        if(args.Length!=1 || IntPtr.Size!=8)return 2;
        var id=Guid.NewGuid().ToString("N");
        var folder=Path.Combine(Path.GetTempPath(),"3TViewer-Interop-"+id);
        if(Directory.Exists(folder))return 3;
        var fixture=new LocalStore(folder);
        try
        {
            var now=DateTimeOffset.UtcNow;
            using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var endpoint=new EndpointPayload("wss://test.invalid/ws",[new string('A',64)],"staging",now.AddMinutes(-1),now.AddHours(1),1);
            File.WriteAllLines(Path.Combine(folder,"endpoint.txt"),new[]{
                EndpointBootstrap.Sign(endpoint,signer),
                Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()),
                Convert.ToBase64String(other.ExportSubjectPublicKeyInfo())});
            using var original=new DeviceIdentity(new LocalStore(Path.Combine(folder,"modern")));
            using var child=Process.Start(new ProcessStartInfo(args[0],id){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})!;
            if(!child.WaitForExit(30000))throw new TimeoutException();
            if(child.ExitCode!=0)throw new InvalidDataException("x86 check failed "+child.ExitCode);
            Console.Write(child.StandardOutput.ReadToEnd());
            foreach(string name in new[]{"modern","legacy"})
            {
                var lines=File.ReadAllLines(Path.Combine(folder,name+".txt"));
                using var identity=new DeviceIdentity(new LocalStore(Path.Combine(folder,name)));
                if(identity.PublicKey!=lines[1] || identity.DeviceId!=lines[0] || (name=="modern" && identity.DeviceId!=original.DeviceId))
                    throw new InvalidDataException("Identity mismatch");
                using var verifier=ECDsa.Create();
                verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(lines[1]),out _);
                if(!verifier.VerifyData(Challenge(id,identity.DeviceId),Convert.FromBase64String(lines[2]),HashAlgorithmName.SHA256))
                    throw new InvalidDataException("Proof rejected");
            }
            Console.WriteLine("INTEROP_OK x64->x86 x86->x64 PINNED_ENDPOINT_OK WRONG_SIGNER_REJECTED EXPIRED_REJECTED");
        }
        finally
        {
            foreach(var name in new[]{"modern","legacy"}){
                var sub=Path.Combine(folder,name);
                File.Delete(Path.Combine(sub,"identity.dpapi"));
                if(Directory.Exists(sub))Directory.Delete(sub);
                File.Delete(Path.Combine(folder,name+".txt"));
            }
            File.Delete(Path.Combine(folder,"endpoint.txt"));
            Directory.Delete(folder);
        }
#endif
        return 0;
    }
}
