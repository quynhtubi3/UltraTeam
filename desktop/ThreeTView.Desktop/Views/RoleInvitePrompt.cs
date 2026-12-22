using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;

namespace ThreeTView.Desktop.Views;

// One prompt per Host worker. Do not hold the engine's observer queue while waiting for a click.
internal sealed class RoleInvitePrompt {
    private ChatInvitation? notice;
    private string? invitation;
    private NativeEngine? inviteEngine;
    private long inviteEpoch;
    public ViewModels.AsyncCommand Request {get;}
    public RoleInvitePrompt(){
        Request=new(async()=>{
            if(inviteEngine is {} worker && LocalConsentInput.IsLocalGesture())
                await worker.SendAsync(new JsonObject{["type"]="role-invite",["roleEpoch"]=inviteEpoch});
        },_=>Close(),()=>inviteEngine!=null);
    }
    public void Close(){inviteEngine=null;inviteEpoch=0;Request.Refresh();notice?.End();}
    public async void Observe(NativeEngine engine,JsonElement value,string peer,ViewModels.ChatViewModel chat,bool viewer=false){
        var kind=value.GetProperty("type").GetString();
        if(kind=="role-invite-ready" && !viewer){
            inviteEngine=value.TryGetProperty("hostRoleInvite",out var capability) && capability.GetBoolean()?engine:null;
            inviteEpoch=value.GetProperty("roleEpoch").GetInt64();
            Request.Refresh();
        }
        if(kind=="permission" && value.GetProperty("permission").GetString()!="view-control"){Close();return;}
        if(kind=="role-invite-result"){
            if(value.GetProperty("inviteId").GetString()==invitation)notice?.End();
            return;
        }
        if(kind is "failure" or "exited" or "session-ended" ||
           kind=="state" && value.GetProperty("state").GetString() is "Suspended" or "Backoff" or "Terminated"){
            Close();return;
        }
        if(kind!="role-invited")return;
        var hostInvited=value.TryGetProperty("hostInvited",out var origin) && origin.GetBoolean();
        if(viewer!=hostInvited)return;
        var id=value.GetProperty("inviteId").GetString();
        var epoch=value.GetProperty("roleEpoch").GetInt64();
        var expires=value.GetProperty("expires").GetDateTimeOffset();
        var remaining=expires-DateTimeOffset.UtcNow;
        if(remaining<=TimeSpan.Zero || epoch<=0 || string.IsNullOrEmpty(id) || id==invitation)return;
#if !SUPPORT_SDK
        if(!viewer && !hostInvited){
            // The current viewer has locally requested to share its own desktop.
            invitation=id;
            try{await engine.SendAsync(new JsonObject{["type"]="role-answer",["roleEpoch"]=epoch,["inviteId"]=id,["accepted"]=true});}
            catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException){ }
            return;
        }
#endif
        notice?.End();
        invitation=id;
        var until=DateTimeOffset.UtcNow.AddSeconds(30);
        notice=new ChatInvitation(chat.Tools.Target??chat,viewer?"Đổi vai · Cho phép "+peer+" điều khiển máy của bạn?":"Đổi vai · Bạn muốn điều khiển máy "+peer+"?",
            expires<until?expires:until,async accepted=>{
                if(invitation!=id || DateTimeOffset.UtcNow>=expires)return;
                try{await engine.SendAsync(new JsonObject{["type"]="role-answer",["roleEpoch"]=epoch,["inviteId"]=id,["accepted"]=accepted});}
                catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException){}
            });

    }
}
