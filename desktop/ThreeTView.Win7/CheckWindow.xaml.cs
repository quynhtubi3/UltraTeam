using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThreeTView.Desktop;
using ThreeTView.Desktop.Services;
using ThreeTView.Endpoint;

namespace ThreeTView.Win7;

internal static class PlatformChecks
{
#if WIN7_SESSION
    // Run the real worker without a profile, pipe, parent or device. Reaching
    // this exact rejection proves the OS loader resolved its static imports.
    internal static async Task<bool> Engine()
    {
        var folder=Path.Combine(AppContext.BaseDirectory,"engine");
        var start=new ProcessStartInfo(Path.Combine(folder,"3TViewer.Network.exe")){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,ErrorDialog=false,
            RedirectStandardError=true,RedirectStandardOutput=true
        };
        using var child=Process.Start(start);
        var errors=child.StandardError.ReadToEndAsync();
        var output=child.StandardOutput.ReadToEndAsync();
        if(!await Task.Run(()=>child.WaitForExit(12000))){
            if(!child.HasExited)child.Kill();
            return false;
        }
        await output;
        return child.ExitCode==2 && (await errors).Trim()=="NETWORK FAILED: Device configuration required";
    }
#endif
    internal static ServiceProfile PublicProfile()
    {
        using var data=typeof(PlatformChecks).Assembly.GetManifestResourceStream("Win7.public-profile.json");
        var profile=JsonSerializer.Deserialize<ServiceProfile>(data,EnrollmentClient.Json)
                    ?? throw new InvalidDataException();
        profile.Validate();
        if(profile.Development || profile.Environment!="production" || profile.Url!="wss://3tview.ezsoft.vn/ws")
            throw new InvalidDataException();
        return profile;
    }

    // Measure and render the actual login XAML in memory, never initialize
    // enrollment, load the user's profile, show an ID or start a worker.
    internal static bool RenderMain()
    {
        string unused=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        var window=new MainWindow(unused,false,false);
        var content=(FrameworkElement)window.Content;
        content.Measure(new Size(586,double.PositiveInfinity));
        int height=(int)Math.Ceiling(content.DesiredSize.Height);
        if(height<100 || height>2000)return false;
        content.Arrange(new Rect(0,0,586,height));
        content.UpdateLayout();
        var bitmap=new RenderTargetBitmap(586,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(content);
        var pixels=new int[586*height];
        bitmap.CopyPixels(pixels,586*4,0);
        return pixels.Count(pixel=>pixel!=0)>1000 && pixels.Any(pixel=>pixel!=pixels[0]);
    }

    internal static bool Identity()
    {
        using var service=new EnrollmentClient(PublicProfile());
        byte[] challenge=Guid.NewGuid().ToByteArray();
        using var first=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] privateKey=first.ExportPkcs8PrivateKey();
        byte[]? restored=null;
        try
        {
            var protectedKey=ProtectedData.Protect(privateKey,challenge,DataProtectionScope.CurrentUser);
            restored=ProtectedData.Unprotect(protectedKey,challenge,DataProtectionScope.CurrentUser);
            using var clone=ECDsa.Create();
            clone.ImportPkcs8PrivateKey(restored,out int read);
            byte[] publicKey=first.ExportSubjectPublicKeyInfo();
            if (read!=restored.Length || !publicKey.SequenceEqual(clone.ExportSubjectPublicKeyInfo()))return false;
            var now=DateTimeOffset.UtcNow;
            var payload=new EndpointPayload("wss://test.invalid/ws",[new string('A',64)],"staging",now.AddMinutes(-1),now.AddMinutes(5),1);
            var document=EndpointBootstrap.Sign(payload,clone);
            if(!EndpointBootstrap.TryVerify(document,Convert.ToBase64String(publicKey),now,out var verified,out _) ||
                verified?.Url!=payload.Url)return false;
            using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return !EndpointBootstrap.TryVerify(document,Convert.ToBase64String(other.ExportSubjectPublicKeyInfo()),now,out _,out _);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
            if(restored!=null)CryptographicOperations.ZeroMemory(restored);
        }
    }

    internal static bool Pipe()
    {
        using var pipe=Win7Platform.CreateLocalPipe("3TViewer-Probe-"+Guid.NewGuid().ToString("N"),4096);
        return pipe.GetAccessControl().AreAccessRulesProtected;
    }

    internal static async Task<(bool ok,string details)> Video()
    {
        var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Win7Media.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=AppContext.BaseDirectory,
            RedirectStandardOutput=true,RedirectStandardError=true,ErrorDialog=false
        };
        using var child=Process.Start(info);
        var output=child.StandardOutput.ReadToEndAsync();
        var errors=child.StandardError.ReadToEndAsync();
        if(!await Task.Run(()=>child.WaitForExit(20000)))
        {
            if(!child.HasExited)child.Kill();
            return (false,"MEDIA=TIMEOUT");
        }
        await errors;
        // Return only numeric counters, never raw library output, paths or device names.
        var counts=Regex.Match(await output,
            @"(?m)^SYNTHETIC_H264 encoded=([0-9]{1,2}) decoded=([0-9]{1,2}) bright=[0-9]{1,2} dark=[0-9]{1,2} colors=([0-9]{1,2})\r?$");
        if(!counts.Success || child.ExitCode!=0)
            return (false,$"MEDIA_EXIT=0x{child.ExitCode:X8}");
        int encoded=int.Parse(counts.Groups[1].Value);
        int decoded=int.Parse(counts.Groups[2].Value);
        int colors=int.Parse(counts.Groups[3].Value);
        return (encoded<=90 && decoded<=encoded && decoded>=30 && colors==decoded,
            $"MEDIA_INPUT=90 ENCODED={encoded} DECODED={decoded} COLORS={colors}");
    }
}

public partial class CheckWindow : Window
{
    private readonly CancellationTokenSource stop=new();
    private readonly List<string> results=new();
    private readonly TextBlock server,webSocket;

    public CheckWindow()
    {
        InitializeComponent();
        Icon=App.ProductIcon;
        var v=Environment.OSVersion.Version;
        var win=(v.Major,v.Minor) switch {
            (6,1)=>"7",(10,0) when v.Build>=22000=>"11",(10,0)=>"10",_=>$"{v.Major}.{v.Minor}"
        };
        Platform.Text=$"Windows {win} · Build {v.Build} · Hệ điều hành {(Environment.Is64BitOperatingSystem ? 64 : 32)}-bit · Ứng dụng x86";
        Add("Giao diện 3TViewer");
        Add("Danh tính và chữ ký");
        Add("Kênh nội bộ");
#if WIN7_SESSION
        Add("Khởi động thành phần kết nối");
#endif
        Add("Mã hóa và giải mã H.264");
        server=Add("Máy chủ 3TViewer · HTTPS");
        webSocket=Add("Kênh kết nối · WebSocket");
        server.Text=webSocket.Text="Chưa kiểm tra";
        Closed+=(_,_)=>stop.Cancel();
    }

    private TextBlock Add(string title)
    {
        var row=new DockPanel{Margin=new Thickness(0,10,0,10)};
        var value=new TextBlock{Text="Đang kiểm tra…",Foreground=Brushes.SlateGray,FontWeight=FontWeights.SemiBold};
        DockPanel.SetDock(value,Dock.Right);
        row.Children.Add(value);
        row.Children.Add(new TextBlock{Text=title,Foreground=Brushes.DarkSlateGray});
        Results.Children.Add(row);
        return value;
    }

    private static void Set(TextBlock field,bool ok,string failure="Chưa đạt")
    {
        field.Text=ok ? "Đạt" : failure;
        field.Foreground=ok ? Brushes.SeaGreen : Brushes.Firebrick;
    }

    internal async Task<bool> RunChecks()
    {
        Copy.IsEnabled=Health.IsEnabled=false;
        bool passed=true;
        async Task Check(string label,Func<Task<bool>> test)
        {
            string outcome;
            try { outcome=await test() ? "OK" : "FAILED"; }
            catch(Exception ex)
            {
                outcome=ex is DllNotFoundException ? "DLL" : ex is CryptographicException ? "KEY" :
                    ex is PlatformNotSupportedException ? "PLATFORM" : ex is System.Windows.Markup.XamlParseException ? "XAML" : "ERROR";
            }
            bool ok=outcome=="OK";
            passed&=ok;
            var field=(TextBlock)((DockPanel)Results.Children[results.Count]).Children[0];
            Set(field,ok);
            results.Add(label+"="+outcome);
            Console.WriteLine(results.Last());
        }
        await Check("WPF",()=>Task.FromResult(PlatformChecks.RenderMain()));
        await Check("IDENTITY",()=>Task.Run(PlatformChecks.Identity));
        await Check("PIPE",()=>Task.Run(PlatformChecks.Pipe));
#if WIN7_SESSION
        await Check("ENGINE",PlatformChecks.Engine);
#endif
        string media="MEDIA=UNAVAILABLE";
        await Check("H264",async ()=>{
            var video=await PlatformChecks.Video();
            media=video.details;
            return video.ok;
        });
        results.Add(media);
        Console.WriteLine(media);
        Copy.IsEnabled=Health.IsEnabled=true;
        return passed;
    }

    private async void CheckServer(object sender,RoutedEventArgs e)
    {
        Health.IsEnabled=Copy.IsEnabled=false;
        Copy.Content="Sao chép kết quả";
        async Task Probe(TextBlock label,bool socket)
        {
            label.Text="Đang kết nối…";
            label.Foreground=Brushes.SlateGray;
            string code=socket?"WSS":"HTTP";
            try
            {
                using var client=new EnrollmentClient(PlatformChecks.PublicProfile());
                try
                {
                    if(socket ? await client.ProbeWebSocketAsync(stop.Token) : await client.ProbeHealthAsync(stop.Token))
                        code="OK";
                }
                catch(Exception ex) { code=client.CertificateFailure ?? ConnectionFailure.Classify(ex); }
            }
            catch(Exception){code="TLS";}
            Set(label,code=="OK",code);
        }
        await Task.WhenAll(Probe(server,false),Probe(webSocket,true));
        Health.IsEnabled=Copy.IsEnabled=true;
    }

    private void CopyResult(object sender,RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Platform.Text+Environment.NewLine+string.Join(Environment.NewLine,results)+Environment.NewLine+
                "HTTPS="+server.Text+Environment.NewLine+"WSS="+webSocket.Text);
            Copy.Content="Đã sao chép";
        }
        catch(System.Runtime.InteropServices.ExternalException){ Copy.Content="Thử sao chép lại"; }
    }
}
