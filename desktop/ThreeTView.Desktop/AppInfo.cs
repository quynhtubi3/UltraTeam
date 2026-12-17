using System.Reflection;
namespace ThreeTView.Desktop;
public static class AppInfo {
    private static readonly Assembly Self=typeof(AppInfo).Assembly;
    public static string ApplicationVersion {get;}=Metadata("ApplicationVersion") ?? Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0-unknown";
    public static string FileVersion {get;}=Self.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "0.0.0.0";
    public static string ReleaseChannel {get;}=Metadata("ReleaseChannel") ?? "Unknown";
    public static string GitCommit {get;}=Metadata("GitCommit") ?? "unknown";
    public static string ShortCommit {get;}=GitCommit.Length==40?GitCommit[..12]:GitCommit;
    public static string DisplayVersion=>$"{ApplicationVersion} · {ReleaseChannel}";
    public static string BuildIdentity=>$"Bản dựng {ShortCommit}";
    public static string AboutText=>$"3TViewer {DisplayVersion}";
    public static string DetailsText=>$"Phiên bản {ApplicationVersion}\nKênh phát hành {ReleaseChannel}\nCommit {GitCommit}\nFile version {FileVersion}";
    private static string? Metadata(string key)=>Self.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a=>a.Key==key)?.Value;
}
