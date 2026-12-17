using System.Windows.Input;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class LocalTextPasteTests {
    [Fact] public void LocalPasteRequiresGestureAndDoesNotOverrideRemoteCopy(){
        Assert.True(LocalTextPaste.UseLocal(null,42,true));
        Assert.True(LocalTextPaste.UseLocal(41,42,true));
        Assert.False(LocalTextPaste.UseLocal(42,42,true));
        Assert.False(LocalTextPaste.UseLocal(null,0,true));
        Assert.False(LocalTextPaste.UseLocal(null,42,false));
    }
    [Fact] public void PreserveRemoteClipboardShortcuts(){
        Assert.True(LocalTextPaste.IsShortcut(Key.V,ModifierKeys.Control|ModifierKeys.Shift));
        Assert.False(LocalTextPaste.IsShortcut(Key.V,ModifierKeys.Control));
        Assert.False(LocalTextPaste.IsShortcut(Key.C,ModifierKeys.Control));
        Assert.False(LocalTextPaste.IsShortcut(Key.V,ModifierKeys.Control|ModifierKeys.Alt));
    }
    [Fact] public void KeepBoundariesAndExactUnicode(){
        var text=new string('a',127)+"👍"+new string('ệ',1919);
        var parts=LocalTextPaste.Split(text)!;
        Assert.Equal(text,string.Concat(parts));
        Assert.All(parts,p=>Assert.True(TextInputDelivery.IsValid(p)));
    }
    [Fact] public void RejectEntireInvalidPaste(){
        foreach(var suffix in new[]{"\r","\n","\t","\0","\uD800",new string('a',2049)})
            Assert.Null(LocalTextPaste.Split(new string('x',200)+suffix));
        Assert.Null(LocalTextPaste.Split(""));
    }
}
