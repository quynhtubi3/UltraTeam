using System.IO;
using System.Security.Cryptography;
using Xunit;

namespace ThreeTView.Desktop.Tests;

public sealed class ProfilePathsTests {
    [Fact] public void NewInstallationUsesProductName() {
        using var folder=new Folder();
        Assert.Equal(Path.Combine(folder.Path,"3TView"),ProfilePaths.DefaultRoot(folder.Path));
    }
    [Fact] public void BrandingUpgradeReusesLegacyIdentityWithoutCopyingOrWriting() {
        using var folder=new Folder();
        var legacy=Path.Combine(folder.Path,"NovaRemote");Directory.CreateDirectory(legacy);
        var identity=Path.Combine(legacy,"identity.dpapi");File.WriteAllBytes(identity,[1,2,3]);
        Assert.Equal(legacy,ProfilePaths.DefaultRoot(folder.Path));
        Assert.Equal(new byte[]{1,2,3},File.ReadAllBytes(identity));
        Assert.False(Directory.Exists(Path.Combine(folder.Path,"3TView")));
    }
    [Fact] public void ExistingNewProfileIsNeverOverwrittenByLegacyProfile() {
        using var folder=new Folder();
        foreach(var name in new[]{"NovaRemote","3TView"}) {
            var directory=Path.Combine(folder.Path,name);Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"service-profile.json"),name);
        }
        Assert.Equal(Path.Combine(folder.Path,"3TView"),ProfilePaths.DefaultRoot(folder.Path));
        Assert.Equal("3TView",File.ReadAllText(Path.Combine(folder.Path,"3TView","service-profile.json")));
    }
    [Fact] public void LegacyDpapiIdentityKeepsTheSameDeviceIdAfterRename() {
        using var folder=new Folder();
        var store=new Services.LocalStore(Path.Combine(folder.Path,"NovaRemote"));
        using var legacyKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var expected=Convert.ToHexString(SHA256.HashData(legacyKey.ExportSubjectPublicKeyInfo()))[..24];
        var plain=legacyKey.ExportPkcs8PrivateKey();
        try{store.Write("identity.dpapi",ProtectedData.Protect(plain,"NovaRemote.identity.v1"u8.ToArray(),DataProtectionScope.CurrentUser));}
        finally{CryptographicOperations.ZeroMemory(plain);}
        using var current=new Services.DeviceIdentity(new Services.LocalStore(ProfilePaths.DefaultRoot(folder.Path)));
        Assert.Equal(expected,current.DeviceId);
    }
    private sealed class Folder:IDisposable {
        public string Path {get;}=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ThreeTViewProfileTests-"+Guid.NewGuid().ToString("N"));
        public void Dispose(){if(Directory.Exists(Path))Directory.Delete(Path,true);}
    }
}
