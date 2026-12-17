using System.Runtime.InteropServices;
using System.IO;
using System.Text.Json;
using ThreeTView.Desktop.Views;
using ThreeTView.Desktop.ViewModels;
using Xunit;

namespace ThreeTView.Desktop.Tests;

public sealed class DirectFilesAndDisplaysTests {
    [Fact]
    public void LoginHintIsLimitedToInitialPairing(){
        Assert.Contains("Sai mật khẩu",RemoteSession.LoginHint("pin-incorrect",true,false));
        Assert.Contains("hết hạn",RemoteSession.LoginHint("pin-expired",true,false));
        Assert.Contains("Tạm khóa",RemoteSession.LoginHint("pin-cooldown",true,false));
        Assert.Contains("ID không tồn tại",MainViewModel.LookupHint(null,false));
        Assert.Contains("ngoại tuyến",MainViewModel.LookupHint("known",false));
        Assert.Empty(MainViewModel.LookupHint("known",true));
        Assert.Contains("từ chối",RemoteSession.LoginHint("pair-rejected",true,false));
        Assert.Contains("mạng",RemoteSession.LoginHint("session-failed",true,false));
        Assert.Empty(RemoteSession.LoginHint("session-failed",true,true));
        Assert.Empty(RemoteSession.LoginHint("ice-timeout",true,false));
    }

    internal static void OleSurfaceAcceptsFileCopiesOnlyAndReleasesRegistration(){
        var surface=new NativeSurface();
        var window=new System.Windows.Window{Content=surface,Width=80,Height=80,ShowInTaskbar=false,ShowActivated=false};
        try{
            window.Show();
            var field=typeof(NativeSurface).GetField("dropTarget",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
            var registered=Assert.IsType<SurfaceFileDrop>(field.GetValue(surface));
            var unknown=Marshal.GetIUnknownForObject(registered);
            try{
                var iid=typeof(ISurfaceDropTarget).GUID;
                Assert.Equal(0,Marshal.QueryInterface(unknown,in iid,out var ole));
                Marshal.Release(ole);
            }finally{Marshal.Release(unknown);}
            string[]? received=null;
            var target=new SurfaceFileDrop(paths=>received=paths);
            var data=new System.Windows.DataObject();
            data.SetText("Chào bạn");
            Assert.Null(DirectFiles.ReadPaste(data,false));
            Assert.Equal("Chào bạn",Assert.Single(DirectFiles.ReadPaste(data,true)!.Value.Parts!));
            var local=typeof(NativeSurface).Assembly.Location;
            data.SetData(System.Windows.DataFormats.FileDrop,new[]{local});
            // File offers are local UI actions even while the keyboard focus ACK is pending.
            var waiting=DirectFiles.ReadPaste(data,false)!.Value;
            Assert.True(waiting.Files);
            Assert.Equal(local,Assert.Single(waiting.Parts!));
            var paste=DirectFiles.ReadPaste(data,true)!.Value;
            Assert.True(paste.Files);
            Assert.Equal(local,Assert.Single(paste.Parts!));
            string[] names=[@"C:\Test\ảnh 1.txt",@"C:\Test\2.png"];
            data.SetData(System.Windows.DataFormats.FileDrop,names);
            uint effect=3;
            target.DragEnter(data,0,0,ref effect);
            Assert.Equal(1u,effect);
            target.Drop(data,0,0,ref effect);
            Assert.Equal(names,received);
            received=null;effect=2;
            target.DragEnter(data,0,0,ref effect);
            target.Drop(data,0,0,ref effect);
            Assert.Null(received);
            Assert.Equal(0u,effect);
            surface.Dispose();
            Assert.Null(field.GetValue(surface));
        }finally{window.Close();}
    }
    [Fact]
    public void ShellDropRetainsUnicodeNamesAndRejectsTooManyFiles(){
        string[]? Read(string[] paths){
            var bytes=System.Text.Encoding.Unicode.GetBytes(string.Join("\0",paths)+"\0\0");
            var block=Marshal.AllocHGlobal(20+bytes.Length);
            try{
                Marshal.Copy(new[]{20,0,0,0,1},0,block,5);
                Marshal.Copy(bytes,0,block+20,bytes.Length);
                return NativeSurface.ReadShellDrop(block);
            }finally{Marshal.FreeHGlobal(block);}
        }
        string[] names=[@"C:\A\ảnh mới.png",@"C:\B\Tệp 2.txt"];
        Assert.Equal(names,Read(names));
        Assert.Null(Read(Enumerable.Repeat(names[0],33).ToArray()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectOfferStopsAtSessionChangeAndNeverFansOut(bool group){
        var file=Path.GetTempFileName();
        try{
            var sent=new List<bool>();
            bool current=true;
            Task Record(bool grouped){sent.Add(grouped);current=false;return Task.CompletedTask;}
            var target=new FileTransferViewModel(_=>Record(false),(_,_,_)=>Task.CompletedTask,
                _=>Task.CompletedTask,_=>Task.CompletedTask){OfferInGroup=_=>Record(true)};
            target.SetPermission(true);
            target.SetReady(true);
            var old=target.Generation;
            target.SetReady(false);target.SetReady(true);
            await DirectFiles.SubmitAsync(target,old,[file],group,()=>current);
            Assert.Empty(sent);
            await DirectFiles.SubmitAsync(target,target.Generation,[file,file],group,()=>current);
            Assert.Equal(group,Assert.Single(sent));
            Assert.Equal(0,target.QueuedCount);
        }finally{File.Delete(file);}
    }
    [Fact]
    public void OnlyExistingFilesInBoundedBatches(){
        var dir=Directory.CreateTempSubdirectory();
        try{
            var file=Path.Combine(dir.FullName,"Hình ảnh thử.txt");
            File.WriteAllText(file,"fixture");
            Assert.True(DirectFiles.Valid([file]));
            Assert.False(DirectFiles.Valid([]));
            Assert.False(DirectFiles.Valid([dir.FullName]));
            Assert.False(DirectFiles.Valid([file,file+".missing"]));
            Assert.False(DirectFiles.Valid([@"\\invalid\share\sample.txt"]));
            Assert.False(DirectFiles.Valid(Enumerable.Repeat(file,33).ToArray()));
        }finally{dir.Delete(true);}
    }

    [Fact]
    public void DisplayMenuExcludesCurrentAndUnadvertisedOutputs(){
        var list=RemoteDisplays.Parse(JsonSerializer.SerializeToElement(new{count=3,index=1,displayEpoch=12}));
        Assert.NotNull(list);
        Assert.True(list.Allows(0));Assert.True(list.Allows(2));
        Assert.False(list.Allows(1));Assert.False(list.Allows(-1));Assert.False(list.Allows(3));
    }

    [Theory]
    [InlineData(1,0,1)]
    [InlineData(2,2,1)]
    [InlineData(2,-1,1)]
    [InlineData(33,0,1)]
    [InlineData(2,0,0)]
    public void InvalidOrSingleScreenHasNoMenu(int count,int index,int displayEpoch){
        Assert.Null(RemoteDisplays.Parse(JsonSerializer.SerializeToElement(new{count,index,displayEpoch})));
    }
}
