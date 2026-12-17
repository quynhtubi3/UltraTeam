using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeTView.Signaling;
using Xunit;
namespace ThreeTView.Signaling.Tests;
public sealed class NumericIdentityTests {
    private static JsonElement Message(object value)=>JsonSerializer.SerializeToElement(value,Json.Options);
    private static DesktopEnrollmentReply Enroll(DesktopDirectory directory,ECDsa key,bool applicationPassword=false){
        var c=directory.Begin(new(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
        var signature=Convert.ToBase64String(key.SignData(Convert.FromBase64String(c.Challenge),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        return directory.Activate(directory.Verify(new(c.ChallengeId,signature)),applicationPassword);
    }
    [Fact] public void AllocatedIdsAreDistinctAndDoNotReplaceCryptographicIdentity(){
        var directory=new DesktopDirectory();var seen=new HashSet<string>();
        for(int i=0;i<32;i++){
            using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);var value=Enroll(directory,key);
            Assert.Matches("^[1-9][0-9]{7}$",value.PublicId!);Assert.True(seen.Add(value.PublicId!));
            Assert.Matches("^[1-9][0-9]{3}$",value.TemporaryPassword);
            Assert.Equal(value.DeviceId,directory.ResolveId(value.PublicId!));
            Assert.Equal(value.DeviceId+"_h",value.HostDeviceId);
        }
        Assert.Null(directory.ResolveId("01234567"));Assert.Null(directory.ResolveId("１２３４５６７８"));
    }
    [Fact] public void AliasSurvivesOfflineExpiryRestartAndPinRotation(){
        using var temp=new State();var clock=new Clock();using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var directory=new DesktopDirectory(clock,statePath:temp.File);var first=Enroll(directory,key);
        clock.Now+=TimeSpan.FromMinutes(31);directory.Expire();Assert.Null(directory.Credential(first.HostDeviceId));
        var restart=new DesktopDirectory(clock,statePath:temp.File);Assert.Null(restart.PersistenceError);
        Assert.Equal(first.DeviceId,restart.ResolveId(first.PublicId!));
        var current=Enroll(restart,key);Assert.Equal(first.PublicId,current.PublicId);
        using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);Assert.NotEqual(first.PublicId,Enroll(restart,other).PublicId);
    }
    [Fact] public void CorrectPinWorksAfterCooldownWithoutHostRotation(){
        using var temp=new State();var clock=new Clock();var directory=new DesktopDirectory(clock,1800,temp.File);
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var host=Enroll(directory,key);var viewer=Enroll(directory,other);
        var correct=Message(new{password=host.TemporaryPassword});
        for(int i=0;i<5;i++)Assert.False(directory.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password="0000"})));
        clock.Now+=TimeSpan.FromSeconds(899);
        Assert.False(directory.Pair(host.HostDeviceId,viewer.ViewerDeviceId,correct));
        clock.Now+=TimeSpan.FromSeconds(1);
        var restart=new DesktopDirectory(clock,1800,temp.File);
        Assert.True(restart.Pair(host.HostDeviceId,viewer.ViewerDeviceId,correct));
        Assert.False(restart.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password="0000"})));
        Assert.False(restart.Pair(host.HostDeviceId,viewer.ViewerDeviceId,correct));
    }
    [Fact] public void FiveFailuresLockPinAcrossViewersAndRestart(){
        using var temp=new State();var clock=new Clock();var directory=new DesktopDirectory(clock,statePath:temp.File);
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var a=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var b=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var host=Enroll(directory,key);var first=Enroll(directory,a);var second=Enroll(directory,b);
        foreach(var wrong in new[]{"0000","0123","１２３４","10000",""})Assert.False(directory.Pair(host.HostDeviceId,first.ViewerDeviceId,Message(new{password=wrong})));
        clock.Now+=TimeSpan.FromMinutes(2);var restart=new DesktopDirectory(clock,statePath:temp.File);
        Assert.False(restart.Pair(host.HostDeviceId,second.ViewerDeviceId,Message(new{password=host.TemporaryPassword})));
        var rotated=Enroll(restart,key);Assert.NotEqual(host.TemporaryPassword,rotated.TemporaryPassword);
        Assert.True(restart.Pair(rotated.HostDeviceId,second.ViewerDeviceId,Message(new{password=rotated.TemporaryPassword})));
    }
    [Fact] public void PreviousStateWithoutAliasesOrPasswordLengthLoadsUntilRotation(){
        using var temp=new State();using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var directory=new DesktopDirectory(statePath:temp.File);var host=Enroll(directory,key);var viewer=Enroll(directory,other);
        var state=JsonNode.Parse(System.IO.File.ReadAllText(temp.File))!.AsObject();state.Remove("aliases");
        foreach(var node in state["devices"]!.AsArray()){
            var row=node!.AsObject();row.Remove("passwordLength");row.Remove("applicationPassword");
            var salt=Convert.FromBase64String(row["salt"]!.GetValue<string>());
            row["digest"]=Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2("LEGACYPASS12",salt,100_000,HashAlgorithmName.SHA256,32));
        }
        System.IO.File.WriteAllText(temp.File,state.ToJsonString());
        var restart=new DesktopDirectory(statePath:temp.File);Assert.Null(restart.PersistenceError);
        Assert.True(restart.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password="LEGACYPASS12"})));
        var rotated=Enroll(restart,key);Assert.True(DesktopDirectory.NumericId(rotated.PublicId!));
        Assert.True(DesktopDirectory.NumericPassword(rotated.TemporaryPassword));
        Assert.False(restart.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password="LEGACYPASS12"})));
    }
    private sealed class Clock:TimeProvider {public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
    [Fact] public void ApplicationPinSurvivesAnHourOfRenewalsWithoutRotation(){
        var clock=new Clock();var directory=new DesktopDirectory(clock);using var hostKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var viewerKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var host=Enroll(directory,hostKey,true);var viewer=Enroll(directory,viewerKey,true);Assert.True(host.ApplicationPassword);
        for(int i=0;i<120;i++){
            clock.Now+=TimeSpan.FromSeconds(30);
            Assert.NotNull(directory.RenewApplication(new(host.DeviceId,host.HostToken)));
            Assert.NotNull(directory.RenewApplication(new(viewer.DeviceId,viewer.HostToken)));
            Assert.True(directory.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password=host.TemporaryPassword})));
        }
        Assert.True(directory.EndApplication(new(host.DeviceId,host.HostToken)));
        Assert.Null(directory.RenewApplication(new(host.DeviceId,host.HostToken)));
        Assert.False(directory.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password=host.TemporaryPassword})));
    }
    [Fact] public void RenewalCannotReviveExpiredOrRotatedApplicationCredentials(){
        var clock=new Clock();var directory=new DesktopDirectory(clock);using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);var old=Enroll(directory,key,true);
        Assert.Null(directory.RenewApplication(new(old.DeviceId,old.ViewerToken)));
        Assert.Null(directory.RenewApplication(new(old.DeviceId,new string('0',64))));
        clock.Now+=TimeSpan.FromSeconds(89);Assert.Null(directory.RenewApplication(new(old.DeviceId,old.HostToken)));
        var current=Enroll(directory,key,true);Assert.Null(directory.RenewApplication(new(old.DeviceId,old.HostToken)));
        Assert.False(directory.EndApplication(new(old.DeviceId,old.HostToken)));
        Assert.NotNull(directory.RenewApplication(new(current.DeviceId,current.HostToken)));
    }
    [Fact] public void ApplicationLeaseAndLockedPinSurviveServerRestartWithoutUnlocking(){
        using var temp=new State();var clock=new Clock();var directory=new DesktopDirectory(clock,statePath:temp.File);
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var host=Enroll(directory,key,true);var viewer=Enroll(directory,other,true);
        for(int i=0;i<5;i++)Assert.False(directory.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password="0000"})));
        var restart=new DesktopDirectory(clock,statePath:temp.File);Assert.Null(restart.PersistenceError);
        Assert.NotNull(restart.RenewApplication(new(host.DeviceId,host.HostToken)));
        Assert.False(restart.Pair(host.HostDeviceId,viewer.ViewerDeviceId,Message(new{password=host.TemporaryPassword})));
        clock.Now+=TimeSpan.FromSeconds(91);Assert.Null(restart.RenewApplication(new(host.DeviceId,host.HostToken)));
        Assert.Null(restart.Credential(host.HostDeviceId));
    }
    private sealed class State:IDisposable {
        private readonly string root=Path.Combine(Path.GetTempPath(),"ThreeTViewNumeric-"+Guid.NewGuid().ToString("N"));
        public string File=>Path.Combine(root,"devices.json");
        public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
