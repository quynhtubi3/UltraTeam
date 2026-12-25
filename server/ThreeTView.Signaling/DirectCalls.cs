using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ThreeTView.Signaling;

// The existing enrollment authenticates a public ID. A call grants no desktop access.
public sealed class DirectCalls
{
    sealed record Match(Guid Id,string Other,bool Caller);
    readonly Dictionary<string,TaskCompletionSource<Match>> available=[];
    readonly Dictionary<string,long> cooldown=[];
    readonly CallRelay relay=new();
    public async Task Listen(DesktopDirectory desktop,WebSocket ws,JsonElement hello,CancellationToken ct){
        var host=Json.Text(hello,"host",26);
        if(!DesktopDirectory.ProductHost(host))return;
        byte[] digest=SHA256.HashData(Encoding.UTF8.GetBytes(Json.Text(hello,"token",256)));
        bool Valid()=>desktop.Credential(host) is {} credential &&
            CryptographicOperations.FixedTimeEquals(digest,Convert.FromHexString(credential.TokenSha256));
        if(!Valid()||desktop.PublicId(host[..24]) is not {} self)return;
        var slot=new TaskCompletionSource<Match>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(available)if(!available.TryAdd(self,slot))return;
        using var life=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=life.Token;
        async Task Write(object value)=>await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(value).AsMemory(),WebSocketMessageType.Text,true,token);
        try{
            await Write(new{state="ready"});
            var input=Json.Receive(ws,token);
            while(!slot.Task.IsCompleted){
                var done=await Task.WhenAny(input,slot.Task,Task.Delay(5000,token));
                token.ThrowIfCancellationRequested();
                if(!Valid())return;
                if(done!=input)continue;
                var target=Json.Text(await input,"dial",8);
                if(!DesktopDirectory.NumericId(target)||target==self)return;
                lock(available){
                    if(!slot.Task.IsCompleted&&available.TryGetValue(target,out var peer)&&!peer.Task.IsCompleted){
                        long now=Environment.TickCount64;
                        if(cooldown.GetValueOrDefault(self)<=now&&cooldown.GetValueOrDefault(target)<=now){
                            foreach(var key in cooldown.Where(x=>x.Value<=now).Select(x=>x.Key).ToArray())cooldown.Remove(key);
                            cooldown[self]=cooldown[target]=now+5000;
                            var id=Guid.NewGuid();
                            slot.SetResult(new(id,target,true));
                            peer.SetResult(new(id,self,false));
                        }
                    }
                }
                if(!slot.Task.IsCompleted){await Write(new{state="busy"});return;}
                input=Json.Receive(ws,token);
            }
            var match=await slot.Task;
            life.CancelAfter(10000);
            await Write(new{state="paired",peer=match.Other,caller=match.Caller});
            var response=await input;
            if(response.TryGetProperty("dial",out _))response=await Json.Receive(ws,token);
            if(Json.Text(response,"state",8)!="join"||!Valid())return;
            life.CancelAfter(Timeout.Infinite);
            await relay.Serve(ws,match.Id,0,match.Caller,_=>Task.FromResult(Valid()),token,true);
        }finally{lock(available)available.Remove(self);life.Cancel();}
    }
}
