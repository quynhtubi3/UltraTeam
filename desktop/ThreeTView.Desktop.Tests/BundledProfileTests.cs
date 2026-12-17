using System.IO;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class BundledProfileTests {
    [Fact] public void DefaultIsExplicitlyReadFromTheApplicationDirectory(){
        using var folder=new Folder();var profile=new ServiceProfile("wss://signal.example.com/ws",new string('a',64));
        File.WriteAllText(Path.Combine(folder.Path,"service-profile.json"),JsonSerializer.Serialize(profile,EnrollmentClient.Json));
        var result=ServiceProfile.BundledDefault(folder.Path);
        Assert.Equal(profile.Url,result.Url);Assert.False(result.Development);Assert.Null(result.TrustedRootFile);
    }
    [Fact] public void DevelopmentDefaultIsRejected(){
        using var folder=new Folder();var profile=new ServiceProfile("wss://localhost:8443/ws",new string('a',64),Development:true,Environment:"development");
        File.WriteAllText(Path.Combine(folder.Path,"service-profile.json"),JsonSerializer.Serialize(profile,EnrollmentClient.Json));
        Assert.Throws<System.IO.InvalidDataException>(()=>ServiceProfile.BundledDefault(folder.Path));
    }
    [Fact] public void MissingOrOversizedDefaultDoesNotFallBackToOldUserConfiguration(){
        using var folder=new Folder();Assert.Throws<System.IO.InvalidDataException>(()=>ServiceProfile.BundledDefault(folder.Path));
        File.WriteAllText(Path.Combine(folder.Path,"service-profile.json"),new string('x',16385));
        Assert.Throws<System.IO.InvalidDataException>(()=>ServiceProfile.BundledDefault(folder.Path));
    }
    private sealed class Folder:IDisposable {
        public string Path {get;}=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ThreeTViewBundled-"+Guid.NewGuid().ToString("N"));
        public Folder()=>Directory.CreateDirectory(Path);
        public void Dispose(){var resolved=System.IO.Path.GetFullPath(Path);if(!resolved.StartsWith(System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Fixture cleanup scope rejected");Directory.Delete(resolved,true);}
    }
}
