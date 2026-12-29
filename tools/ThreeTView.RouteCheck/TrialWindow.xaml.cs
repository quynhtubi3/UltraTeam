using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.Views;

namespace ThreeTView.RouteCheck;

public partial class TrialWindow : Window {
    [STAThread]
    public static int Main(string[] args){
        var app=new Application();
        if(args is ["--self-test"]){
            // No registration, capture, desktop worker or approval in this path.
            var sample=new TrialWindow();
            _=Profile();
            var binary=Path.Combine(AppContext.BaseDirectory,"engine","3TViewer.Network.exe");
            if(!File.Exists(binary))return 3;
            if(File.ReadAllBytes(binary).AsSpan().IndexOf("route-check-v1"u8)<0)return 4;
            sample.Measure(new Size(780,540));sample.Arrange(new Rect(0,0,780,540));
            for(int i=0;i<3;i++){
                sample.Progress(i,"negotiating",0,123);
                sample.Progress(i,"verified",i==0?0:i==1?2345:3456,123);
                if(i==2)break;
                sample.Progress(i,"loss",0,123);
                sample.Progress(i,"detected",0,123);
            }
            var mismatch=new TrialWindow();
            mismatch.Progress(0,"negotiating",0,123);
            mismatch.Progress(0,"verified",0,124);
            var transport=new TrialWindow{host=true,hostProbe=true};
            for(int i=0;i<3;i++)transport.Progress(i,"rtcp",i*1500,0);
            return sample.passed && sample.TLS.Text.Contains("3456") && mismatch.finished &&
                !mismatch.passed && transport.passed && transport.TLS.Text.Contains("RTCP")?0:2;
        }
        if(args is ["--host-probe"]){
            var b=new TrialWindow{hostProbe=true};
            b.Title="3TViewer  ·  Kiểm tra đường truyền từ B";
            b.Heading.Text="Máy B   /   Chỉ xem   /   Máy A dùng 3TViewer thường";
            b.TitleText.Text="Thử với máy A đang dùng 3TViewer";
            b.Instructions.Text="Ẩn nội dung riêng tư trước khi chia sẻ. A chỉ xem sau khi bạn đồng ý. P2P có thể để hai máy thấy IP của nhau. B sẽ làm gián đoạn luồng thử hai lần, đo phản hồi mạng. Bạn cần kiểm tra hình ở A.";
            b.Choice.Children[1].Visibility=Visibility.Collapsed;
            return app.Run(b);
        }
        if(args.Length!=0)return 2;
        return app.Run(new TrialWindow());
    }
    static ServiceProfile Profile(){
        using var source=typeof(TrialWindow).Assembly.GetManifestResourceStream("profile.json")!;
        var profile=JsonSerializer.Deserialize<ServiceProfile>(source,EnrollmentClient.Json)!;
        profile.Validate();
        if(profile.Url!="wss://3tview.ezsoft.vn/ws" || profile.Development || profile.TrustedRootFile!=null)
            throw new InvalidDataException();
        return profile;
    }
    readonly CancellationTokenSource run=new();
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly Stopwatch elapsed=new();
    readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                      "3TViewer-RouteCheck");
    NativeEngine? engine;
    EnrollmentClient? client;
    Enrollment? enrollment;
    NativeSurface? surface;
    string? pending,report;
    readonly List<string> summary=new();
    bool host,started,finished,passed,closing,renewing,accepted,hostProbe;
    int completed;
    uint trial;
    long endAt=300;
    Task? shutdown;
    public TrialWindow(){
        InitializeComponent();
        using var icon=typeof(TrialWindow).Assembly.GetManifestResourceStream("icon.ico")!;
        Icon=BitmapFrame.Create(icon,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        clock.Tick+=Tick;
        Closing+=ClosingWindow;
    }
    void Record(string line){
        // Only local counters and known event names. Raw IPC and credentials
        // never go into the report that an operator may share.
        if(report==null)return;
        var text=$"{elapsed.ElapsedMilliseconds} {line}\r\n";
        if(summary.Count<96)summary.Add(text);
        try{File.AppendAllText(report,text);}
        catch(IOException){Foot.Text="Không thể ghi kết quả. Bạn vẫn có thể xem trên màn hình.";}
        catch(UnauthorizedAccessException){Foot.Text="Không có quyền ghi kết quả.";}
    }
    void CopySummary(object sender,RoutedEventArgs e){
        if(!finished || summary.Count==0)return;
        try{Clipboard.SetText(string.Concat(summary));Copy.Content="Đã sao chép";}
        catch(System.Runtime.InteropServices.ExternalException){Copy.Content="Thử sao chép lại";}
    }
    async void ChooseHost(object sender,RoutedEventArgs e)=>await Begin(true);
    async void ChooseViewer(object sender,RoutedEventArgs e)=>await Begin(false);
    async Task Begin(bool sharing){
        if(started || finished)return;
        host=sharing;started=true;
        Choice.Visibility=Visibility.Collapsed;
        Stop.Content="Dừng thử";
        Heading.Text=host?"Máy B   /   Chỉ chia sẻ khi bạn đồng ý":"Máy A   /   Chỉ xem";
        TitleText.Text="Đang xác thực với máy chủ…";
        Instructions.Text="Chưa chia sẻ màn hình.";
        Status.Text="Chuẩn bị phiên thử riêng…";
        elapsed.Start();clock.Start();
        try{
            var store=new LocalStore(root);
            report=Path.Combine(root,$"Route-{(host?"B":"A")}-{Guid.NewGuid():N}.txt");
            Record(hostProbe?"HOST_TRANSPORT":host?"HOST":"VIEWER");
            using var identity=new DeviceIdentity(store);
            client=new EnrollmentClient(Profile());
            var result=await client.ActivateAsync(identity,run.Token);
            if(finished)return;
            enrollment=result;
            if(result.PublicId==null || !result.ApplicationPassword)throw new InvalidDataException();
            Identity.Visibility=Visibility.Visible;
            if(host){
                TitleText.Text="Đang mở phiên thử trên B…";
                Identity.Text=$"ID thử     {result.PublicId}        Mật khẩu     {result.TemporaryPassword}";
                Instructions.Text="Nhập thông tin này trên máy A. Chỉ đồng ý sau khi kiểm tra ID của A. Đóng các cửa sổ có dữ liệu riêng tư trước khi chia sẻ.";
                await StartWorker(client.NativeConfig(result,true));
            }else{
                TitleText.Text="Kết nối đến máy B";
                Instructions.Text="Dùng ID và mật khẩu trong cửa sổ thử trên B. Đối chiếu ID máy A trước khi B đồng ý.";
                Identity.Text=$"ID thử của A     {result.PublicId}";
                Pair.Visibility=Visibility.Visible;Partner.Focus();
                Status.Text="Chưa kết nối. Chỉ dùng thông tin do máy B cung cấp.";
            }
        }catch(Exception){Fail("enrollment","Không mở được phiên thử. Kiểm tra mạng, đồng hồ Windows và cấu hình máy chủ.");}
    }
    async void Connect(object sender,RoutedEventArgs e){
        if(host || enrollment==null || client==null || finished || engine!=null || !Pair.IsEnabled)return;
        var target=Partner.Text.Replace(" ","").Trim();
        var pin=Secret.Password;
        if(!EnrollmentClient.NumericId(target)||!EnrollmentClient.NumericPassword(pin)){
            Status.Text="Kiểm tra lại ID 8 số và mật khẩu 4 số của B.";return;
        }
        if(target==enrollment.PublicId){Status.Text="Hãy dùng hai máy khác nhau.";return;}
        Pair.IsEnabled=false;Secret.Clear();
        Status.Text="Đang tìm máy B…";
        try{
            var lookup=await client.ResolveHostAsync(enrollment.ViewerDeviceId,enrollment.ViewerToken,target,run.Token);
            if(finished)return;
            if(lookup.Online!=true || lookup.DeviceId is not {Length:24} id || !id.All(Uri.IsHexDigit) || id==enrollment.DeviceId){
                Pair.IsEnabled=true;Status.Text="Không tìm thấy máy B đang trực tuyến. Kiểm tra ID thử.";return;
            }
            Form.Visibility=Visibility.Collapsed;
            Video.Visibility=Visibility.Visible;
            surface=new NativeSurface();Video.Child=surface;
            UpdateLayout();
            await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Loaded);
            if(finished)return;
            Status.Text="Chờ người dùng máy B đồng ý cho xem.";
            Heading.Text=$"Máy A   /   ID thử {enrollment.PublicId}   /   Chỉ xem";
            await StartWorker(client.NativeConfig(enrollment,false,id,pin));
        }catch(Exception){Fail("connect","Không kết nối được. Kiểm tra ID thử, mạng và trạng thái của B.");}
    }
    async Task StartWorker(JsonObject config){
        var parent=host?new WindowInteropHelper(this).Handle:surface!.HandleValue;
        if(parent==0)throw new InvalidOperationException();
        config["routeTrial"]=true;
        if(hostProbe && host)config["routeHostProbe"]=true;
        config["stayOnline"]=false;
        config["shareSystemAudio"]=false;
        config.Remove("roleInviteProtocol");config.Remove("viewerRoomProtocol");config.Remove("concurrentInputProtocol");
        if(host){config["hostPoolProtocol"]=1;config["hostSlot"]=0;}
        var current=engine=new NativeEngine();
        current.Observe=msg=>Dispatcher.InvokeAsync(()=>Observe(msg)).Task;
        await current.StartAsync(config,parent,Path.Combine(root,"diagnostics",Guid.NewGuid().ToString("N")),run.Token);
    }
    void Observe(JsonElement m){
        if(finished)return;
        var type=m.GetProperty("type").GetString();
        switch(type){
            case "host-capacity" when host && !accepted:
                TitleText.Text="B sẵn sàng nhận yêu cầu";
                Status.Text="Đang chờ máy A. Chưa chia sẻ màn hình.";break;
            case "approval-request" when host:
                pending=m.GetProperty("sessionId").GetString();
                if(string.IsNullOrEmpty(pending)){Consent.Visibility=Visibility.Collapsed;break;}
                if(accepted || !m.GetProperty("renewableAvailable").GetBoolean()){
                    Fail("grant","Máy chủ chưa cho phép thử phục hồi trên cùng phiên.");return;
                }
                var peer=m.GetProperty("viewerId").GetString();
                if(peer==null || !EnrollmentClient.NumericId(peer)){Fail("identity","Không đối chiếu được ID máy A.");return;}
                Identity.Text=$"Máy A yêu cầu xem     {peer}";
                TitleText.Text="Cho phép máy A xem màn hình này?";
                Instructions.Text="Đối chiếu ID trên máy A. Khi đồng ý, A thấy toàn bộ màn hình được chia sẻ, kể cả khi tự nối lại. Quyền xem được gia hạn trong lúc thử. Dừng bất kỳ lúc nào, tối đa 5 phút.";
                Status.Text="Không cho phép điều khiển, chat, mic hoặc gửi tệp.";
                Consent.Visibility=Visibility.Visible;break;
            case "route-trial":
                Progress(m.GetProperty("step").GetInt32(),m.GetProperty("status").GetString()!,
                    m.GetProperty("ms").GetInt64(),m.GetProperty("trial").GetUInt32());break;
            case "session-ended":case "failure":case "exited":
                if(passed){_ = Finish();return;}
                var code=m.TryGetProperty("code",out var c)?c.GetString():
                    m.TryGetProperty("reason",out var reason)?reason.GetString():"";
                Fail(code switch {
                    "pin-incorrect" or "pin-expired" or "pin-cooldown" or "ice-timeout" or "video-startup-timeout" or
                    "video-recovery-timeout" or "encoder-startup-timeout" or "encoder-unavailable" or "pair-rejected" or
                    "relay-unavailable" or "expired" or "reconnect-timeout" or "authentication-timeout" or
                    "engine-unexpected-exit" or "peer-identity-rejected" or "session-failed"=>code,
                    _=>"stopped"
                },code switch {
                    "pin-incorrect"=>"Mật khẩu không đúng.",
                    "pin-expired"=>"Mật khẩu đã hết hạn.",
                    "pin-cooldown"=>"Máy chủ đang giới hạn lần thử mật khẩu.",
                    "ice-timeout" when completed==0=>"Chưa thiết lập được P2P giữa A và B. Không đủ điều kiện thử cả ba chặng.",
                    "ice-timeout"=>"Hết thời gian thiết lập đường truyền tiếp theo.",
                    "relay-unavailable"=>"Máy chủ chưa cấp được đường chuyển tiếp.",
                    "video-startup-timeout" or "video-recovery-timeout"=>"Máy A chưa hiển thị được hình mới trong thời hạn.",
                    "encoder-startup-timeout" or "encoder-unavailable"=>"Máy B chưa mã hóa được hình.",
                    "reconnect-timeout"=>"Đã hết thời gian khôi phục phiên.",
                    _=>"Phiên đã dừng trước khi xác minh đủ ba chặng."
                });break;
        }
    }
    async void Accept(object sender,RoutedEventArgs e)=>await Decide(true);
    async void Reject(object sender,RoutedEventArgs e)=>await Decide(false);
    async Task Decide(bool yes){
        if(!host || engine==null || finished || string.IsNullOrEmpty(pending))return;
        var id=pending;pending=null;
        Consent.Visibility=Identity.Visibility=Visibility.Collapsed;
        Identity.Text="";accepted=yes;
        try{
            await engine.SendAsync(new JsonObject{["type"]="decision",["sessionId"]=id,
                ["approve"]=yes,["renewable"]=yes,["chatAllowed"]=false,["permission"]="view-only"});
            if(!yes){Fail("rejected","Đã từ chối yêu cầu.");return;}
            if(finished)return;
            TitleText.Text="Đang chia sẻ màn hình thử với A";
            Instructions.Text="Giữ cửa sổ mở. Có thể di chuyển một cửa sổ trống để A kiểm tra hình. Không cần tắt Wi-Fi hoặc thay đổi tường lửa.";
        }catch(Exception){Fail("decision","Không thể gửi quyết định cho phiên này.");}
    }
    void Progress(int step,string state,long ms,uint number){
        if(step is <0 or >2 || ms<0 || ms>300000){Fail("result","Số liệu không hợp lệ.");return;}
        if(trial!=0 && number!=trial){Fail("mismatch","Mã lượt thử thay đổi. Chưa đạt.");return;}
        if(trial==0 && number!=0){
            trial=number;
            Record($"trial={trial:X8}");
        }
        var name=new[]{"P2P","TURN UDP","TURN TLS"}[step];
        var row=new[]{P2P,UDP,TLS}[step];
        switch(state){
            case "negotiating":
                row.Text="Đang kết nối…";Status.Text=$"Đang xác minh {name} trên cùng phiên.";break;
            case "selected":
                row.Text="Đang kiểm tra hình…";break;
            case "presented":
                Status.Text=$"A đã hiển thị hình qua {name}. Đang xác nhận với B.";break;
            case "sent":case "received":case "peer-tool":break;
            case "rtcp" when hostProbe && host:
                if(step!=completed || (step>0 && ms==0)){Fail("order","Thiếu bằng chứng kết nối lại.");return;}
                completed++;
                row.Foreground=Brushes.SeaGreen;
                row.Text=ms>0?$"RTCP   ·   {ms} ms":"Có phản hồi RTCP";
                TitleText.Text=$"Đường {step+1}   /   {name}";
                Instructions.Text="Kiểm tra trên A xem dòng tên đường truyền phía trên có hiện rõ không. Giữ cửa sổ B mở cho đến khi thử xong.";
                Status.Text=$"B đã gửi hình qua {name} và nhận phản hồi mạng của A.";
                if(step==2){
                    passed=true;endAt=Math.Min(300,elapsed.ElapsedMilliseconds/1000+10);
                    Status.Text="Đủ ba phản hồi mạng. Kiểm tra hình trên A trước khi phiên tự dừng.";
                }
                break;
            case "verified" when !hostProbe:
                if(trial==0 || step!=completed || (!host && step>0 && ms==0)){Fail("order","Không đủ bằng chứng chuyển đường.");return;}
                completed++;
                row.Foreground=Brushes.SeaGreen;
                row.Text=ms>0?$"Đạt   ·   {ms} ms":"Đạt";
                Status.Text=$"{name} đã có hình. Sắp thử mất đường truyền này.";
                if(step==2){
                    passed=true;endAt=elapsed.ElapsedMilliseconds/1000+8;
                    if(endAt>300)endAt=300;
                    Status.Text="Đạt 3/3 trên cùng phiên. Đang kết thúc chia sẻ thử…";
                }
                break;
            case "loss": Status.Text=$"Đang thử ngắt riêng {name}. Chờ tự phục hồi…";break;
            case "detected":Status.Text=$"Đã phát hiện gián đoạn {name}. Đang nối lại…";break;
            default:
                Fail(state switch{"no-tls" or "no-udp" or "wrong-route" or "policy" or "no-proof" or
                    "unexpected-stop" or "no-detection" or "resume" or "nonce" or "no-loss" or "permission" or
                    "new-session" or "peer" or "no-peer-marker" or "no-frame" or "no-channel" or "no-feedback"=>state,_=>"unknown"},state switch {
                    "no-feedback"=>"Chưa nhận đủ phản hồi RTCP và tín hiệu từ A trên đường này.",
                    "no-tls"=>"Máy chủ chưa cấp TURN TLS cho phiên này.",
                    "no-udp"=>"Máy chủ chưa cấp TURN UDP cho phiên này.",
                    "policy"=>"Cấu hình máy chủ không cho phép kiểm tra P2P.",
                    "no-proof"=>"Chưa xác nhận được hình ở cả hai đầu. Kiểm tra đúng bộ thử trên A và B.",
                    "no-peer-marker"=>"A có trả lời nhưng thiếu dấu hiệu của bộ thử mới. Hãy mở cùng bản 3TViewer-RouteCheck.exe ở cả hai máy.",
                    "no-frame"=>"Máy A chưa ghi nhận khung hình đầu tiên. Giữ cửa sổ A hiển thị khi thử.",
                    "no-channel"=>"Máy A đã có hình nhưng chưa gửi được xác nhận cho B.",
                    "no-detection"=>"Máy B chưa phát hiện mất đường truyền trong 25 giây.",
                    "wrong-route"=>"Đường truyền được chọn khác với đường cần thử.",
                    _=>"Không đủ bằng chứng cùng phiên. Chưa đạt."
                });return;
        }
        Record($"step={step+1} event={state} ms={ms}");
    }
    async void Tick(object? sender,EventArgs e){
        if(finished)return;
        var remain=endAt-elapsed.ElapsedMilliseconds/1000;
        Foot.Text=$"Còn tối đa {remain} giây    ·    Giữ cửa sổ mở trong lúc thử.";
        if(remain<=0){
            if(passed)_=Finish();else Fail("timeout","Đã hết thời gian thử.");
            return;
        }
        if(renewing || enrollment==null || client==null || enrollment.PasswordExpires>DateTimeOffset.UtcNow.AddSeconds(25))return;
        renewing=true;
        try{enrollment=await client.RenewApplicationAsync(enrollment,run.Token);}
        catch(Exception){Fail("credentials","Không xác nhận được thời hạn của phiên thử.");}
        finally{renewing=false;}
    }
    void Fail(string code,string message){
        if(finished)return;
        Status.Text=message;Record($"incomplete={code} completed={completed}");
        _=Finish();
    }
    async void StopClick(object sender,RoutedEventArgs e){
        if(!started || finished){Close();return;}
        if(!passed)Status.Text="Bạn đã dừng phiên thử.";
        await Finish();
    }
    Task Finish()=>shutdown??=FinishCore();
    async Task FinishCore(){
        finished=true;clock.Stop();Stop.IsEnabled=false;Consent.Visibility=Pair.Visibility=Identity.Visibility=Visibility.Collapsed;
        run.Cancel();pending=null;Secret.Clear();Identity.Text="";
        if(engine!=null){
            engine.Observe=null;
            try{await engine.DisposeAsync();}catch(Exception){Record("stop-unconfirmed");}
        }
        if(client!=null && enrollment!=null){
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try{await client.EndApplicationAsync(enrollment,deadline.Token);}catch(Exception){Record("end-unconfirmed");}
        }
        client?.Dispose();client=null;enrollment=null;
        Video.Child=null;Video.Visibility=Visibility.Collapsed;Form.Visibility=Visibility.Visible;
        HeaderAfterStop();
        Record(passed?(hostProbe?"HOST_TRANSPORT_OK":"PASS"):"INCOMPLETE");
        if(summary.Count>0)Copy.Visibility=Visibility.Visible;
        if(report!=null)Foot.Text=$"Kết quả    %LOCALAPPDATA%\\3TViewer-RouteCheck\\{Path.GetFileName(report)}";
        Stop.IsEnabled=true;Stop.Content="Đóng";
    }
    void HeaderAfterStop(){
        Heading.Text=host?"Máy B   /   Đã dừng thử":"Máy A   /   Đã dừng thử";
        if(hostProbe){
            TitleText.Text=$"B đã ghi nhận phản hồi mạng trên {completed}/3 đường";
            Instructions.Text="Thời gian đo trên B tính từ khi ngắt luồng thử đến lúc đã gửi video và nhận phản hồi RTCP cùng tín hiệu từ A. Cần kiểm tra hình hiển thị riêng trên A.";
            if(passed)Status.Text="Đã thử P2P → TURN UDP → TURN TLS trên cùng một phiên từ B.";
            return;
        }
        TitleText.Text=passed?"Đã xác nhận cả ba đường truyền":$"Đã xác nhận {completed}/3 đường truyền";
        Instructions.Text=passed?"Hai đầu đã xác thực lại và A nhận được hình trên cùng phiên. Thời gian trên A tính từ lúc bắt đầu ngắt tới khi hiển thị khung đầu của chặng tiếp theo.":"Mở lại công cụ để thử lại. Khi gửi kết quả, chỉ gửi tệp Route-A hoặc Route-B.";
        if(passed)Status.Text="P2P   →   TURN UDP   →   TURN TLS     ·     Cùng một phiên";
    }
    async void ClosingWindow(object? sender,CancelEventArgs e){
        if(!started || shutdown?.IsCompleted==true)return;
        e.Cancel=true;
        if(closing)return;
        closing=true;await Finish();await Dispatcher.InvokeAsync(Close);
    }
}
