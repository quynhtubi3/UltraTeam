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
    private Window? window;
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
    public void Close(){inviteEngine=null;inviteEpoch=0;Request.Refresh();window?.Close();}
    public async void Observe(NativeEngine engine,JsonElement value,string peer,bool viewer=false){
        var kind=value.GetProperty("type").GetString();
        if(kind=="role-invite-ready" && !viewer){
            inviteEngine=value.TryGetProperty("hostRoleInvite",out var capability) && capability.GetBoolean()?engine:null;
            inviteEpoch=value.GetProperty("roleEpoch").GetInt64();
            Request.Refresh();
        }
        if(kind=="permission" && value.GetProperty("permission").GetString()!="view-control"){Close();return;}
        if(kind=="role-invite-result"){
            if(value.GetProperty("inviteId").GetString()==invitation)window?.Close();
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
        if(!viewer && !hostInvited){
            // The current viewer has locally requested to share its own desktop.
            invitation=id;
            try{await engine.SendAsync(new JsonObject{["type"]="role-answer",["roleEpoch"]=epoch,["inviteId"]=id,["accepted"]=true});}
            catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException){ }
            return;
        }
        window?.Close();
        var dialog=new Window{Title="3TViewer — Lời mời đổi vai",Width=380,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,ShowInTaskbar=true,Topmost=true,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        var panel=new StackPanel{Margin=new Thickness(18)};
        var question=new TextBlock{Text=viewer?"Cho phép "+peer+" điều khiển máy của bạn?":"Bạn có muốn điều khiển máy "+peer+"?",TextWrapping=TextWrapping.Wrap,FontSize=16};
        panel.Children.Add(question);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var no=new Button{Content="Từ chối"};var yes=new Button{Content="Đồng ý",Margin=new Thickness(8,0,0,0)};
        actions.Children.Add(no);actions.Children.Add(yes);panel.Children.Add(actions);dialog.Content=panel;
        var timer=new DispatcherTimer{Interval=remaining>TimeSpan.FromSeconds(30)?TimeSpan.FromSeconds(30):remaining};
        async Task Answer(bool accepted){
            if(window!=dialog)return;
            dialog.Close();
            try{await engine.SendAsync(new JsonObject{["type"]="role-answer",["roleEpoch"]=epoch,["inviteId"]=id,["accepted"]=accepted});}
            catch(Exception e) when(e is IOException or OperationCanceledException or ObjectDisposedException){ }
        }
        no.Click+=async(_,_)=>await Answer(false);
        yes.Click+=async(_,_)=>{
            if(!LocalConsentInput.IsLocalGesture()){
                question.Text="Hãy xác nhận ngay trên máy này bằng chuột hoặc bàn phím để đổi vai với máy "+peer+".";
                return;
            }
            if(expires<=DateTimeOffset.UtcNow){dialog.Close();return;}
            await Answer(true);
        };
        dialog.Closed+=(_,_)=>{timer.Stop();window=null;invitation=null;};
        timer.Tick+=(_,_)=>dialog.Close();
        window=dialog;invitation=id;dialog.Show();timer.Start();
    }
}
