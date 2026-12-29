using System.Runtime.InteropServices;
using System.Windows.Threading;
using ThreeTView.Desktop.Views;

namespace ThreeTView.Desktop.ViewModels;

// A remote packet can only reach a playback device. Capture is local and opt-in.
internal partial class LocalMedia:Observable,IDisposable
{
    const DllImportSearchPath Safe=DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32;
    [DllImport("ChatDevices.dll", CallingConvention=CallingConvention.Cdecl),DefaultDllImportSearchPaths(Safe)] static extern nint deviceOpen(int kind);
    [DllImport("ChatDevices.dll", CallingConvention=CallingConvention.Cdecl),DefaultDllImportSearchPaths(Safe)] static extern int deviceRead(nint p,int kind,[Out] byte[] buffer);
    [DllImport("ChatDevices.dll", CallingConvention=CallingConvention.Cdecl),DefaultDllImportSearchPaths(Safe)] static extern void deviceClose(nint p,int kind);
    [DllImport("ChatDevices.dll", CallingConvention=CallingConvention.Cdecl),DefaultDllImportSearchPaths(Safe)] static extern int tryPlayVoice(nint p,byte[] bytes);

    readonly bool[] wanted=new bool[3];
    readonly long[] retryAfter=new long[3];
    readonly CancellationTokenSource?[] local=new CancellationTokenSource?[3];
    readonly DispatcherTimer sweep=new(){Interval=TimeSpan.FromMilliseconds(400)};
    readonly Dictionary<(byte Kind,int Slot),Playback> feeds=[];
    // One sink per speaker stream. Only retry on a fresh authorized packet.
    internal sealed class SpeakerOutput(Func<nint> open,Func<nint,byte[],int> write,Action<nint> close) {
        nint handle;
        long retryAt;
        long? fullSince;
        internal bool Submit(long now,byte[] frame){
            if(now<retryAt)return false;
            if(handle==0)handle=open();
            if(handle!=0){
                var result=write(handle,frame);
                if(result==1){fullSince=null;return true;}
                if(result==2){
                    // The 20 ms buffers can fill briefly. Reopen only if
                    // fresh speech keeps arriving and no buffer is returned.
                    fullSince??=now;
                    if(now-fullSince.Value<500)return false;
                }
            }
            Close();
            retryAt=now+1500;
            return false;
        }
        internal void Close(){
            fullSince=null;
            if(handle==0)return;
            var old=handle;
            handle=0;
            close(old);
        }
    }
    sealed class Playback {
        internal readonly SpeakerOutput Speaker=new(()=>deviceOpen(3),tryPlayVoice,p=>deviceClose(p,3));
        internal PeerCameraWindow? Window;
        internal long Last;
        internal bool Hidden;
        internal void Close(){
            Speaker.Close();
            Window?.Close();Window=null;
        }
    }
    ChatRecipient[] peers=[];
    long lease;
    readonly bool[] broadcasting=new bool[3];
    public VoiceMeter Meter {get;}=new();
    public bool Live=>wanted[1]&&broadcasting[1]&&AudioSelected;
    public bool CameraLive=>wanted[2];
    public bool CameraPending=>false;
    public string CameraHint=>CameraLive?"Tắt camera":"Bật camera?";
    public string Hint=>wanted[1]&&!Live?"Micro chưa sẵn sàng · Hủy":Live?"Tắt micro":"Bật micro và chia sẻ âm thanh thiết bị?";
    public ActionCommand Audio {get;}
    public ActionCommand Camera {get;}
    public LocalMedia(){
        Audio=new(()=>Toggle(1),()=>Available||wanted[1]);
        Camera=new(()=>Toggle(2),()=>Available||wanted[2]);
        sweep.Tick+=(_,_)=>{
            lease=Environment.TickCount64+2500;
            foreach(var pair in feeds.ToArray())
                if(Environment.TickCount64-pair.Value.Last>2300)Drop(pair.Key);
            if(!Available){Stop(1);Stop(2);}else ResumeSharing();
            if(broadcasting[1]&&AudioSelected&&Available)ShareSystem(true);
            if(local[1]==null&&local[2]==null&&feeds.Count==0&&!wanted[1]&&!wanted[2])sweep.Stop();
        };
    }
    protected virtual bool Available=>peers.Length!=0&&peers.Any(p=>p.Chat.Tools.Available&&p.Chat.Ready);
    protected void Refresh(){
        Changed(nameof(Live));Changed(nameof(CameraLive));Changed(nameof(CameraHint));Changed(nameof(Hint));
        Audio.Refresh();Camera.Refresh();
    }
    internal void Bind(ChatRecipient[] endpoints){
        if(peers.SequenceEqual(endpoints)){
            for(byte k=1;k<=2;k++)if(!wanted[k]&&peers.Any(p=>p.Sharing[k]))wanted[k]=true;
            ResumeSharing();Refresh();return;
        }
        Clear();
        foreach(var p in peers)p.Chat.Tools.PropertyChanged-=ChangedTools;
        if(AudioSelected)RouteAudio(false);
        peers=endpoints;
        for(byte k=1;k<=2;k++)wanted[k]=peers.Any(p=>p.Sharing[k]);
        ResumeSharing();
        if(AudioSelected)RouteAudio(true);
        foreach(var p in peers)p.Chat.Tools.PropertyChanged+=ChangedTools;
        Refresh();
    }
    void ChangedTools(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
        if(e.PropertyName!=nameof(SessionTools.Available))return;
        if(!Available)Clear();else ResumeSharing();Refresh();
    }
    void Toggle(byte kind){
        if(!LocalConsentInput.IsLocalGesture())return;
        if(wanted[kind]){
            SetIntent(kind,false);Stop(kind);Refresh();return;
        }
        if(kind==1&&!AudioSelected)SelectAudio(true);
        if(!Available)return;
        SetIntent(kind,true);
        retryAfter[kind]=0;
        ResumeSharing();
    }
    void SetIntent(byte kind,bool enabled){
        wanted[kind]=enabled;
        foreach(var p in peers)p.Sharing[kind]=enabled;
    }
    protected void RetryTransport(byte kind){
        if(!wanted[kind])return;
        retryAfter[kind]=Environment.TickCount64+800;
        Stop(kind);sweep.Start();
    }
    protected void ResumeSharing(){
        if(!Available)return;
        for(byte k=1;k<=2;k++)
            if(wanted[k]&&(k!=1||AudioSelected)&&local[k]==null&&Environment.TickCount64>=retryAfter[k])BeginCapture(k);
    }
    void BeginCapture(byte kind){
        var source=local[kind]=new();
        lease=Environment.TickCount64+2500;sweep.Start();Refresh();
        _=Capture(kind,source);
    }
    protected virtual bool StartTransport(byte kind)=>true;
    long lastVoice;
    protected virtual void DuckSystem(){
        foreach(var p in peers.Where(p=>p.Incoming))p.Chat.Tools.DuckSystem();
    }
    protected virtual void ShareSystem(bool enabled){
        foreach(var p in peers.Where(p=>p.Incoming && (!enabled||p.Sharing[1])))p.Chat.Tools.ShareSystem(enabled);
    }
    protected virtual void Transmit(byte kind,byte[] bytes){
        var packet=kind+":0:"+Convert.ToBase64String(bytes);
        foreach(var p in peers)if(bytes.Length==0||p.Sharing[kind]&&p.Chat.Ready)p.Chat.Tools.SendMedia(packet);
    }
    async Task Capture(byte kind,CancellationTokenSource source){
        var ct=source.Token;

        void Publish(byte[] frame){
            if(local[kind]!=source||ct.IsCancellationRequested||(kind==1&&!AudioSelected))return;
            if(!Available||!broadcasting[kind]&&!StartTransport(kind)){Stop(kind);return;}
            if(!broadcasting[kind]){broadcasting[kind]=true;if(kind==1)ShareSystem(true);Refresh();}
            if(kind==1)Meter.Push(frame);
            Transmit(kind,frame);
        }

        bool failed=false;
        try{
            if(kind==2){
                await SharedCamera.Subscribe(this,Publish,ct);
                return;
            }
            await SharedMicrophone.Subscribe(this,Publish,ct);
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception ex){failed=true;System.Diagnostics.Debug.WriteLine(ex.GetType().Name);}
        finally{
            bool notify=failed&&local[kind]==source&&!ct.IsCancellationRequested&&Available&&!broadcasting[kind]&&retryAfter[kind]==0;
            if(local[kind]==source){
                if(notify)SetIntent(kind,false);
                else if(wanted[kind])retryAfter[kind]=Environment.TickCount64+1000;
                Stop(kind);
            }
            source.Dispose();
            if(notify)ViewerDialog.Show(null,"Không tìm thấy thiết bị đầu vào tương ứng!","3TViewer",
                System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Warning);
        }
    }
    protected void Stop(byte kind){
        var source=local[kind];if(source==null)return;
        if(kind==1)Meter.Clear();
        local[kind]=null;source.Cancel();
        if(broadcasting[kind]){
            broadcasting[kind]=false;
            if(kind==1)ShareSystem(false);
            Transmit(kind,[]);
        }
        Refresh();
    }
    internal static bool TryMediaHeader(string packet,out byte kind,out int slot,out int offset){
        kind=0;slot=0;offset=0;
        if(packet.Length is <4 or >14000 || packet[1]!=':' || packet[0] is not ('1' or '2') ||
           packet[2] is <'0' or >'9')return false;
        kind=(byte)(packet[0]-'0');
        slot=packet[2]-'0';offset=4;
        if(packet[3]!=':'){
            if(slot!=1 || packet.Length<5 || packet[3] is <'0' or >'2' || packet[4]!=':')return false;
            slot=10+packet[3]-'0';offset=5;
        }
        return kind!=1 || packet.Length-offset is 0 or 856;
    }
    internal void Receive(ChatRecipient sender,string packet,bool hub,ChatRecipient[]? routes=null){
        routes??=peers;
        int index=Array.IndexOf(routes,sender);
        if(index<0||!TryMediaHeader(packet,out var kind,out var slot,out var offset))return;
        if(slot!=0&&(sender.Incoming||slot>sender.Chat.OtherMembers.Count||sender.Chat.OtherMembers.Count==0))return;
        byte[] bytes;
        try{bytes=Convert.FromBase64String(packet[offset..]);}catch(FormatException){return;}
        if(kind==2&&bytes.AsSpan().SequenceEqual("3TV:no-camera"u8))bytes=[];
        if(!Valid(kind,bytes))return;
        if(kind==1&&slot==0&&!sender.Incoming)sender.Chat.Tools.Meter.Push(bytes);
        if(hub){
            slot=index+1;
            for(int i=0;i<routes.Length;i++)if(i!=index){
                var remoteSlot=i<index?index:index+1;
                routes[i].Chat.Tools.SendMedia(kind+":"+remoteSlot+":"+packet[offset..]);
            }
        }
        string name=sender.Name;
        if(!hub&&slot>0){
            int i=slot-1;
            name=sender.Chat.OtherMembers.ElementAtOrDefault(i)??sender.Name;
        }
        Play(kind,slot,bytes,name);
    }
    static bool Valid(byte k,byte[] b)=>b.Length==0||(k==1?b.Length==640:
        b.Length is >=4 and <=10000&&b[0]==255&&b[1]==216);
    void Drop((byte Kind,int Slot) key){
        if(feeds.Remove(key,out var playback))playback.Close();
    }
    protected void Play(byte kind,int slot,byte[] bytes,string name){
        if(kind==2&&bytes.AsSpan().SequenceEqual("3TV:no-camera"u8))bytes=[];
        if(!Valid(kind,bytes))return;
        if(kind==1&&!AudioSelected)return;
        var key=(kind,slot);
        if(bytes.Length==0){Drop(key);return;}
        if(!feeds.TryGetValue(key,out var feed))feeds[key]=feed=new();
        feed.Last=Environment.TickCount64;sweep.Start();
        if(feed.Hidden)return;
        try{
            if(kind==1){
                if(!feed.Speaker.Submit(feed.Last,bytes))return;
                if(Live && feed.Last-lastVoice>=100){
                    for(int i=0;i+1<bytes.Length;i+=2){
                        if(Math.Abs((int)BitConverter.ToInt16(bytes,i))<=64)continue;
                        lastVoice=feed.Last;DuckSystem();break;
                    }
                }
            }else{
                if(feed.Window==null){
                    var w=feed.Window=new PeerCameraWindow(name);
                    w.Closed+=(_,_)=>{feed.Hidden=true;feed.Window=null;};
                    if(!w.OpenProtected()){feed.Close();feed.Hidden=true;return;}
                }
                if(feed.Window?.Protected==true)feed.Window.Display(bytes);else Drop(key);
            }
        }catch(Exception ex)when(ex is not OutOfMemoryException){feed.Close();feed.Hidden=true;}
    }
    internal void Clear(){
        Stop(1);Stop(2);sweep.Stop();
        foreach(var key in feeds.Keys.ToArray())Drop(key);
    }
    public virtual void Dispose(){SelectAudio(false);Array.Clear(wanted,0,wanted.Length);Bind([]);Clear();}
}
