using System.Runtime.InteropServices;

namespace ThreeTView.Desktop.Services;

internal static class DesktopShell {
    // Keep this stable and identical to the installer's shortcut AppUserModelID.
    internal const string ApplicationId="ThreeTView.Desktop";

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    internal static void Initialize()=>Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(ApplicationId));
}
