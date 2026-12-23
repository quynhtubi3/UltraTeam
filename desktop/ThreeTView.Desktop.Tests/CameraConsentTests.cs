using System.Text.Json;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using Xunit;

namespace ThreeTView.Desktop.Tests;

public sealed class CameraConsentTests {
    [Fact]
    public void UnsolicitedOrStaleSignalsCannotEnableCamera(){
        Exception? failure=null;
        var worker=new Thread(()=>{
            try{
                var chat=new ChatViewModel(_=>Task.CompletedTask,()=>{});
                var tools=chat.Tools;
                var owner=new NativeEngine();
                var stranger=new NativeEngine();
                var id=Guid.NewGuid().ToString("N");
                void Emit(NativeEngine source,long epoch,string signal)=>
                    tools.Observe(source,JsonSerializer.SerializeToElement(new {type="session-tool",chatEpoch=epoch,signal}),chat);
                Emit(owner,7,"ready");
                Assert.True(tools.Available);
                Emit(stranger,7,"cam:ask:"+id);
                Emit(owner,6,"cam:ask:"+id);
                Emit(owner,7,"cam:ask:invalid");
                Assert.Empty(chat.History);
                Emit(owner,7,"cam:on:"+id);
                Emit(owner,7,"cam:live");
                Assert.False(tools.CameraLive);
                Assert.False(tools.CameraPending);
                Emit(owner,7,"cam:ask:"+id);
                Assert.IsType<ChatInvitation>(Assert.Single(chat.History));
                Assert.False(tools.CameraLive);
                Emit(owner,7,"closed");
                Assert.False(tools.Available);
                Assert.False(tools.CameraLive);
                Assert.False(tools.CameraPending);
            }catch(Exception ex){failure=ex;}
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();Assert.True(worker.Join(10000));
        if(failure!=null)throw failure;
    }
}
