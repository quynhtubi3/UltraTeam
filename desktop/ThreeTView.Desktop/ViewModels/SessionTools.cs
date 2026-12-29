using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.Views;
namespace ThreeTView.Desktop.ViewModels;

public sealed partial class SessionTools : Observable
{
    private NativeEngine? engine;
    private long epoch;
    private string? grant;
    private bool live, micWaiting;
#if SUPPORT_SDK
    Guid initialAudio;
    long audioDeadline;
    internal void PrepareAudio(Guid token){
        initialAudio=token;audioDeadline=Environment.TickCount64+90000;
        if(Available)StartInitialAudio();
    }
    private void StartInitialAudio(){
        var token=initialAudio;initialAudio=default;
        if(token==default||Environment.TickCount64>=audioDeadline||grant!=null||invitation!=null)return;
        grant=token.ToString("N");Changed(nameof(Hint));_=Send("on:"+grant);
    }
#endif
    private ChatInvitation? invitation;
    internal ChatViewModel? Target;
    public VoiceMeter Meter {get;}=new();
    public bool Live {get=>live;private set=>Set(ref live,value);}
    public bool Available=>engine!=null&&epoch>0;
    public string Hint=>Live&&micWaiting?"Micro chưa sẵn sàng · Dừng chia sẻ âm thanh":Live?"Dừng chia sẻ âm thanh":grant!=null?"Hủy âm thanh":"Yêu cầu mic hai chiều và âm thanh máy được điều khiển";
    public ActionCommand Audio {get;}

    public SessionTools(){
        Audio=new(Toggle);Camera=new(ToggleCamera);

    }
    private void Reset(){
        invitation?.End();invitation=null;grant=null;micWaiting=false;Live=false;Changed(nameof(Hint));
    }
    internal Action<string>? MediaReceived;
    bool audioFocused;
    internal void SetAudioFocus(bool active){
        audioFocused=active;
        SyncAudioFocus();
    }
    async void SyncAudioFocus(){
        var current=engine;
        if(current==null||epoch<=0)return;
        try{await current.SendAsync(new JsonObject{["type"]="audio-route",["chatEpoch"]=epoch,["active"]=audioFocused});}
        catch(Exception ex)when(ex is not OutOfMemoryException){System.Diagnostics.Debug.WriteLine(ex.GetType().Name);}
    }
    internal void DuckSystem()=>_=Send("sys:duck");
    internal void ShareSystem(bool enabled){
        _=Send(enabled?"sys:start":"sys:stop");
        SendMedia(enabled?"2:0:audioOn":"2:0:audioOff");
    }
    int sending;
    internal async void SendMedia(string packet){
        var current=engine;
        if(current==null||epoch<=0)return;
        var voice=packet.StartsWith("1:",StringComparison.Ordinal);
        var stop=voice&&packet.Length<=5&&packet.EndsWith(':');
        if(sending>=(stop?16:voice?12:6))return;
        ++sending;
        try{await current.SendAsync(new JsonObject{["type"]="media-packet",["chatEpoch"]=epoch,["packet"]=packet});}
        catch(Exception e)when(e is not OutOfMemoryException){System.Diagnostics.Debug.WriteLine(e.GetType().Name);}
        finally{--sending;}
    }
    private async Task Send(string signal){
        var current=engine;
        if(current==null||epoch<=0)return;
        try{await current.SendAsync(new JsonObject{["type"]="session-tool",["chatEpoch"]=epoch,["signal"]=signal});}
        catch(Exception ex) when(ex is not OutOfMemoryException){if(engine==current)Reset();}
    }
    private async void Toggle(){
        if(!Available||!LocalConsentInput.IsLocalGesture())return;
        if(grant!=null){Reset();await Send("off");return;}
        if(invitation!=null)return;
        var id=Guid.NewGuid().ToString("N");
        grant=id;Changed(nameof(Hint));
        await Send("ask:"+id);
        if(grant!=id)return;
        await Send("on:"+id);
        await Task.Delay(30000);
        if(grant==id&&!Live){Reset();await Send("off");}
    }
    internal bool DirectPaste {get;private set;}
    private long copyUntil;
    private string? pasteId;
    private TaskCompletionSource<bool>? ack;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint GetClipboardOwner();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    private readonly ClipboardParts incoming=new();
    private NativeEngine? streamingSource;
    private bool ClipboardReady=>engine!=null&&engine==streamingSource&&epoch>0;
    internal void ExpectCopy(){if(!ClipboardReady)return;incoming.Clear();copyUntil=Environment.TickCount64+2200;}
    private void ClearClipboardState(){
        incoming.Clear();DirectPaste=false;copyUntil=0;ack?.TrySetResult(false);ack=null;pasteId=null;
    }
    internal Task<bool> PasteAsync(string text)=>DirectPaste?Transmit(text,false):Task.FromResult(false);
    private async Task<bool> Transmit(string text,bool returning){
        if(!ClipboardReady||!Available||text.Length==0)return false;
        var origin=engine;var channel=epoch;
        string transfer=Guid.NewGuid().ToString("N");
        int index=0;
        foreach(var piece in ClipboardParts.Split(text)){
            if(!ClipboardReady||engine!=origin||epoch!=channel)return false;
            bool single=index==0 && piece.Last;
            if(single && returning){await Send("clip:r:"+piece.Data);return true;}
            ack?.TrySetResult(false);
            var pending=ack=new(TaskCreationOptions.RunContinuationsAsynchronously);
            pasteId=single?transfer:transfer+":"+index;
            await Send(single?"clip:p:"+transfer+":"+piece.Data:
                "clip:b:"+pasteId+":"+(piece.Last?"1":"0")+":"+piece.Data);
            await Task.WhenAny(pending.Task,Task.Delay(10000));
            if(ack!=pending)return false;
            ack=null;pasteId=null;
            if(pending.Task.Status!=TaskStatus.RanToCompletion||!pending.Task.Result)return false;
            index++;
        }
        return true;
    }
    private async Task ReturnCopy(NativeEngine source,long id,uint before,uint pid){
        // Only read a fresh copy owned by the foreground app that received Ctrl+C.
        for(int i=0;i<32;i++){
            await Task.Delay(25);
            if(!ClipboardReady||engine!=source||epoch!=id)return;
            uint current=GetClipboardSequenceNumber();
            if(current==0||current==before)continue;
            GetWindowThreadProcessId(GetClipboardOwner(),out var owner);
            if(owner!=pid)return;
            try{
                var text=Clipboard.GetText(TextDataFormat.UnicodeText);
                if(current!=GetClipboardSequenceNumber()||text.Length==0)return;
                await Transmit(text,true);
                return;
            }catch(System.Runtime.InteropServices.ExternalException){}
        }
    }
    internal void Observe(NativeEngine source,JsonElement e,ChatViewModel owner,RemoteSession? viewer=null){
        var kind=e.GetProperty("type").GetString();
        if(kind=="state"){
            streamingSource=e.GetProperty("state").GetString()=="Streaming"?source:null;
            if(streamingSource==null)ClearClipboardState();
        }
        if(kind is "ended" or "failure" or "session-ended" or "exited" or "interruption")streamingSource=null;
        if(kind=="camera-frame"){
            if(e.TryGetProperty("packet",out var packet)){
                if(engine==source&&epoch>0&&epoch==e.GetProperty("chatEpoch").GetInt64()){
                    var payload=packet.GetString()??"";
                    if(payload is "2:0:audioOn" or "2:0:audioOff")viewer?.ReportAudio(payload=="2:0:audioOn");
                    else MediaReceived?.Invoke(payload);
                }
            }else ReceiveCamera(source,e);
            return;
        }
        if(kind is "ended" or "failure" or "session-ended" or "exited" or "chat-state" or "interruption"){
            ClearClipboardState();Reset();engine=null;epoch=0;StopCamera();Changed(nameof(Available));return;
        }
        if(kind!="session-tool"||!e.TryGetProperty("chatEpoch",out var field)||!field.TryGetInt64(out var id)||id<=0)return;
        var msg=e.GetProperty("signal").GetString()??"";
        if(msg=="closed"){ClearClipboardState();Reset();engine=null;epoch=0;StopCamera();Changed(nameof(Available));return;}
        if(msg=="ready"){if(engine!=source||epoch!=id)StopCamera();engine=source;epoch=id;SyncAudioFocus();Changed(nameof(Available));
            peerTitle=viewer?.DisplayTitle??owner.ConversationTitle;CameraState();
#if SUPPORT_SDK
            StartInitialAudio();
#endif
            if(viewer==null)_=Send("clip:cap");
            else _=Send("clip:query");
            return;}
        if(source!=engine||epoch!=id)return;
        var chat=Target??owner;
        if(msg.StartsWith("cam:",StringComparison.Ordinal)){CameraSignal(msg,chat);return;}
        if(msg=="off"){Reset();return;}
        if(msg is "mic:waiting" or "mic:ready"){micWaiting=Live&&msg=="mic:waiting";Changed(nameof(Hint));return;}
        if(msg is "live" or "quiet"){micWaiting=false;Live=grant!=null&&msg=="live";Changed(nameof(Hint));return;}
        if(msg.StartsWith("ask:",StringComparison.Ordinal)&&Guid.TryParseExact(msg[4..],"N",out _)){
            if(grant!=null||invitation!=null){Reset();_=Send("off");return;}
            invitation=new ChatInvitation(chat,"Bật micro và chia sẻ âm thanh thiết bị?",DateTimeOffset.UtcNow.AddSeconds(30),yes=>{
                invitation=null;
                if(engine!=source||epoch!=id)return;
                if(yes){grant=msg[4..];Changed(nameof(Hint));_=Send("on:"+grant);}
                else _=Send("off");
            });
        }
        if((msg=="remote-copy"||msg.StartsWith("clip:",StringComparison.Ordinal)&&msg is not ("clip:cap" or "clip:query")) &&
            (!ClipboardReady||source!=streamingSource||viewer!=null&&(!viewer.Presenting||!viewer.CanControl)))return;
        if(viewer==null && msg=="remote-copy"){
            _=ReturnCopy(source,id,e.GetProperty("sequence").GetUInt32(),e.GetProperty("owner").GetUInt32());return;
        }
        if(viewer==null && msg=="clip:query"){_=Send("clip:cap");return;}
        if(viewer!=null && msg=="clip:cap"){DirectPaste=true;return;}
        if(pasteId!=null && msg=="clip:a:"+pasteId){ack?.TrySetResult(true);return;}
        if(!msg.StartsWith("clip:",StringComparison.Ordinal)||msg.Length>8040)return;
        try{
            if(msg.StartsWith("clip:b:",StringComparison.Ordinal)){
                if(viewer!=null && (copyUntil<Environment.TickCount64 || !viewer.HasInputFocus ||
                   !viewer.CanControl || viewer.ClipboardAtRemoteCopy!=GetClipboardSequenceNumber()))return;
                if(!incoming.Add(msg,out var receipt,out var complete))return;
                if(complete!=null){
                    Clipboard.SetText(complete);
                    if(viewer!=null){copyUntil=0;viewer.ClipboardAtRemoteCopy=GetClipboardSequenceNumber();}
                }else if(viewer!=null)copyUntil=Environment.TickCount64+10000;
                _=Send("clip:a:"+receipt);
                return;
            }
            if(viewer==null && msg.StartsWith("clip:p:",StringComparison.Ordinal) && msg.Length>40 &&
                msg[39]==':' && Guid.TryParseExact(msg.Substring(7,32),"N",out _)){
                var text=Encoding.UTF8.GetString(Convert.FromBase64String(msg[40..]));
                if(text.Length==0||text.Contains('\0'))return;
                Clipboard.SetText(text);
                _=Send("clip:a:"+msg.Substring(7,32));
            }else if(viewer!=null && msg.StartsWith("clip:r:",StringComparison.Ordinal) &&
                copyUntil>=Environment.TickCount64 && viewer.HasInputFocus && viewer.CanControl &&
                viewer.ClipboardAtRemoteCopy==GetClipboardSequenceNumber()){
                copyUntil=0;
                var text=Encoding.UTF8.GetString(Convert.FromBase64String(msg[7..]));
                if(text.Length==0||text.Contains('\0'))return;
                Clipboard.SetText(text);
                viewer.ClipboardAtRemoteCopy=GetClipboardSequenceNumber();
            }
        }catch(Exception ex) when(ex is FormatException or System.Runtime.InteropServices.ExternalException){}
    }
}
