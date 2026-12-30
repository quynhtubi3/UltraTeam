using System.Diagnostics;
namespace ThreeTView.Desktop.Services;
// No exception message, paths, arguments, identity or credentials may leave here.
internal sealed record OwnerCallbackFault(string Kind,string Target,string Event,int Line) {
    public static OwnerCallbackFault Capture(Exception error,string eventType){
        error=error.GetBaseException();
        var kind=error switch{ObjectDisposedException=>"disposed",InvalidOperationException=>"invalid-operation",ArgumentException=>"argument",KeyNotFoundException=>"missing-key",NullReferenceException=>"null-reference",System.IO.IOException=>"io",System.Text.Json.JsonException=>"json",OperationCanceledException=>"cancelled",_=>"other"};
        var frame=new StackTrace(error,true).GetFrames()?.FirstOrDefault(f=>f?.GetMethod()?.DeclaringType?.Assembly==typeof(NativeEngine).Assembly);
        var type=frame?.GetMethod()?.DeclaringType;while(type?.DeclaringType is { } parent)type=parent;
        var name=type?.Name;
        var target=name is "MainWindow" or "RemoteSession" or "ViewerWindow" or "ChatWorkspaceViewModel" or "ChatViewModel" or "ChatPanel" or "ChatWorkspacePanel" or "NativeEngine" or "SessionDiagnostics" or "HostParticipant" or "MainViewModel" or "PartnerStore" or "RememberedCredentialStore"?name:"other";
        var safeEvent=eventType is "metrics" or "video-progress" or "peer-name" or "permission" or "codec" or "state" or "connection" or "connection-progress" or "chat-state" or "chat-message" or "chat-delivered" or "file-state" or "session-ended" or "failure"?eventType:"other";
        return new(kind,target,safeEvent,Math.Max(0,frame?.GetFileLineNumber()??0));
    }
}
