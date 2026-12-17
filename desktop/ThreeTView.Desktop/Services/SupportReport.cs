using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
namespace ThreeTView.Desktop.Services;
// Opt-in local export only. Re-filter every record: never zip the profile,
// arbitrary files, raw stdout, candidate addresses or desktop captures.
public static class SupportReport {
    // Include the retained window: four Host listeners plus a new session must
    // not crowd the immediately preceding failure out of the support ZIP.
    public const int MaximumSessions=SessionDiagnostics.MaximumSessions,MaximumJournalBytes=131072;
    public static void Save(string profileRoot,string destination) {
        var journals=new List<string>();var diagnostics=Path.Combine(profileRoot,"diagnostics");
        if(Directory.Exists(diagnostics)&&(File.GetAttributes(diagnostics)&FileAttributes.ReparsePoint)==0) {
            foreach(var directory in new DirectoryInfo(diagnostics).EnumerateDirectories()
                .Where(d=>(d.Attributes&FileAttributes.ReparsePoint)==0).OrderByDescending(d=>d.LastWriteTimeUtc).Take(MaximumSessions)) {
                var file=new FileInfo(Path.Combine(directory.FullName,"session-events.jsonl"));
                if(!file.Exists || (file.Attributes&FileAttributes.ReparsePoint)!=0 || file.Length>MaximumJournalBytes)continue;
                using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                if(stream.Length>MaximumJournalBytes)continue;
                // Bound reading even if the active journal grows after the length check.
                var bytes=new byte[MaximumJournalBytes+1];int length=0,read;
                while(length<bytes.Length&&(read=stream.Read(bytes,length,bytes.Length-length))>0)length+=read;
                if(length>MaximumJournalBytes)continue;
                var lines=new StringBuilder();
                foreach(var line in Encoding.UTF8.GetString(bytes,0,length).Split('\n').Take(SessionDiagnostics.MaximumRecords)) {
                    try {
                        using var json=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=16});
                        var value=json.RootElement;
                        if(value.ValueKind!=JsonValueKind.Object)continue;
                        DateTimeOffset? at=null;
                        if(value.TryGetProperty("utc",out var utc)&&utc.ValueKind==JsonValueKind.String&&utc.TryGetDateTimeOffset(out var timestamp))at=timestamp;
                        var safe=SessionDiagnostics.Filter(value,at);if(safe is not null)lines.AppendLine(safe);
                    }catch(JsonException){ } // In-flight/invalid lines are omitted.
                }
                journals.Add(lines.ToString());
            }
        }
        using var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var zip=new ZipArchive(output,ZipArchiveMode.Create);
        void Add(string name,string content){using var writer=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false));writer.Write(content);}
        Add("application.json",JsonSerializer.Serialize(new{schema=1,applicationVersion=AppInfo.ApplicationVersion,fileVersion=AppInfo.FileVersion,commit=AppInfo.GitCommit,createdUtc=DateTimeOffset.UtcNow,sessions=journals.Count}));
        for(int i=0;i<journals.Count;i++)Add($"session-{i+1}.jsonl",journals[i]);
        Add("README.txt","Opt-in local diagnostics. Only allowlisted status/counters. No password, token, device ID, private key, address, SDP or desktop image. No automatic upload. Session numbers are newest first.\n");
    }
}
