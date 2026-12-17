using System.IO;
using System.IO.Compression;
using System.Text.Json;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class SupportReportTests {
    [Fact] public void ExportReFiltersJournalsAndNeverBundlesProfileOrRawMedia() {
        var root=Path.Combine(Path.GetTempPath(),"ThreeTViewSupport-"+Guid.NewGuid().ToString("N"));
        try {
            var session=Path.Combine(root,"diagnostics","SECRET-ID");Directory.CreateDirectory(session);
            File.WriteAllText(Path.Combine(root,"identity.dpapi"),"SECRET");File.WriteAllText(Path.Combine(root,"service-profile.json"),"SECRET");
            File.WriteAllText(Path.Combine(session,"media.csv"),"SECRET");File.WriteAllText(Path.Combine(session,"desktop.bmp"),"SECRET");
            File.WriteAllText(Path.Combine(session,"session-events.jsonl"),
                "{\"utc\":\"2026-11-05T00:00:00Z\",\"type\":\"failure\",\"code\":\"video-startup-timeout\",\"password\":\"SECRET\"}\n"+
                "{\"type\":\"video-progress\",\"received\":4,\"decoded\":0,\"presented\":0,\"decodeErrors\":2,\"token\":\"SECRET\"}\n"+
                "{\"type\":\"approval-request\",\"viewerId\":\"SECRET\"}\nnot-json\n");
            var target=Path.Combine(root,"report.zip");SupportReport.Save(root,target);
            using var zip=ZipFile.OpenRead(target);
            Assert.Equal(3,zip.Entries.Count);
            foreach(var entry in zip.Entries){Assert.DoesNotContain("SECRET",entry.FullName);using var reader=new StreamReader(entry.Open());Assert.DoesNotContain("SECRET",reader.ReadToEnd());}
            using var journal=new StreamReader(zip.GetEntry("session-1.jsonl")!.Open());var text=journal.ReadToEnd();
            Assert.Contains("2026-11-05T00:00:00",text);Assert.Contains("video-startup-timeout",text);Assert.Contains("\"decoded\":0",text);
            Assert.DoesNotContain("approval-request",text);Assert.Equal(2,text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Throws<IOException>(()=>SupportReport.Save(root,target)); // Existing file is never overwritten.
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact] public void OversizedJournalIsExcludedAndSessionsAreBounded() {
        var root=Path.Combine(Path.GetTempPath(),"ThreeTViewSupportBound-"+Guid.NewGuid().ToString("N"));
        try {
            for(int i=0;i<8;i++){
                var session=Path.Combine(root,"diagnostics",i.ToString());Directory.CreateDirectory(session);
                File.WriteAllText(Path.Combine(session,"session-events.jsonl"),new string('x',SupportReport.MaximumJournalBytes+1));
            }
            var target=Path.Combine(root,"report.zip");SupportReport.Save(root,target);
            using var zip=ZipFile.OpenRead(target);Assert.Equal(2,zip.Entries.Count);
            using var reader=new StreamReader(zip.GetEntry("application.json")!.Open());using var json=JsonDocument.Parse(reader.ReadToEnd());Assert.Equal(0,json.RootElement.GetProperty("sessions").GetInt32());
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact] public void ExportIncludesAtMostTheRetainedWindow() {
        var root=Path.Combine(Path.GetTempPath(),"ThreeTViewSupportCount-"+Guid.NewGuid().ToString("N"));
        try {
            for(int i=0;i<SupportReport.MaximumSessions+3;i++){
                var session=Path.Combine(root,"diagnostics",i.ToString());Directory.CreateDirectory(session);
                File.WriteAllText(Path.Combine(session,"session-events.jsonl"),"{\"type\":\"state\",\"state\":\"Streaming\"}\n");
            }
            var target=Path.Combine(root,"report.zip");SupportReport.Save(root,target);
            using var zip=ZipFile.OpenRead(target);Assert.Equal(SupportReport.MaximumSessions+2,zip.Entries.Count);
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact] public void NewSessionAndFourListenersDoNotHideThePreviousFailure(){
        var root=Path.Combine(Path.GetTempPath(),"ThreeTViewSupportPrevious-"+Guid.NewGuid().ToString("N"));
        try{
            var began=DateTime.UtcNow.AddHours(-1);
            for(int i=0;i<6;i++){
                var directory=Path.Combine(root,"diagnostics",i.ToString());Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory,"session-events.jsonl"),i==0
                    ? "{\"type\":\"session-ended\",\"reason\":\"reconnect-timeout\",\"token\":\"SECRET\"}\n"
                    : "{\"type\":\"state\",\"state\":\"AwaitingApproval\",\"deviceId\":\"SECRET\"}\n");
                Directory.SetLastWriteTimeUtc(directory,began.AddMinutes(i));
            }
            var target=Path.Combine(root,"report.zip");SupportReport.Save(root,target);
            using var zip=ZipFile.OpenRead(target);Assert.Equal(8,zip.Entries.Count);
            using var old=new StreamReader(zip.GetEntry("session-6.jsonl")!.Open());Assert.Contains("reconnect-timeout",old.ReadToEnd());
            foreach(var entry in zip.Entries){using var reader=new StreamReader(entry.Open());Assert.DoesNotContain("SECRET",reader.ReadToEnd());}
            Assert.Equal(SessionDiagnostics.MaximumSessions,SupportReport.MaximumSessions);
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
