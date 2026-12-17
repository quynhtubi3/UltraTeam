using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class RememberedCredentialTests {
    [Fact] public void ReusedChatSlotCannotShowThePreviousPeersComputerName(){
        var chat=new ThreeTView.Desktop.ViewModels.ChatViewModel(_=>Task.CompletedTask);chat.SetReady(true);chat.SetPeerComputerName("PREVIOUS-PC");
        using var workspace=new ThreeTView.Desktop.ViewModels.ChatWorkspaceViewModel();workspace.Upsert("slot","12345678",chat);
        Assert.Contains("PREVIOUS-PC",workspace.Recipients.Single(item=>!item.IsAll).Name);
        chat.SetReady(false);workspace.Upsert("slot","87654321",chat);
        Assert.Empty(chat.PeerComputerName);Assert.Equal("87654321",workspace.Recipients.Single(item=>!item.IsAll).Name);
    }
    [Fact] public void SuccessCredentialsSurviveRestartAreBoundedAndCanBeCleared(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-vault-"+Guid.NewGuid().ToString("N"));
        try{
            var local=new LocalStore(root);var store=new RememberedCredentialStore(local);var ids=Enumerable.Range(0,10).Select(i=>(20000000+i).ToString()).ToHashSet();
            foreach(var id in ids)store.Remember(id,"5891",ids);
            var reopened=new RememberedCredentialStore(local);Assert.True(reopened.TryGet("20000000",out var pin));Assert.Equal("5891",pin);
            var cipher=Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root,"remembered-partners.dpapi")));Assert.DoesNotContain("5891",cipher);Assert.DoesNotContain("20000000",cipher);
            reopened.Remember("30000000","6789",new HashSet<string>{"30000000"});Assert.False(reopened.TryGet("20000000",out _));Assert.True(reopened.TryGet("30000000",out _));
            reopened.Clear();Assert.False(store.TryGet("30000000",out _));
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact] public void InvalidOrCorruptCredentialsNeverRestore(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-vault-"+Guid.NewGuid().ToString("N"));
        try{var store=new RememberedCredentialStore(new LocalStore(root));store.Remember("12345678","0123",new HashSet<string>{"12345678"});Assert.False(store.TryGet("12345678",out _));File.WriteAllBytes(Path.Combine(root,"remembered-partners.dpapi"),[1,2,3]);Assert.False(store.TryGet("12345678",out _));}
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact] public void SavedSecretsAndPeerNamesAreExcludedFromSupportReports(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-vault-"+Guid.NewGuid().ToString("N"));
        try{var local=new LocalStore(root);new RememberedCredentialStore(local).Remember("12345678","5891",new HashSet<string>{"12345678"});
            Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="peer-name",name="PRIVATE-PC"})));
            SupportReport.Save(root,Path.Combine(root,"support.zip"));using var zip=ZipFile.OpenRead(Path.Combine(root,"support.zip"));Assert.DoesNotContain(zip.Entries,e=>e.Name.Contains("dpapi"));foreach(var entry in zip.Entries){using var reader=new StreamReader(entry.Open());var text=reader.ReadToEnd();Assert.DoesNotContain("\"Password\"",text);Assert.DoesNotContain("PRIVATE-PC",text);}
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Theory][InlineData("DESKTOP-ABC",true)][InlineData("PRIVATE\nPC",false)][InlineData("PC\u202e",false)][InlineData("",false)]
    public void PeerDisplayLabelsCannotContainControlOrDirectionCharacters(string name,bool valid)=>Assert.Equal(valid,PeerDisplayName.Valid(name));
}
