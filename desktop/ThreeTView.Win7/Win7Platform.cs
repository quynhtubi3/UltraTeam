global using ThreeTView.Win7;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;

namespace ThreeTView.Win7;

internal static class Win7Platform
{
    [DllImport("kernel32.dll")]
    private static extern long GetTickCount64();

    extension(Environment)
    {
        public static long TickCount64 => GetTickCount64();
    }

    extension(double)
    {
        public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    extension(Path)
    {
        // Local absolute paths and UNC shares only. Never resolve a relative path
        // against the current working directory to turn it into an absolute path.
        public static bool IsPathFullyQualified(string? path)
        {
            if (path is not { Length: >= 3 }) return false;
            if (char.IsAsciiLetter(path[0]) && path[1]==':' && path[2] is '\\' or '/') return true;
            if (!path.StartsWith(@"\\",StringComparison.Ordinal) || path[2] is '?' or '.' or '\\') return false;
            int slash=path.IndexOf('\\',2);
            return slash>2 && slash+1<path.Length && path[slash+1]!='\\';
        }
    }

    internal static IEnumerable<(int Utf16SequenceLength,int Utf8SequenceLength)> EnumerateRunes(this string text)
    {
        for (int i=0; i<text.Length; i++)
        {
            if (char.IsSurrogatePair(text,i)) { i++; yield return (2,4); }
            else yield return (1,text[i]<128 ? 1 : text[i]<2048 ? 2 : 3);
        }
    }

    internal static HttpClientHandler CreatePublicHandler() => new()
    {
        AllowAutoRedirect=false, UseCookies=false, UseProxy=false, Credentials=null,
        CheckCertificateRevocationList=true, SslProtocols=System.Security.Authentication.SslProtocols.Tls12
    };

    internal static NamedPipeServerStream CreateLocalPipe(string name, int bytes,int instances=1)
    {
        using var identity=WindowsIdentity.GetCurrent();
        var user=identity.User ?? throw new UnauthorizedAccessException();
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.SetOwner(user);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(user,PipeAccessRights.FullControl,AccessControlType.Allow));
        return new NamedPipeServerStream(name,PipeDirection.InOut,instances,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,bytes,bytes,acl);
    }
}

internal sealed class Win7FolderDialog
{
    public string Title {get;set;} = "";
    public string FolderName {get;private set;} = "";
    private sealed class Owner(Window window) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle => new WindowInteropHelper(window).Handle;
    }

    public bool ShowDialog(Window window)
    {
        using var dialog=new System.Windows.Forms.FolderBrowserDialog { Description=Title };
        if (dialog.ShowDialog(new Owner(window))!=System.Windows.Forms.DialogResult.OK) return false;
        FolderName=dialog.SelectedPath;
        return true;
    }
}
