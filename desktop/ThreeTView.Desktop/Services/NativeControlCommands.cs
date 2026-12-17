using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace ThreeTView.Desktop.Services;
// Owner-IPC freshness only. This never grants OS input or substitutes for the
// server transaction, native mutex, wire token, inputEpoch or focusEpoch.
public sealed class NativeControlCommands {
    private readonly object gate=new();
    private bool host;
    private long active,highest;
    public void Configure(bool isHost){lock(gate){host=isHost;active=0;}}
    public void Reset(){lock(gate){active=0;}}
    public void Apply(JsonElement state){
        if(!state.TryGetProperty("available",out var available) || available.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           !state.TryGetProperty("ready",out var ready) || ready.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           !state.TryGetProperty("ownerControlEpoch",out var generation) || generation.ValueKind!=JsonValueKind.Number || !generation.TryGetInt64(out long epoch) || epoch<0)
            throw new InvalidDataException("Invalid control owner state");
        bool enabled=available.GetBoolean() && ready.GetBoolean();
        if(enabled!=(epoch>0))throw new InvalidDataException("Inconsistent control owner state");
        lock(gate){
            if(enabled && (epoch<highest || epoch==highest && active!=epoch))throw new InvalidDataException("Replayed control owner state");
            highest=Math.Max(highest,epoch);active=epoch;
        }
    }
    public JsonObject Create(string action,long expectedOwnerEpoch){lock(gate){
        if(action is not ("request" or "grant" or "revoke"))throw new ArgumentException("Invalid control action",nameof(action));
        if(host? action=="request":action!="request")throw new InvalidOperationException("Control role mismatch");
        if(expectedOwnerEpoch<=0 || expectedOwnerEpoch!=active)throw new InvalidOperationException("Control owner state is stale or unavailable");
        return new(){["type"]="control",["action"]=action,["ownerControlEpoch"]=expectedOwnerEpoch};
    }}
}
