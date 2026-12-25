using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;

namespace ThreeTView.Desktop.Services;

// The signed, self-contained desktop payload doubles as the short-lived updater.
// No scripts, command lines, installation paths or external URLs come from the feed.
internal static class ZipUpdate
{
    private static readonly string Cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"3TViewerUpdates");
    private const string Gate=@"Local\ThreeTView-ZipUpdate-";
    private static string LockName=>Gate+System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
    internal static void Cleanup(){
        if(!Directory.Exists(Cache) || InProgress())return;
        Plain(Cache);
        foreach(var dir in new DirectoryInfo(Cache).EnumerateDirectories("apply-*")){
            if(!Guid.TryParseExact(dir.Name[6..],"N",out _) || !File.Exists(Path.Combine(dir.FullName,".finished")))continue;
            Plain(dir.FullName);
            dir.Delete(true);
        }
    }
    internal static bool InProgress(){
        if(!Mutex.TryOpenExisting(LockName,out var gate))return false;
        gate.Dispose();
        return true;
    }
    internal static void SignalReady(string token){
        if(EventWaitHandle.TryOpenExisting(Gate+token,out var ready)){
            using(ready)ready.Set();
        }
    }
    private static Process Start(string root,params string[] args){
        var info=new ProcessStartInfo(Path.Combine(root,"3TViewer.exe")){UseShellExecute=false,WorkingDirectory=root};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException();
    }
    private static void Plain(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
    }
    internal static string[] Extract(Stream file,DesktopRelease release,string root){
        file.Position=0;
        if(!release.Matches(file))throw new InvalidDataException();
        file.Position=0;
        using var zip=new ZipArchive(file,ZipArchiveMode.Read,true);
        if(zip.Entries.Count is 0 or >1024)throw new InvalidDataException();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining=536870912;
        Plain(root);
        foreach(var entry in zip.Entries){
            var name=entry.FullName.Replace('/','\\');
            var parent=Path.GetDirectoryName(name);
            if(parent is not ("" or "engine" or "licenses" or "Assets") ||
               name.Length>160 || name.IndexOfAny([':', '\0'])>=0 ||
               name.StartsWith('\\') || name.Contains(@"\\") ||
               Path.GetExtension(name).ToLowerInvariant() is not (".dll" or ".exe" or ".ico" or ".json" or ".txt" or ".md") ||
               Path.GetFileName(name).StartsWith("unins",StringComparison.OrdinalIgnoreCase) ||
               !names.Add(name) || entry.Length>remaining)throw new InvalidDataException();
            remaining-=entry.Length;
            var path=Path.Combine(root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Plain(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path,false);
        }
        foreach(var component in new[]{"3TViewer.exe","3TViewer.dll",@"engine\3TViewer.Network.exe"})
            if(!names.Contains(component) || FileVersionInfo.GetVersionInfo(Path.Combine(root,component)).FileVersion?.Trim()!=$"1.0.0.{release.Revision}")
                throw new InvalidDataException();
        if(!names.Contains("service-profile.json"))throw new InvalidDataException();
        return names.OrderBy(n=>n=="3TViewer.exe").ToArray();
    }
    internal static void Launch(DesktopRelease release,FileStream zip,bool restart){
        Plain(Cache);
        var helper=Directory.CreateDirectory(Path.Combine(Cache,"apply-"+Guid.NewGuid().ToString("N")));
        try{
            Extract(zip,release,helper.FullName);
            using var child=Start(helper.FullName,"--apply-zip",Environment.ProcessId.ToString(),release.ZipManifest!,restart?"restart":"exit");
        }catch{helper.Delete(true);throw;}
    }
    // Replace only payload files. Leave Inno uninstall records, shortcut icons and user data intact.
    internal static void Commit(string root,string stage,string backup,string[] names,Action check){
        var changes=new Stack<(string Path,string? Prior)>();
        Plain(root);
        try{
            foreach(var name in names){
                if(name.StartsWith(@"Assets\",StringComparison.OrdinalIgnoreCase))continue;
                var target=Path.Combine(root,name);
                Plain(Path.GetDirectoryName(target)!);
                var source=Path.Combine(stage,name);
                if(File.Exists(target)){
                    Plain(target);
                    var prior=Path.Combine(backup,changes.Count.ToString());
                    File.Replace(source,target,prior);
                    changes.Push((target,prior));
                }else{
                    File.Move(source,target);
                    changes.Push((target,null));
                }
            }
            check();
        }catch(StartupPendingException){throw;}
        catch{
            var failed=false;
            foreach(var (path,prior) in changes){
                try{
                    if(prior!=null)File.Move(prior,path,true);
                    else File.Delete(path);
                }catch{failed=true;}
            }
            if(failed)throw new IOException("Rollback incomplete");
            throw;
        }
    }
    private sealed class StartupPendingException:Exception {}
    private static void Restart(string root,bool reopen){

        var token=Guid.NewGuid().ToString("N");
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Gate+token);
        using var app=Start(root,reopen?"--updated":"--verify-update",token);
        for(int i=0;i<120;i++){
            if(app.HasExited)throw new IOException();
            if(ready.WaitOne(250))return;
        }
        // Never terminate an unresponsive desktop or replace its live files.
        if(app.HasExited)throw new IOException();
        throw new StartupPendingException();
    }
    internal static int Apply(string[] args){
        try{
            if(args is not ["--apply-zip",var pid,var manifest,"restart" or "exit"] ||
               DesktopUpdates.Installation() is not string root || !int.TryParse(pid,out int id))return 1;
            using var gate=new Mutex(true,LockName,out var created);
            if(!created)return 1;
            var exe=Path.Combine(root,"3TViewer.exe");
            using var key=DesktopRelease.Publisher();
            var release=DesktopRelease.ReadZip(manifest,FileVersionInfo.GetVersionInfo(exe).FilePrivatePart,key);
            if(release.Revision!=FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FilePrivatePart)return 1;
            try{
                using var parent=Process.GetProcessById(id);
                if(!parent.HasExited && (!string.Equals(parent.MainModule?.FileName,exe,StringComparison.OrdinalIgnoreCase) ||
                   !parent.WaitForExit(30000)))return 1;
            }catch(ArgumentException){ /* parent exited before the helper started */ }
            var profile=ProfilePaths.DefaultRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            using var reservation=new Mutex(true,App.InstanceName(profile),out var free);
            if(!free)return 1;
            var folder=Directory.CreateDirectory(Path.Combine(root,".update-"+Guid.NewGuid().ToString("N")));
            var backup=folder.CreateSubdirectory("prior");
            var stage=folder.CreateSubdirectory("new");
            using(var file=File.OpenRead(Path.Combine(Cache,release.FileName))){
                var names=Extract(file,release,stage.FullName);
                Commit(root,stage.FullName,backup.FullName,names,()=>{
                    reservation.Dispose();
                    Restart(root,args[3]=="restart");
                });
            }
            try{
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,".finished"),"");
                folder.Delete(true);
                File.Delete(Path.Combine(Cache,release.FileName));
            }catch(Exception ex){Trace.WriteLine("Update cleanup: "+ex.GetType().Name);}
            return 0;
        }catch(Exception ex){
            Trace.WriteLine("Update failed: "+ex.GetType().Name);
            ViewerDialog.Show("Không thể hoàn tất cập nhật. Hãy kiểm tra phiên bản trước khi mở lại 3TViewer.","3TViewer");
            return 1;
        }
    }
}
