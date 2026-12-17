using System.Text.Json.Nodes;
namespace ThreeTView.Desktop.Services;
// Desktop approval discloses chat and continuous duration in the request dialog.
// This only serializes an operator decision; it does not approve or send one.
public static class SessionConsent {
    public static string DurationNotice(bool renewableAvailable)=>renewableAvailable
        ? "Phiên được duy trì đến khi ngắt bằng cách gia hạn quyền định kỳ. Khi gia hạn, hình có thể tạm dừng, phím/chuột đang giữ được thả và tệp đang truyền có thể bị hủy. Bạn có thể ngắt hoặc thu hồi quyền bất cứ lúc nào."
        : "Máy chủ hoặc ứng dụng bên kia chưa hỗ trợ duy trì phiên. Phiên vẫn có giới hạn thời gian; cần cập nhật để duy trì đến khi ngắt.";
    public static JsonObject IncomingDecision(string session,bool approve,string permission,bool renewableAvailable)=>Decision(session,approve,permission,renewableAvailable);
    public static JsonObject Decision(string session,bool approve,string permission,bool renewable=false){
        if(string.IsNullOrEmpty(session)||session.Length>128)throw new ArgumentException("Invalid session.");
        if(permission is not ("view-only" or "view-control"))throw new ArgumentException("Invalid permission.");
        return new(){["type"]="decision",["sessionId"]=session,["approve"]=approve,["permission"]=permission,["chatAllowed"]=approve,["renewable"]=approve && renewable};
    }
}
