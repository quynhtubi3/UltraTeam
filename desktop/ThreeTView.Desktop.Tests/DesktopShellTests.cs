using System.Reflection;
using System.Runtime.InteropServices;
using ThreeTView.Desktop;
using Xunit;

namespace ThreeTView.Desktop.Tests;
public sealed class DesktopShellTests {
    [DllImport("shell32.dll",ExactSpelling=true)]
    private static extern int GetCurrentProcessExplicitAppUserModelID(out nint appId);

    [Fact] public void ShellAcceptsAndReturnsTheExplicitProductIdentity(){
        var shell=typeof(App).Assembly.GetType("ThreeTView.Desktop.Services.DesktopShell",throwOnError:true)!;
        shell.GetMethod("Initialize",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,null);
        nint value=0;
        try{
            Marshal.ThrowExceptionForHR(GetCurrentProcessExplicitAppUserModelID(out value));
            Assert.Equal("ThreeTView.Desktop",Marshal.PtrToStringUni(value));
        }finally{Marshal.FreeCoTaskMem(value);}
    }
}
