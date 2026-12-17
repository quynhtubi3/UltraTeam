using System.Net;
using System.Text.Json;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class PublicListenerTests {
    private static ServerSettings Public()=>new(8443,"unused.pfx","fixture-password",[],ListenAddress:"123.30.158.166",EnableDesktopEnrollment:true,AllowLegacyCredentials:false,StateDirectory:Path.Combine(Path.GetTempPath(),"3tview-public-state"),AllowPublicListener:true);
    [Fact] public void PublicBindRequiresExplicitOptIn(){var settings=Public() with {AllowPublicListener=false};Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(settings));}
    [Fact] public void ExplicitPublicTlsEnrollmentConfigurationIsAccepted(){var settings=Public();ServerConfiguration.Validate(settings);Assert.Equal(IPAddress.Parse("123.30.158.166"),ServerConfiguration.ListenerAddress(settings));}
    [Theory][InlineData("0.0.0.0")][InlineData("0.1.2.3")][InlineData("127.0.0.1")][InlineData("169.254.1.2")][InlineData("224.0.0.1")][InlineData("240.0.0.1")][InlineData("255.255.255.255")][InlineData("::")][InlineData("::ffff:123.30.158.166")][InlineData("123.30.158.166.example.invalid")][InlineData("127.1")]
    public void RejectsAmbiguousOrUnsafeAddresses(string address)=>Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Public() with {ListenAddress=address}));
    [Fact] public void PublicBindCannotUseProxyMode()=>Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Public() with {BehindProxy=true,TrustedProxies=["127.0.0.1"]}));
    [Fact] public void PublicOptInAlsoRejectsLoopbackProxy()=>Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Public() with {BehindProxy=true,TrustedProxies=["127.0.0.1"],ListenAddress="127.0.0.1"}));
    [Fact] public void PublicRequiresTls()=>Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Public() with {CertificatePassword=""}));
    [Fact] public void PublicDisablesLegacyTokens()=>Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Public() with {AllowLegacyCredentials=true}));
    [Fact] public void PublicRequiresEnrollment()=>Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Public() with {EnableDesktopEnrollment=false}));
    [Fact] public void PublicRequiresState()=>Assert.Throws<InvalidOperationException>(()=>ServerConfiguration.Validate(Public() with {StateDirectory=null}));
    [Fact] public void OlderConfigRemainsLoopbackAndOptOut(){var settings=JsonSerializer.Deserialize<ServerSettings>("{\"port\":8443,\"certificateFile\":\"unused\",\"certificatePassword\":\"fixture\",\"devices\":[]}",Json.Options)!;Assert.False(settings.AllowPublicListener);ServerConfiguration.Validate(settings);Assert.Equal(IPAddress.Loopback,ServerConfiguration.ListenerAddress(settings));}
}
