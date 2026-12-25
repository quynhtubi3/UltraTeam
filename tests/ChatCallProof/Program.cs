using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Threading.Channels;
using System.Text.Json;
using ThreeTView.Desktop;
using ThreeTView.Signaling;
using ThreeTView.Support;
using System.Security.Cryptography;

var root=args[0];
using var timeout=new CancellationTokenSource(30000);
var ct=timeout.Token;
var log=new List<string>();
void Check(bool ok,string text){
    if(!ok)throw new Exception(text);
    log.Add(text);Console.WriteLine("PASS "+text);
}
var desk=new SupportDesk(new FileDeskStore(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString())),TimeProvider.System);
var a=new Actor(null,new Customer("demo","A","Customer",0),"localhost");
var b=new Actor(new StaffIdentity(11,"Agent"),null,"localhost");
Task<DeskView> Act(Actor actor,DeskCommand command)=>desk.Execute(actor,[b.Staff!],command,ct);
var id=(await Act(a,new("create",StaffId:11,Text:"Test call"))).Jobs.Single().Id;
Check(await desk.CallOwner(id,a,ct)==0,"No calls before support starts");
await Act(b,new("accept",id));
Check(await desk.CallOwner(id,new Actor(new StaffIdentity(22,"Other"),null,"localhost"),ct)==0,"Unrelated agent denied");
var builder=WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
await using var app=builder.Build();
app.Urls.Add("http://127.0.0.1:0");
app.UseWebSockets();
var directory=new DesktopDirectory();
var leftDevice=directory.Activate(new string('A',24));
var rightDevice=directory.Activate(new string('B',24));
var direct=new DirectCalls();
app.MapGet("/direct",async (HttpContext ctx)=>{
    using var socket=await ctx.WebSockets.AcceptWebSocketAsync();
    try{
        var hello=await Json.Receive(socket,ct);
        await direct.Listen(directory,socket,hello,ctx.RequestAborted);
    }catch(Exception e)when(e is OperationCanceledException or WebSocketException or PeerTransportClosedException){}
});
var relay=new CallRelay();
app.MapGet("/",async (HttpContext ctx)=>{
    bool agent=ctx.Request.Query["side"]=="B";
    var actor=agent?b:a;
    using var socket=await ctx.WebSockets.AcceptWebSocketAsync();
    var owner=await desk.CallOwner(id,actor,ct);
    if(owner==11)await relay.Serve(socket,id,owner,agent,async token=>await desk.CallOwner(id,actor,token)==owner,ctx.RequestAborted);
});
await app.StartAsync(ct);
var url=app.Urls.Single().Replace("http:","ws:");
async Task Write(ClientWebSocket s,object o)=>await s.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o).AsMemory(),WebSocketMessageType.Text,true,ct);
async Task DirectTest(){
    using var x=new ClientWebSocket();
    using var y=new ClientWebSocket();
    async Task Join(ClientWebSocket ws,DesktopEnrollmentReply device){
        await ws.ConnectAsync(new Uri(url.TrimEnd('/')+"/direct"),ct);
        await Write(ws,new{host=device.HostDeviceId,token=device.HostToken});
        Check(Json.Text(await Json.Receive(ws,ct),"state")=="ready","Authenticated standalone listener");
    }
    await Join(x,leftDevice);await Join(y,rightDevice);
    await Write(x,new{dial=rightDevice.PublicId});
    var px=await Json.Receive(x,ct);var py=await Json.Receive(y,ct);
    Check(Json.Text(px,"peer")==rightDevice.PublicId&&Json.Text(py,"peer")==leftDevice.PublicId&&px.GetProperty("caller").GetBoolean()&&!py.GetProperty("caller").GetBoolean(),"Matched the two assigned IDs");
    await Write(x,new{state="join"});await Write(y,new{state="join"});
    var ready=new TaskCompletionSource();int count=0;
    void Paired(){if(Interlocked.Increment(ref count)==2)ready.SetResult();}
    var l=new CallWire(x,null,Paired);var r=new CallWire(y,null,Paired);
    var q=Channel.CreateUnbounded<Packet>();
    Task ListenDirect(CallWire w)=>w.Run((k,op,g,data)=>q.Writer.WriteAsync(new(k,op,g,data)).AsTask(),ct);
    var readers=new[]{ListenDirect(l),ListenDirect(r)};
    await ready.Task.WaitAsync(ct);
    async Task<byte[]> Expect(byte op,Guid id){
        var v=await q.Reader.ReadAsync(ct);if(v.Op!=op||v.Id!=id)throw new Exception("Pair routing");return v.Bytes;
    }
    l.Send(3,5,Guid.NewGuid(),"blocked"u8);
    foreach(byte k in new byte[]{1,2}){
        var first=k==1?l:r;var second=k==1?r:l;
        var g=Guid.NewGuid();first.Send(k,1,g);await Expect(1,g);
        first.Send(k,4,g,new byte[640]);first.Send(k,2,g);
        await Task.Delay(80,ct);
        Check(q.Reader.Count==0,"Standalone pre-consent gate "+k);
        second.Send(k,2,g);await Expect(2,g);await Expect(2,g);
        var media=k==1?Mic("A")[32000..32640]:ImageFor("B",1);
        first.Send(k,4,g,media);
        Check((await Expect(4,g)).SequenceEqual(media),"Standalone exact payload "+k);
        second.Send(k,3,g);await Expect(3,g);await Expect(3,g);
    }
    var text=Guid.NewGuid();l.Send(3,5,text,"Xin chào"u8);
    var messages=new[]{await q.Reader.ReadAsync(ct),await q.Reader.ReadAsync(ct)};
    Check(messages.All(p=>p.Id==text&&p.Bytes.SequenceEqual("Xin chào"u8.ToArray()))&&messages.Select(p=>p.Op).Order().SequenceEqual(new byte[]{5,6}),"Chat continues after devices stop");
    x.Abort();await readers[1].WaitAsync(ct);
    try{await readers[0];}catch(Exception ex)when(ex is WebSocketException or OperationCanceledException){}
}
await DirectTest();
using var ca=new ClientWebSocket();
using var cb=new ClientWebSocket();
await ca.ConnectAsync(new Uri(url+"?side=A"),ct);
await cb.ConnectAsync(new Uri(url+"?side=B"),ct);
var A=new CallWire(ca);var B=new CallWire(cb);
var inbox=new[]{Channel.CreateUnbounded<Packet>(),Channel.CreateUnbounded<Packet>()};
Task Listen(CallWire client,int i)=>client.Run((k,op,g,bytes)=>inbox[i].Writer.WriteAsync(new(k,op,g,bytes)).AsTask(),ct);
var readers=new[]{Listen(A,0),Listen(B,1)};
await Task.Delay(180,ct);
async Task<byte[]> Next(int i,byte k,byte op,Guid g){
    var p=await inbox[i].Reader.ReadAsync(ct);
    if(p.Kind!=k||p.Op!=op||p.Id!=g)throw new Exception($"Unexpected packet {i} {p.Kind} {p.Op}");
    return p.Bytes;
}
async Task<Guid> Start(byte k,bool reverse,bool decline=false){
    var source=reverse?B:A;var peer=reverse?A:B;
    var g=Guid.NewGuid();
    source.Send(k,1,g);
    await Next(reverse?0:1,k,1,g);
    source.Send(k,2,g);
    source.Send(k,4,g,new byte[640]);
    await Task.Delay(90,ct);
    Check(inbox.All(x=>x.Reader.Count==0),$"{k} no self-accept or early frame");
    byte op=(byte)(decline?3:2);
    peer.Send(k,op,g);
    await Next(0,k,op,g);await Next(1,k,op,g);
    Check(true,$"{(reverse?"B to A":"A to B")} {(k==1?"mic":"camera")} {(decline?"declined":"accepted")}");
    return g;
}
async Task Stop(byte k,Guid g){
    A.Send(k,3,g);await Next(0,k,3,g);await Next(1,k,3,g);
    B.Send(k,4,g,new byte[640]);await Task.Delay(80,ct);
    Check(inbox.All(x=>x.Reader.Count==0),"Stale frames blocked");
}
byte[] ImageFor(string who,int frame){
    using var bmp=new Bitmap(320,180);
    using var g=Graphics.FromImage(bmp);
    g.Clear(who=="A"?Color.FromArgb(15,84,166):Color.FromArgb(0,116,94));
    using var font=new Font("Segoe UI",15,FontStyle.Bold);
    g.DrawString("3TViewer   /   TEST "+frame.ToString("D3"),font,Brushes.White,15,12);
    g.DrawString("CAM "+who+(who=="A"?"   CUSTOMER":"   AGENT"),font,Brushes.White,15,70);
    g.FillEllipse(Brushes.Gold,12+frame*6%272,132,23,23);
    using var s=new MemoryStream();bmp.Save(s,ImageFormat.Jpeg);return s.ToArray();
}
byte[] Mic(string who){
    var data=File.ReadAllBytes(Path.Combine(root,who+".wav"));
    int pos=data.AsSpan().IndexOf("data"u8);
    if(BitConverter.ToInt32(data,24)!=16000||BitConverter.ToInt16(data,22)!=1||BitConverter.ToInt16(data,34)!=16)throw new Exception("PCM format");
    return data.AsSpan(pos+8,BitConverter.ToInt32(data,pos+4)).ToArray();
}
var ma=Mic("A");var mb=Mic("B");
var evidence=new List<object>();
async Task StreamBoth(Guid mic,Guid cam,int loops){
    using var left=new MemoryStream();using var right=new MemoryStream();
    for(int i=0;i<loops;i++){
        if(mic!=default){
            byte[] Block(byte[] pcm){var x=new byte[640];if(i*640<pcm.Length)Array.Copy(pcm,i*640,x,0,Math.Min(640,pcm.Length-i*640));return x;}
            var x=Block(ma);var y=Block(mb);
            A.Send(1,4,mic,x);B.Send(1,4,mic,y);
            var ra=await Next(0,1,4,mic);var rb=await Next(1,1,4,mic);
            if(!ra.SequenceEqual(y)||!rb.SequenceEqual(x))throw new Exception("PCM mismatch");
            left.Write(ra);right.Write(rb);
        }
        if(cam!=default&&i%5==0){
            var x=ImageFor("A",i/5);var y=ImageFor("B",i/5);
            A.Send(2,4,cam,x);B.Send(2,4,cam,y);
            var ra=await Next(0,2,4,cam);var rb=await Next(1,2,4,cam);
            if(!ra.SequenceEqual(y)||!rb.SequenceEqual(x))throw new Exception("JPEG mismatch");
            if(i%50==0){
                File.WriteAllBytes(Path.Combine(root,$"A-received-{i/5}.jpg"),ra);
                File.WriteAllBytes(Path.Combine(root,$"B-received-{i/5}.jpg"),rb);
            }
        }
        await Task.Delay(20,ct);
    }
    if(loops>=280){
        void Save(string receiver,MemoryStream s,byte[] original){
            var bytes=s.ToArray()[..original.Length];
            using var writer=new BinaryWriter(File.Create(Path.Combine(root,receiver+"-received.wav")));
            writer.Write("RIFF"u8);writer.Write(bytes.Length+36);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write(65537);
            writer.Write(16000);writer.Write(32000);writer.Write(1048578);writer.Write("data"u8);writer.Write(bytes.Length);writer.Write(bytes);
            evidence.Add(new{receiver,sent=Convert.ToHexString(SHA256.HashData(original)),received=Convert.ToHexString(SHA256.HashData(bytes))});
        }
        Save("A",left,mb);Save("B",right,ma);
    }
    Check(true,$"Exact cross-reception per side: {(mic==default?0:loops)} PCM packets, {(cam==default?0:(loops+4)/5)} JPEGs");
}
await Start(1,false,true);
var voice=await Start(1,true);await StreamBoth(voice,default,20);await Stop(1,voice);
var video=await Start(2,false);await StreamBoth(default,video,20);
foreach(var noCameraA in new[]{true,false}){
    var marker="3TV:no-camera"u8.ToArray();
    var jpeg=ImageFor(noCameraA?"B":"A",2);
    A.Send(2,4,video,noCameraA?marker:jpeg);
    B.Send(2,4,video,noCameraA?jpeg:marker);
    var atA=await Next(0,2,4,video);
    var atB=await Next(1,2,4,video);
    Check(atA.SequenceEqual(noCameraA?jpeg:marker)&&atB.SequenceEqual(noCameraA?marker:jpeg),
        "One camera: receive-only client "+(noCameraA?"A":"B")+" received peer JPEG");
}
await Stop(2,video);
voice=await Start(1,false);video=await Start(2,true);
await StreamBoth(voice,video,(Math.Max(ma.Length,mb.Length)+639)/640);
await Stop(2,video);await StreamBoth(voice,default,10);
cb.Abort();await Next(0,1,3,voice);
Check(true,"Disconnect stops remaining mic");
await Act(a,new("end",id));
Check(await desk.CallOwner(id,b,ct)==0,"Ended job denied");
ca.Abort();await timeout.CancelAsync();
try{await Task.WhenAll(readers);}catch(Exception e)when(e is WebSocketException or OperationCanceledException){}
await app.StopAsync();
File.WriteAllText(Path.Combine(root,"report.json"),JsonSerializer.Serialize(new{source="Synthetic SAPI PCM and generated JPEG, localhost, no physical devices, no screen",log,evidence},new JsonSerializerOptions{WriteIndented=true}));
record Packet(byte Kind,byte Op,Guid Id,byte[] Bytes);
