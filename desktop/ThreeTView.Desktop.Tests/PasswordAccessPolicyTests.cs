using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class PasswordAccessPolicyTests {
    [Theory][InlineData(true)][InlineData(false)]
    public void ProductHostNeverFallsBackToAPerSessionPrompt(bool enabled){
        var config=new JsonObject();
        PasswordAccessPolicy.Configure(config,enabled);
        Assert.True(config["passwordAccessOnly"]!.GetValue<bool>());
        Assert.Equal(enabled,config["passwordAccessEnabled"]!.GetValue<bool>());
    }
    [Theory][InlineData(true,true,true,true)][InlineData(false,true,true,false)][InlineData(true,false,true,false)][InlineData(true,true,false,false)]
    public void LocalConsentServerCapabilityAndProofAreAllRequired(bool local,bool supported,bool proof,bool expected)=>Assert.Equal(expected,PasswordAccessPolicy.Authorized(local,supported,JsonSerializer.SerializeToElement(new{sessionId=new string('A',32),passwordAccessAuthorized=proof})));
    [Fact] public void OldOrMalformedRequestsNeverEnableAccess(){foreach(var json in new[]{"{}","{\"passwordAccessAuthorized\":true,\"sessionId\":\"old\"}","{\"passwordAccessAuthorized\":\"true\",\"sessionId\":\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"}"})Assert.False(PasswordAccessPolicy.Authorized(true,true,JsonDocument.Parse(json).RootElement));}
    [Fact] public void NativeConfigurationDoesNotImplyServerProof(){var config=new JsonObject();PasswordAccessPolicy.Configure(config,true);Assert.Equal(1,config["passwordAccessProtocol"]!.GetValue<int>());Assert.True(config["passwordAccessEnabled"]!.GetValue<bool>());Assert.False(PasswordAccessPolicy.Authorized(true,true,JsonSerializer.SerializeToElement(new{sessionId=new string('A',32)})));}
}
