using ThreeTView.Desktop.Services;
using Xunit;

namespace ThreeTView.Desktop.Tests;
public sealed class RemoteCredentialTextTests {
    [Fact] public void CopiedTextIsReadableAndRoundTrips(){
        var text=RemoteCredentialText.Format("12345678","4821");
        Assert.Equal("3TViewer\nID: 12345678\nMật khẩu: 4821",text);
        Assert.True(RemoteCredentialText.TryParse(text,out var credential,out var labeled));
        Assert.True(labeled);
        Assert.Equal("12345678",credential.Id);
        Assert.Equal("4821",credential.Password);
    }
    [Fact] public void AcceptsSpacedIdAndAsciiLabels(){
        Assert.True(RemoteCredentialText.TryParse("3TView\nID: 1234 5678\nPassword: 4821",out var credential,out var labeled));
        Assert.True(labeled);
        Assert.Equal("12345678",credential.Id);
        Assert.Equal("4821",credential.Password);
    }
    [Fact] public void IgnoresChatWrapperAndUsesLongestLabel(){
        var text="Máy của tôi\nID: 12345678\nMật khẩu tạm thời: 4821\nHết hạn 10:00";
        Assert.True(RemoteCredentialText.TryParse(text,out var credential,out var labeled));
        Assert.True(labeled);
        Assert.Equal("12345678",credential.Id);
        Assert.Equal("4821",credential.Password);
    }
    [Fact] public void AcceptsLegacyIdentityAndPassword(){
        var text="ID: AAAABBBBCCCCDDDDEEEEFFFF\nMật khẩu: AbCdEf123456";
        Assert.True(RemoteCredentialText.TryParse(text,out var credential,out var labeled));
        Assert.True(labeled);
        Assert.Equal("AAAABBBBCCCCDDDDEEEEFFFF",credential.Id);
        Assert.Equal("ABCDEF123456",credential.Password);
    }
    [Fact] public void ParsesBarePairWithoutAutoConnect(){
        Assert.True(RemoteCredentialText.TryParse("12345678 4821",out var credential,out var labeled));
        Assert.False(labeled);
        Assert.Equal("12345678",credential.Id);
        Assert.Equal("4821",credential.Password);
    }
    [Fact] public void RejectsLoneOrAmbiguousNumbers(){
        Assert.False(RemoteCredentialText.TryParse("4821",out _,out _));
        Assert.False(RemoteCredentialText.TryParse("01234567 4821",out _,out _));
        Assert.False(RemoteCredentialText.TryParse("12345678 0821",out _,out _));
        Assert.False(RemoteCredentialText.TryParse("Hẹn gặp lúc 10:30",out _,out _));
        Assert.False(RemoteCredentialText.TryParse(null,out _,out _));
    }
}
