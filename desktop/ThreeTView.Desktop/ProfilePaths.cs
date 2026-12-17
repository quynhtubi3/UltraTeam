using System.IO;

namespace ThreeTView.Desktop;

public static class ProfilePaths {
    // Reuse an existing identity/profile in place. Do not copy private keys or
    // overwrite a separately created 3TView profile during a branding upgrade.
    public static string DefaultRoot(string localApplicationData) {
        var current=Path.Combine(localApplicationData,"3TView");
        var legacy=Path.Combine(localApplicationData,"NovaRemote");
        bool HasProfile(string directory)=>File.Exists(Path.Combine(directory,"identity.dpapi")) || File.Exists(Path.Combine(directory,"service-profile.json"));
        return !HasProfile(current) && HasProfile(legacy)?legacy:current;
    }
}
