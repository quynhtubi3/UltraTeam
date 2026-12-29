using System.Threading.Channels;

namespace ThreeTView.Desktop.ViewModels;

internal partial class LocalMedia
{
    // One capture loop per runtime. A slow chat may skip frames, never stall another.
    static class SharedCamera
    {
        static readonly object gate=new();
        static readonly Dictionary<Channel<byte[]>,LocalMedia> viewers=new();
        static bool running;

        internal static async Task Subscribe(LocalMedia target,Action<byte[]> publish,CancellationToken ct)
        {
            var queue=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1){
                SingleReader=true,FullMode=BoundedChannelFullMode.DropOldest
            });
            lock(gate){
                ct.ThrowIfCancellationRequested();
                viewers.Add(queue,target);
                if(!running){running=true;_=Task.Run(Pump);}
            }
            void Remove(){
                lock(gate)viewers.Remove(queue);
                queue.Writer.TryComplete();
            }
            using var registration=ct.Register(Remove);
            try{
                await foreach(var frame in queue.Reader.ReadAllAsync(ct)){
                    ct.ThrowIfCancellationRequested();
                    publish(frame);
                }
            }finally{Remove();}
        }

        static void Pump()
        {
            nint device=0;
            bool failed=false;
            try{
                device=deviceOpen(2);
                if(device==0){failed=true;return;}
                var buffer=new byte[10000];
                long last=Environment.TickCount64;
                while(true){
                    lock(gate){
                        foreach(var pair in viewers.ToArray()){
                            if(Environment.TickCount64<Interlocked.Read(ref pair.Value.lease))continue;
                            viewers.Remove(pair.Key);
                            pair.Key.Writer.TryComplete();
                        }
                        if(viewers.Count==0)return;
                    }
                    int size=deviceRead(device,2,buffer);
                    if(size<0||Environment.TickCount64-last>8500){failed=true;return;}
                    if(size>0){
                        var frame=buffer.AsSpan(0,size).ToArray();
                        if(frame.AsSpan().SequenceEqual("3TV:no-camera"u8)){failed=true;return;}
                        if(Valid(2,frame)){
                            last=Environment.TickCount64;
                            lock(gate)foreach(var q in viewers.Keys)q.Writer.TryWrite(frame);
                        }
                    }
                    Thread.Sleep(25);
                }
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);failed=true;}
            finally{
                if(device!=0)deviceClose(device,2);
                lock(gate){
                    if(failed){
                        foreach(var q in viewers.Keys)q.Writer.TryComplete(new InvalidOperationException("Camera unavailable"));
                        viewers.Clear();
                    }
                    running=viewers.Count!=0;
                    if(running)_=Task.Run(Pump);
                }
            }
        }
    }
}
