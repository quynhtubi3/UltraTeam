using System.Net.WebSockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using ThreeTView.Desktop.Views;
using ThreeTView.Desktop.ViewModels;

namespace ThreeTView.Desktop;

internal sealed class ChatCalls:LocalMedia
{
    readonly ChatViewModel chat;
    readonly Guid job;
    string proof="";
    int owner;
    CancellationTokenSource? lifetime;
    CallWire? wire;
    long heartbeat;
    readonly Guid[] channels=new Guid[3];
    readonly bool[] open=new bool[3];
    SessionTools? routedTools;
    public ChatCalls(ChatViewModel model,Guid id){
        chat=model;job=id;
        chat.PropertyChanged+=(_,e)=>{
            if(e.PropertyName==nameof(ChatViewModel.Tools))RouteAudio(AudioSelected);
        };
    }
    protected override void RouteAudio(bool active){
        wire?.FlushAudio();
        if(routedTools!=null&&routedTools!=chat.Tools)routedTools.SetAudioFocus(false);
        routedTools=active?chat.Tools:null;
        chat.Tools.SetAudioFocus(active);
    }
    internal Action<string>? DisconnectRequested;
    internal void RequestDisconnect(int slot){
        if(slot<0||slot>=names.Length)return;
        var b=new byte[16];b[0]=(byte)slot;wire?.Send(2,7,new Guid(b));
    }
    string[] names=[];
    public void Connect(string credentials,int staff,ThreeTView.Support.Job? info=null){
        var roster=info?.Members is {Length:>1} members?new[]{info.Requester}.Concat(members.Select(m=>m.Name)).ToArray():Array.Empty<string>();
        var sameSession=proof==credentials&&staff>0&&credentials.Length>0&&info?.Id==job;
        bool sameTransport=sameSession&&((names.Length>0&&roster.Length>0)||owner==staff&&names.Length==roster.Length);
        names=roster;
        if(sameTransport){owner=staff;return;}
        // A new relay for the same request must retain the user's device choices.
        bool selected=AudioSelected;
        if(sameSession){lifetime?.Cancel();lifetime?.Dispose();lifetime=null;Reset();}
        else Dispose();
        if(selected)SelectAudio(true);
        proof=credentials;owner=staff;
        if(staff<=0||credentials.Length==0)return;
        lifetime=new();
        _=Run(credentials,lifetime.Token);
    }
    async Task Run(string credentials,CancellationToken token){
        while(!token.IsCancellationRequested){
            try{
                using var ws=new ClientWebSocket();
                ws.Options.RemoteCertificateValidationCallback=(_,cert,_,errors)=>errors==SslPolicyErrors.None&&cert!=null&&
                    Convert.ToHexString(SHA256.HashData(cert.GetPublicKey()))==DeskLink.Pin;
                using var join=CancellationTokenSource.CreateLinkedTokenSource(token);
                join.CancelAfter(9000);
                await ws.ConnectAsync(new Uri("wss://3tview.ezsoft.vn/ws"),join.Token);
                await DeskLink.Write(ws,new{type="support-v1",mode="call"},join.Token);
                await DeskLink.Write(ws,new{proof=credentials,job,group=names.Length>0},join.Token);
                token.ThrowIfCancellationRequested();
                wire=new(ws,()=>Interlocked.Exchange(ref heartbeat,Environment.TickCount64));
                Interlocked.Exchange(ref heartbeat,Environment.TickCount64);
                ResumeSharing();Refresh();
                await wire.Run((k,op,id,b)=>{
                    if(!token.IsCancellationRequested)Receive(k,op,id,b);
                    return Task.CompletedTask;
                },token);
            }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.GetType().Name);}
            if(token.IsCancellationRequested)return;
            Reset();
            try{await Task.Delay(800,token);}catch(OperationCanceledException){return;}
        }
    }
    protected override bool Available=>wire!=null&&Environment.TickCount64-Interlocked.Read(ref heartbeat)<10000;
    protected override void DuckSystem()=>chat.Tools.DuckSystem();
    protected override void ShareSystem(bool enabled)=>chat.Tools.ShareSystem(enabled);
    void Reset(){
        wire=null;Array.Clear(channels,0,channels.Length);Array.Clear(open,0,open.Length);Clear();Refresh();
    }
    public override void Dispose(){
        lifetime?.Cancel();lifetime?.Dispose();lifetime=null;Reset();
        base.Dispose();
    }
    // Only the local button starts capture. The relay handshake opens a transport
    // for either direction. Receiving an offer never turns on the local device.
    protected override bool StartTransport(byte k){
        if(wire==null)return false;
        if(names.Length>0)return true;
        if(channels[k]==Guid.Empty){
            var id=Guid.NewGuid().ToByteArray();
            "AV168"u8.CopyTo(id);
            channels[k]=new Guid(id);
            wire.Send(k,1,channels[k]);
        }
        return true;
    }
    protected override void Transmit(byte k,byte[] bytes){
        if(wire==null||names.Length==0&&!open[k])return;
        if(bytes.Length!=0){wire.Send(k,4,channels[k],bytes);return;}
        wire.Send(k,4,channels[k],k==1?new byte[640]:"3TV:pause"u8.ToArray());
    }
    void Receive(byte k,byte op,Guid id,byte[] bytes){
        if(k is not (1 or 2)||wire==null)return;
        if(names.Length>0){
            int slot=id.ToByteArray()[0];
            if(slot>=names.Length)return;
            if(op==7){DisconnectRequested?.Invoke(names[slot]);return;}
            if(op!=4)return;
            if(k==1&&slot==0)chat.Tools.Meter.Push(bytes);
            Play(k,slot,bytes.AsSpan().SequenceEqual("3TV:pause"u8)?[]:bytes,names[slot]);
            return;
        }
        if(op==1){
            if(open[k]&&channels[k]==id){wire.Send(k,2,id);return;}
            if(!id.ToByteArray().AsSpan().StartsWith("AV168"u8)||open[k]){
                wire.Send(k,3,id);return;
            }
            // The relay selects a single offer, including when both ends reconnect together.
            channels[k]=id;wire.Send(k,2,id);return;
        }
        if(id!=channels[k])return;
        if(op==2)open[k]=true;
        if(op==3){
            channels[k]=Guid.Empty;open[k]=false;RetryTransport(k);Play(k,0,[],chat.RemoteName);
        }
        if(op==4&&open[k]&&k==1)chat.Tools.Meter.Push(bytes);
        if(op==4&&open[k])Play(k,0,bytes.AsSpan().SequenceEqual("3TV:pause"u8)?[]:bytes,chat.RemoteName);
    }
}