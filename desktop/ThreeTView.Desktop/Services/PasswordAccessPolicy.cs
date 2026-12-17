using System.Text.Json;
using System.Text.Json.Nodes;
namespace ThreeTView.Desktop.Services;
// Local Host pre-consent AND authenticated server proof. An ID alone, an old
// server or an ordinary approval-request can never activate password access.
public static class PasswordAccessPolicy {
    public static void Configure(JsonObject config,bool enabled){config["passwordAccessProtocol"]=1;config["passwordAccessEnabled"]=enabled;config["passwordAccessOnly"]=true;}
    public static bool Authorized(bool enabled,bool supported,JsonElement request)=>enabled&&supported&&
        request.TryGetProperty("passwordAccessAuthorized",out var proof)&&proof.ValueKind==JsonValueKind.True&&
        request.TryGetProperty("sessionId",out var session)&&session.ValueKind==JsonValueKind.String&&session.GetString() is {Length:32} id&&id.All(Uri.IsHexDigit);
}
