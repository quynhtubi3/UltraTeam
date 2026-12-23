using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.Views;

namespace ThreeTView.Desktop.ViewModels;

public sealed partial class SessionTools
{
    string? cameraToken;
    ChatInvitation? cameraInvite;
    PeerCameraWindow? cameraWindow;
    DispatcherTimer? cameraTimer;
    long cameraDeadline;
    bool cameraLive;
    string peerTitle="Đối tác";
    public ActionCommand Camera {get;}
    public bool CameraLive {get=>cameraLive;private set=>Set(ref cameraLive,value);}
    public bool CameraPending=>cameraToken!=null&&!CameraLive;
    public string CameraHint=>!Available?"Camera khả dụng sau khi kết nối màn hình":
        CameraLive?"Tắt camera hai chiều":cameraToken!=null?"Hủy camera":"Mời bật camera hai chiều";

    void CameraState(){
        Changed(nameof(CameraPending));Changed(nameof(CameraHint));
    }
    internal void StopCamera(bool notify=false){
        bool active=cameraToken!=null||cameraInvite!=null;
        cameraTimer?.Stop();cameraTimer=null;cameraDeadline=0;
        cameraToken=null;cameraInvite?.End();cameraInvite=null;
        var previous=cameraWindow;cameraWindow=null;
        previous?.Close();CameraLive=false;CameraState();
        if(notify&&active&&Available)_=CameraSend("cam:off");
    }
    async Task CameraSend(string message){
        var current=engine;var generation=epoch;
        if(current==null||generation<=0)return;
        try{await current.SendAsync(new System.Text.Json.Nodes.JsonObject{
            ["type"]="session-tool",["chatEpoch"]=generation,["signal"]=message});}
        catch(Exception e) when(e is not OutOfMemoryException){
            if(engine==current&&generation==epoch)StopCamera();
        }
    }
    void ToggleCamera(){
        if(!Available||!LocalConsentInput.IsLocalGesture())return;
        if(cameraToken!=null||cameraInvite!=null){StopCamera(true);return;}
        if(Target!=null)peerTitle=Target.RemoteName;
        cameraToken=Guid.NewGuid().ToString("N");CameraState();
        StartCameraTimer(32);
        _=CameraSend("cam:ask:"+cameraToken);
    }
    void StartCameraTimer(int seconds){
        cameraDeadline=Environment.TickCount64+seconds*1000L;
        cameraTimer?.Stop();
        cameraTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(750)};
        cameraTimer.Tick+=(_,_)=>{
            if(!Available||cameraDeadline!=0&&Environment.TickCount64>=cameraDeadline){
                bool expired=cameraToken!=null&&cameraWindow==null;
                StopCamera(true);
                if(expired)MessageBox.Show("Lời mời camera đã hết hạn. Kiểm tra phiên bản 3TViewer ở cả hai máy.","3TViewer");
                return;
            }
            if(cameraWindow==null)return;
            if(!cameraWindow.Protected){StopCamera(true);return;}
            _=CameraSend("cam:keep:"+cameraToken);
        };
        cameraTimer.Start();
    }
    void StartCamera(string token){
        if(cameraWindow!=null||token!=cameraToken||!Available)return;
        try{
            var window=new PeerCameraWindow(peerTitle);
            cameraWindow=window;
            window.Closed+=(_,_)=>{
                if(cameraWindow==window){cameraWindow=null;StopCamera(true);}
            };
            if(window.OpenProtected()){
                StartCameraTimer(15);_=CameraSend("cam:on:"+token);return;
            }
        }catch(Exception e) when(e is not OutOfMemoryException){}
        StopCamera(true);
        MessageBox.Show("Không thể ẩn cửa sổ camera khỏi màn hình đang chia sẻ. Camera chưa được bật.","3TViewer");
    }
    void CameraSignal(string msg,ChatViewModel chat){
        if(msg=="cam:off"||msg=="cam:error"){
            StopCamera();
            if(msg=="cam:error")MessageBox.Show("Không mở được camera. Kiểm tra thiết bị, quyền camera và ứng dụng đang sử dụng camera.","3TViewer");
        }else if(msg=="cam:live"&&cameraWindow!=null){
            cameraDeadline=Environment.TickCount64+12000;
            if(!cameraWindow.IsVisible)cameraWindow.Show();CameraLive=true;CameraState();
        }else if(msg=="cam:quiet"&&cameraWindow!=null){
            cameraDeadline=0;cameraWindow.Pause();CameraLive=false;CameraState();
        }else if(msg.StartsWith("cam:on:",StringComparison.Ordinal)){
            StartCamera(msg[7..]);
        }else if(msg.StartsWith("cam:ask:",StringComparison.Ordinal)&&Guid.TryParseExact(msg[8..],"N",out _)){
            if(cameraToken!=null||cameraInvite!=null){StopCamera(true);return;}
            if(Target!=null)peerTitle=Target.RemoteName;
            var generation=epoch;var current=engine;
            cameraInvite=new ChatInvitation(chat,"Bật camera hai chiều với "+peerTitle+"? Mỗi bên sẽ nhìn thấy người bên kia.",DateTimeOffset.UtcNow.AddSeconds(30),yes=>{
                if(epoch!=generation||engine!=current)return;
                if(!yes){StopCamera(true);return;}
                cameraInvite=null;cameraToken=msg[8..];CameraState();StartCamera(cameraToken);
            });
            StartCameraTimer(31);
        }
    }
    void ReceiveCamera(NativeEngine source,JsonElement e){
        if(cameraWindow==null||!CameraLive||engine!=source||epoch!=e.GetProperty("chatEpoch").GetInt64()||
           cameraToken!=e.GetProperty("token").GetString())return;
        try{
            if(!cameraWindow.Protected){StopCamera(true);return;}
            cameraWindow.Display(e.GetProperty("jpeg").GetBytesFromBase64());
            cameraDeadline=Environment.TickCount64+12000;
        }catch(Exception error) when(error is not OutOfMemoryException){StopCamera(true);}
    }
}
