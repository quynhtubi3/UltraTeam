using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
namespace ThreeTView.Desktop.Services;
// UI-thread reservation follows the authenticated server capability. Legacy
// sessions stay exclusive; concurrent input additionally needs native ownership.
public sealed class HostControlReservation:IDisposable {
    private int? owner;
    private bool concurrent;
    private readonly HashSet<int> owners=[];
    private readonly Dictionary<string,SafeFileHandle> inputLedgers=new(StringComparer.Ordinal);
    private bool disposed;
    private bool viewOnly;
    private readonly Dictionary<string,SafeWaitHandle> cleanupSignals=new(StringComparer.Ordinal);
    [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes {public uint Length;public nint Descriptor;public int Inherit;}
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text,uint revision,out nint descriptor,nint size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeWaitHandle CreateEventW(ref SecurityAttributes attributes,bool manualReset,bool initialState,string name);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeFileHandle CreateFileMappingW(nint file,ref SecurityAttributes attributes,uint protection,uint maximumHigh,uint maximumLow,string name);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeWaitHandle handle,uint milliseconds);
    // Keep poison alive across automatic native-worker replacement, until the
    // operator explicitly closes the desktop application. Never ResetEvent.
    public void ProtectHost(string host){
        if(disposed)throw new ObjectDisposedException(GetType().FullName);
        if(host.Length is <1 or >64 || host.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-'&&c!=':'))throw new ArgumentException("Invalid host identity");
        if(cleanupSignals.ContainsKey(host))return;
        using var identity=WindowsIdentity.GetCurrent();var sid=identity.User?.Value??throw new InvalidOperationException("No Windows owner");
        if(!ConvertStringSecurityDescriptorToSecurityDescriptorW("D:P(A;;GA;;;SY)(A;;GA;;;"+sid+")",1,out var descriptor,0))throw new Win32Exception(Marshal.GetLastWin32Error());
        try{
            var attributes=new SecurityAttributes{Length=(uint)Marshal.SizeOf<SecurityAttributes>(),Descriptor=descriptor};
            var handle=CreateEventW(ref attributes,true,false,"Local\\3TView.HostControl."+sid+"."+host+".poison");
            if(handle.IsInvalid){handle.Dispose();throw new Win32Exception(Marshal.GetLastWin32Error());}
            var map=CreateFileMappingW(-1,ref attributes,4,0,4096,"Local\\3TView.HostControl."+sid+"."+host+".shared-input-v1");
            if(map.IsInvalid){map.Dispose();handle.Dispose();throw new Win32Exception(Marshal.GetLastWin32Error());}inputLedgers.Add(host,map);cleanupSignals.Add(host,handle);
        }finally{LocalFree(descriptor);}
    }
    public event Action? Changed;
    public void RestrictToViewOnly(){viewOnly=true;Changed?.Invoke();}
    public void SetConcurrent(bool enabled){if(concurrent==enabled)return;concurrent=enabled;Changed?.Invoke();}
    public bool Available(int slot)=>slot is >=0 and <=3 && !disposed && !viewOnly && cleanupSignals.Values.All(handle=>WaitForSingleObject(handle,0)==258) && (concurrent || owner is null || owner==slot);
    public bool Acquire(int slot){if(!Available(slot))return false;if(owners.Add(slot)){owner=slot;Changed?.Invoke();}return true;}
    public void Release(int slot){if(!owners.Remove(slot))return;owner=owners.Count>0?owners.First():null;Changed?.Invoke();}
    public void Dispose(){if(disposed)return;disposed=true;foreach(var signal in cleanupSignals.Values)signal.Dispose();cleanupSignals.Clear();foreach(var map in inputLedgers.Values)map.Dispose();inputLedgers.Clear();owners.Clear();owner=null;}
}
