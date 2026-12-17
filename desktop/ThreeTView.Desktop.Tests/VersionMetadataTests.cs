using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class VersionMetadataTests {
    [Fact] public void AssemblyMetadataMatchesVersionProps() {
        var assembly=typeof(AppInfo).Assembly;
        Assert.Equal(Property("ThreeTViewApplicationVersion"),AppInfo.ApplicationVersion);
        Assert.Equal(Property("ThreeTViewApplicationVersion"),Metadata("ApplicationVersion"));
        Assert.Equal(Version.Parse(Property("ThreeTViewAssemblyVersion")),assembly.GetName().Version);
        Assert.Equal(Property("ThreeTViewFileVersion"),assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version);
        Assert.Equal(Property("ThreeTViewFileVersion"),AppInfo.FileVersion);
        Assert.Equal(Property("ThreeTViewReleaseChannel"),AppInfo.ReleaseChannel);
        Assert.Equal(Property("ThreeTViewReleaseChannel"),Metadata("ReleaseChannel"));
        Assert.Equal(Property("ThreeTViewCopyright"),assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright);
        Assert.Equal(Property("ThreeTViewProductName"),assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product);
    }
    [Fact] public void ApplicationVersionIsSemanticAndCommitStaysSeparate() {
        Assert.Matches(new Regex(@"^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$"),AppInfo.ApplicationVersion);
        Assert.DoesNotContain("+",AppInfo.ApplicationVersion);
        Assert.Equal(AppInfo.ApplicationVersion,typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        Assert.Matches(new Regex("^([0-9a-f]{40}|unknown)$"),AppInfo.GitCommit);
    }
    [Fact] public void ReleaseChannelMatchesVersionSuffix() {
        var prerelease=AppInfo.ApplicationVersion.Contains('-');
        Assert.True(AppInfo.ReleaseChannel is "Preview" or "Stable");
        if(AppInfo.ReleaseChannel=="Preview")Assert.True(prerelease,"Preview releases need a semver pre-release suffix");
        if(AppInfo.ReleaseChannel=="Stable")Assert.False(prerelease,"Stable releases must not carry a pre-release suffix");
    }
    [Fact] public void ApplicationManifestMatchesAssemblyVersion() {
        var manifest=XDocument.Load(Path.Combine(Root,"desktop","ThreeTView.Desktop","app.manifest"));
        var identity=manifest.Descendants().Single(e=>e.Name.LocalName=="assemblyIdentity");
        var declared=identity.Attribute("version")?.Value;
        Assert.Equal(typeof(AppInfo).Assembly.GetName().Version?.ToString(4),declared);
    }
    private static readonly string Root=FindRoot();
    private static string FindRoot() {
        for(var directory=new DirectoryInfo(AppContext.BaseDirectory);directory is not null;directory=directory.Parent)
            if(File.Exists(Path.Combine(directory.FullName,"version.props")))return directory.FullName;
        throw new InvalidOperationException("Repository root containing version.props was not found");
    }
    private static string Property(string name)=>XDocument.Load(Path.Combine(Root,"version.props")).Root!.Elements().SelectMany(element=>element.Elements()).Single(element=>element.Name.LocalName==name).Value;
    private static string? Metadata(string key)=>typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(attribute=>attribute.Key==key)?.Value;
}
