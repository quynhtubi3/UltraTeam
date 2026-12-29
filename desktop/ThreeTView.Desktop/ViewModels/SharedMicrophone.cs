using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace ThreeTView.Desktop.ViewModels;

internal partial class LocalMedia
{
    [DllImport("ChatDevices.dll", CallingConvention=CallingConvention.Cdecl),DefaultDllImportSearchPaths(Safe)]
    static extern int resetVoice(nint device,int resume);

    // Only the selected conversation may own the local voice path.
    static LocalMedia? audioOwner;
    static long routeVersion;
    protected bool AudioSelected=>ReferenceEquals(Volatile.Read(ref audioOwner),this);
    protected virtual void RouteAudio(bool selected){
        foreach(var p in peers)p.Chat.Tools.SetAudioFocus(selected);
    }
    internal void SelectAudio(bool selected){
        if(selected==AudioSelected)return;
        if(selected)Volatile.Read(ref audioOwner)?.SelectAudio(false);
        Volatile.Write(ref audioOwner,selected?this:null);
        Interlocked.Increment(ref routeVersion);
        if(!selected)Meter.Clear();
        RouteAudio(selected);
        if(selected&&wanted[1]&&Available)ResumeSharing();
        Refresh();
        if(selected&&broadcasting[1]&&Available)ShareSystem(true);
        if(!selected){
            if(broadcasting[1])ShareSystem(false);
            foreach(var key in feeds.Keys.Where(k=>k.Kind==1).ToArray())Drop(key);
        }
    }

    static class SharedMicrophone
    {
        sealed class Listener(LocalMedia target){
            internal readonly LocalMedia Target=target;
            internal readonly Channel<(long Version,long Captured,byte[] Data)> Frames=
                Channel.CreateBounded<(long,long,byte[])>(new BoundedChannelOptions(3){
                    SingleReader=true,FullMode=BoundedChannelFullMode.DropOldest
                });
        }
        static readonly object gate=new();
        static readonly List<Listener> listeners=[];
        static bool running;

        internal static async Task Subscribe(LocalMedia target,Action<byte[]> publish,CancellationToken ct){
            var listener=new Listener(target);
            lock(gate){
                ct.ThrowIfCancellationRequested();
                listeners.Add(listener);
                if(!running){running=true;_=Task.Run(Pump);}
            }
            void Remove(){
                lock(gate)listeners.Remove(listener);
                listener.Frames.Writer.TryComplete();
            }
            using var registration=ct.Register(Remove);
            try{
                await foreach(var frame in listener.Frames.Reader.ReadAllAsync(ct)){
                    ct.ThrowIfCancellationRequested();
                    if(target.AudioSelected && frame.Version==Interlocked.Read(ref routeVersion) &&
                       Environment.TickCount64-frame.Captured<60)publish(frame.Data);
                }
            }finally{Remove();}
        }
        static void Pump(){
            nint device=0;
            Exception? failure=null;
            try{
                device=deviceOpen(4);
                if(device==0)throw new InvalidOperationException("No microphone");
                var buffer=new byte[640];
                long version=-1,last=0;
                Listener? previous=null;
                while(true){
                    Listener? current;
                    long next;
                    lock(gate){
                        for(int i=listeners.Count-1;i>=0;i--){
                            var l=listeners[i];
                            if(Environment.TickCount64<Interlocked.Read(ref l.Target.lease))continue;
                            listeners.RemoveAt(i);l.Frames.Writer.TryComplete();
                        }
                        if(listeners.Count==0)return;
                        next=Interlocked.Read(ref routeVersion);
                        current=listeners.Find(l=>l.Target.AudioSelected);
                    }
                    if(version!=next||current!=previous){
                        // Discard both completed and partially recorded WaveIn buffers before resuming.
                        if(resetVoice(device,current==null?0:1)==0)throw new InvalidOperationException("Microphone reset");
                        version=next;previous=current;last=Environment.TickCount64;
                    }
                    if(current==null){Thread.Sleep(10);continue;}
                    int size=deviceRead(device,4,buffer);
                    // WaveIn returns full buffers even for silence. A missing
                    // device must not leave the UI showing a live mic for 8 s.
                    if(size<0||Environment.TickCount64-last>1500)throw new InvalidOperationException("Microphone stalled");
                    if(size==640){
                        last=Environment.TickCount64;
                        if(current.Target.AudioSelected&&version==Interlocked.Read(ref routeVersion))
                            current.Frames.Writer.TryWrite((version,last,buffer.AsSpan(0,size).ToArray()));
                    }
                    // Current devices wait on WaveIn. Avoid a hot loop with an older DLL.
                    if(size==0)Thread.Sleep(1);
                }
            }catch(Exception ex){failure=ex;}
            finally{
                if(device!=0)deviceClose(device,4);
                lock(gate){
                    if(failure!=null){
                        foreach(var l in listeners)l.Frames.Writer.TryComplete(failure);
                        listeners.Clear();
                    }
                    running=listeners.Count!=0;
                    if(running)_=Task.Run(Pump);
                }
            }
        }
    }
}
