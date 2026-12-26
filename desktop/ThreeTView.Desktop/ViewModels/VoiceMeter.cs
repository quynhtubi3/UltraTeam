namespace ThreeTView.Desktop.ViewModels;

// 20 ms mono PCM16 packets. Hold peaks briefly and release even if packets stop.
public sealed class VoiceMeter:Observable {
    int level;
    bool running;
    long lastPeak;
    public int Level {get=>level;private set=>Set(ref level,value);}
    internal void Push(ReadOnlySpan<byte> frame){
        if(frame.Length!=640)return;
        long energy=0;
        foreach(short sample in System.Runtime.InteropServices.MemoryMarshal.Cast<byte,short>(frame))
            energy+=(long)sample*sample;
        int rms2=(int)(energy/320);
        int value=rms2>=4096*4096?3:rms2>=1024*1024?2:rms2>=160*160?1:0;
        if(value==0||value<Level)return;
        lastPeak=Environment.TickCount64;
        Level=value;
        if(!running)Release();
    }
    internal void Clear()=>Level=0;
    async void Release(){
        running=true;
        while(Level>0){
            await Task.Delay(60);
            if(Level>0&&Environment.TickCount64-lastPeak>=110)Level--;
        }
        running=false;
    }
}
