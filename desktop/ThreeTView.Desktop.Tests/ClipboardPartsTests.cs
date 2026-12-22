using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public class ClipboardPartsTests {
    [Fact]
    public void UnicodeRoundTrip(){
        var source=new string('a',1949)+string.Concat(Enumerable.Repeat("🧡 Tiếng Việt\r\n",20000));
        var receiver=new ClipboardParts();
        var id=Guid.NewGuid().ToString("N");
        int n=0;
        foreach(var part in ClipboardParts.Split(source)){
            string frame=$"clip:b:{id}:{n}:{(part.Last?1:0)}:{part.Data}";
            Assert.True(frame.Length<=8040);
            Assert.True(receiver.Add(frame,out var receipt,out var result));
            Assert.Equal($"{id}:{n++}",receipt);
            Assert.Equal(part.Last?source:null,result);
        }
        Assert.True(n>100);
    }
    [Fact]
    public void NoPartialOrOutOfOrder(){
        var receiver=new ClipboardParts();
        var prefix="clip:b:"+Guid.NewGuid().ToString("N")+":";
        Assert.False(receiver.Add(prefix+"1:1:Yg==",out _,out _));
        Assert.True(receiver.Add(prefix+"0:0:YQ==",out _,out var partial));
        Assert.Null(partial);
        Assert.False(receiver.Add(prefix+"0:0:YQ==",out _,out _));
        Assert.False(receiver.Add(prefix+"2:1:Yg==",out _,out _));
        receiver.Clear();
        Assert.False(receiver.Add(prefix+"1:1:Yg==",out _,out _));
    }
}
