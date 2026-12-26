using System.Net.WebSockets;
using System.Threading.Channels;

namespace ThreeTView.Signaling;

public sealed partial class SupportDirectory
{
    readonly CallRelay calls=new();
    async Task RunCall(WebSocket ws,string ip,CancellationToken ct){
        if(desk==null)return;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(10000);
        var join=await Json.Receive(ws,timeout.Token);
        var proof=Json.Text(join,"proof",4096);
        if(!Guid.TryParse(Json.Text(join,"job",36),out var id))return;
        var actor=Resolve(proof,ip);
        if(join.TryGetProperty("group",out var group)&&group.ValueKind==System.Text.Json.JsonValueKind.True){
            int slot=await desk.CallSlot(id,actor,ct);
            if(slot<0)return;
            await calls.Group(ws,id,slot,async t=>await desk.CallSlot(id,Resolve(proof,ip),t)==slot,ct);
            return;
        }
        var staff=await desk.CallOwner(id,actor,ct);
        if(staff<=0)return;
        await calls.Serve(ws,id,staff,actor!.Staff!=null,async t=>
            await desk.CallOwner(id,Resolve(proof,ip),t)==staff,ct);
    }
}

public sealed partial class SupportDesk
{
    internal async Task<int> CallSlot(Guid id,Actor? actor,CancellationToken ct){
        await gate.WaitAsync(ct);
        try{
            if(actor==null||jobs==null||!jobs.TryGetValue(id,out var j)||j.Cancelled||j.Started==null||j.Ended!=null||j.Members is not {Length:>1 and <=4} members)return -1;
            if(actor.Client?.Id==j.CustomerId)return 0;
            int index=Array.FindIndex(members,m=>m.Id==actor.Staff?.Id);
            return index<0?-1:index+1;
        }finally{gate.Release();}
    }
    public async Task<int> CallOwner(Guid id,Actor? actor,CancellationToken ct){
        await gate.WaitAsync(ct);
        try{
            if(actor==null||jobs==null||!jobs.TryGetValue(id,out var j)||j.Cancelled||j.Started==null||j.Ended!=null)return 0;
            return actor.Staff?.Id==j.StaffId||actor.Client?.Id==j.CustomerId?j.StaffId:0;
        }finally{gate.Release();}
    }
}

// Binary envelope: device (mic=1, camera=2), operation, invitation GUID, optional media.
public sealed class CallRelay
{
    sealed class Peer(CancellationTokenSource stop){
        public readonly Channel<byte[]> Queue=Channel.CreateBounded<byte[]>(32);
        public void Send(byte[] data){if(!Queue.Writer.TryWrite(data))stop.Cancel();}
    }
    // Slots are assigned by the authenticated support roster, never by a client.
    readonly Dictionary<Guid,Dictionary<int,Channel<byte[]>>> groups=[];
    internal async Task Group(WebSocket socket,Guid job,int slot,Func<CancellationToken,Task<bool>> valid,CancellationToken ct){
        using var life=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=life.Token;
        var queue=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32){FullMode=BoundedChannelFullMode.DropOldest});
        Dictionary<int,Channel<byte[]>> room;
        lock(groups){
            if(!groups.TryGetValue(job,out var existing))groups[job]=existing=new();
            room=existing;
            if(!room.TryAdd(slot,queue))return;
        }
        long last=Environment.TickCount64;
        async Task Check(){
            while(await valid(token)&&Environment.TickCount64-Interlocked.Read(ref last)<15000){
                queue.Writer.TryWrite([0,0]);
                await Task.Delay(2000,token);
            }
        }
        async Task Write(){
            await foreach(var frame in queue.Reader.ReadAllAsync(token))
                await socket.SendAsync(frame.AsMemory(),WebSocketMessageType.Binary,true,token);
        }
        async Task Read(){
            var data=new byte[10018];
            int count=0;long start=0;var lastRequest=new Dictionary<int,long>();
            while(true){
                int n=0;
                while(true){
                    var part=await socket.ReceiveAsync(data.AsMemory(n),token);
                    if(part.MessageType!=WebSocketMessageType.Binary)return;
                    n+=part.Count;
                    if(part.EndOfMessage)break;
                    if(n>=data.Length)return;
                }
                var now=Environment.TickCount64;
                Interlocked.Exchange(ref last,now);
                if(now-start>=1000){count=0;start=now;}
                if(++count>110)return;
                if(n==2&&data[0]==0)continue;
                if(n==18&&data[0]==2&&data[1]==7){
                    int target=data[2];
                    if(target!=slot&&(!lastRequest.TryGetValue(target,out var sent)||now-sent>=500)){
                        lastRequest[target]=now;Array.Clear(data,2,16);data[2]=(byte)slot;
                        lock(groups)if(room.TryGetValue(target,out var to))to.Writer.TryWrite(data[..n]);
                    }
                    continue;
                }
                if(n<18||data[1]!=4||data[0] is not (1 or 2)||(data[0]==1?n!=658:n<22))return;
                Array.Clear(data,2,16);data[2]=(byte)slot;
                var packet=data[..n];
                lock(groups)foreach(var member in room)if(member.Key!=slot)member.Value.Writer.TryWrite(packet);
            }
        }
        var tasks=new[]{Read(),Write(),Check()};
        try{await Task.WhenAny(tasks);}
        finally{
            lock(groups){room.Remove(slot);if(room.Count==0)groups.Remove(job);}
            life.Cancel();
            try{await Task.WhenAll(tasks);}catch(OperationCanceledException){}catch(WebSocketException){}
        }
    }
    sealed record Offer(Guid Id,Peer Sender,long Until,bool Live=false);
    sealed class Room{
        public readonly Peer?[] Sides=new Peer?[2];
        public bool Chat;
        public readonly Offer?[] Offers=new Offer?[3];
        public void Stop(byte k){
            if(Offers[k] is not {} o)return;
            Offers[k]=null;
            foreach(var p in Sides)p?.Send([k,3,..o.Id.ToByteArray()]);
        }
    }
    readonly Dictionary<(Guid,int),Room> rooms=[];
    public async Task Serve(WebSocket ws,Guid job,int staff,bool agent,Func<CancellationToken,Task<bool>> valid,CancellationToken ct,bool direct=false){
        using var end=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=end.Token;
        var key=(job,staff);
        var me=new Peer(end);
        int side=agent?1:0;
        Room room;
        lock(rooms){
            if(!rooms.TryGetValue(key,out var current))rooms[key]=current=new();
            room=current;
            if(room.Sides[side]!=null)return;
            room.Sides[side]=me;
            if(direct&&room.Sides[1-side] is {} other){me.Send([0,1]);other.Send([0,1]);}
        }
        async Task Write(){
            await foreach(var b in me.Queue.Reader.ReadAllAsync(token))
                await ws.SendAsync(b.AsMemory(),WebSocketMessageType.Binary,true,token);
        }
        long last=Environment.TickCount64,joined=last;
        async Task Check(){
            while(await valid(token)&&Environment.TickCount64-Interlocked.Read(ref last)<15000){
                lock(rooms){
                    if(direct&&!room.Chat&&Environment.TickCount64-joined>45000)return;
                    for(byte k=1;k<=2;k++)if(room.Offers[k] is {Live:false} o&&o.Until<=Environment.TickCount64)room.Stop(k);
                    me.Send([0,0]);
                }
                await Task.Delay(2500,token);
            }
        }
        async Task Read(){
            var buf=new byte[10018];
            long start=0;
            int count=0;
            while(true){
                int n=0;
                while(true){
                    var r=await ws.ReceiveAsync(buf.AsMemory(n),token);
                    if(r.MessageType!=WebSocketMessageType.Binary)return;
                    n+=r.Count;
                    if(r.EndOfMessage)break;
                    if(n>=buf.Length)return;
                }
                long now=Environment.TickCount64;
                Interlocked.Exchange(ref last,now);
                if(now-start>=1000){start=now;count=0;}
                if(++count>110)return;
                if(n==2&&buf[0]==0)continue;
                if(direct&&n is >18 and <=2066&&buf[0]==3&&buf[1]==5){
                    lock(rooms)if(room.Chat&&room.Sides[1-side] is {} recipient){
                        recipient.Send(buf[..n]);buf[1]=6;me.Send(buf[..n]);
                    }
                    continue;
                }
                if(n<18||buf[0] is <1 or >2)return;
                byte k=buf[0],op=buf[1];
                var id=new Guid(buf.AsSpan(2,16));
                if(id==Guid.Empty||op!=4&&n!=18)return;
                lock(rooms){
                    var peer=room.Sides[1-side];
                    var o=room.Offers[k];
                    if(op==1){
                        if(peer==null||o!=null)me.Send([k,3,..id.ToByteArray()]);
                        else{room.Offers[k]=new(id,me,now+30000);peer.Send(buf[..n]);}
                    }else if(o!=null&&o.Id==id&&peer!=null){
                        if(op==3){
                            room.Stop(k);
                            if(direct&&!room.Chat&&room.Offers[1]==null&&room.Offers[2]==null){
                                me.Send([0,2]);peer.Send([0,2]);
                            }
                        }
                        else if(op==2&&!o.Live&&o.Sender!=me&&now<o.Until){
                            room.Chat=true;
                            room.Offers[k]=o with{Live=true};
                            me.Send(buf[..n]);peer.Send(buf[..n]);
                        }else if(op==4&&o.Live&&(k==1?n==658:n>21))peer.Send(buf[..n]);
                    }
                }
            }
        }
        var tasks=new[]{Write(),Read(),Check()};
        try{await Task.WhenAny(tasks);}
        finally{
            lock(rooms){
                room.Sides[side]=null;
                room.Stop(1);room.Stop(2);
                if(room.Sides[1-side]==null)rooms.Remove(key);
                else if(direct)room.Sides[1-side]!.Send([0,2]);
            }
            end.Cancel();
            try{await Task.WhenAll(tasks);}catch(OperationCanceledException){}catch(WebSocketException){}
        }
    }
}
