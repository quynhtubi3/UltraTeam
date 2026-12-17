using System.Net.Http;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class ConnectionFailureTests {
    [Theory]
    [InlineData(HttpRequestError.NameResolutionError,"connection-dns")]
    [InlineData(HttpRequestError.ConnectionError,"connection-tcp")]
    [InlineData(HttpRequestError.SecureConnectionError,"connection-tls")]
    [InlineData(HttpRequestError.ProxyTunnelError,"connection-proxy")]
    public void NetworkErrorsAreClassifiedWithoutExceptionText(HttpRequestError error,string expected){
        var exception=new HttpRequestException(error,"SECRET https://private.invalid/token");
        var code=ConnectionFailure.Classify(exception);
        Assert.Equal(expected,code);Assert.DoesNotContain("SECRET",ConnectionFailure.Message(code));
        var line=SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="failure",code,password="SECRET"}));
        Assert.Contains(code,line!);Assert.DoesNotContain("SECRET",line!);
    }
    [Fact] public void CertificateReasonOnlyOverridesAnActualTlsFailure(){
        var tls=new HttpRequestException(HttpRequestError.SecureConnectionError);
        Assert.Equal("tls-pin",ConnectionFailure.Classify(tls,"tls-pin"));
        Assert.Equal("connection-tls",ConnectionFailure.Classify(tls,"SECRET"));
        Assert.Equal("connection-dns",ConnectionFailure.Classify(new HttpRequestException(HttpRequestError.NameResolutionError),"tls-pin"));
        Assert.Equal("connection-timeout",ConnectionFailure.Classify(new TaskCanceledException("SECRET")));
        Assert.DoesNotContain("SECRET",ConnectionFailure.Message("SECRET"));
    }
}
