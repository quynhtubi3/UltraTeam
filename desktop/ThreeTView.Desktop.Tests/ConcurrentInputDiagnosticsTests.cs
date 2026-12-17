using System.Text.Json;
using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class ConcurrentInputDiagnosticsTests {
    [Fact] public void ConcurrentInputEvidenceContainsOnlyBoundedNonsecretFields(){
        var value=JsonSerializer.SerializeToElement(new{type="concurrent-input",negotiated=true,role="host",hostSlot=3,nonce="PRIVATE",token="PRIVATE",text="PRIVATE",sessionId="PRIVATE"});
        var record=SessionDiagnostics.Filter(value)!;Assert.DoesNotContain("PRIVATE",record);using var parsed=JsonDocument.Parse(record);Assert.True(parsed.RootElement.GetProperty("negotiated").GetBoolean());Assert.Equal(3,parsed.RootElement.GetProperty("hostSlot").GetInt32());
        var bad=JsonSerializer.SerializeToElement(new{type="concurrent-input",negotiated=true,role="host",hostSlot="malformed"});Assert.DoesNotContain("hostSlot",SessionDiagnostics.Filter(bad)!);
        Assert.Null(SessionDiagnostics.Filter(JsonSerializer.SerializeToElement(new{type="concurrent-input",negotiated=true,role="forged"})));
    }
    [Fact] public void CleanupUncertaintyExplainsHostActionWithoutAutoRecovery(){
        Assert.Equal("input-cleanup-unverified",SessionDiagnostics.SafeFailure("input-cleanup-unverified"));Assert.Contains("Host",SessionDiagnostics.FailureMessage("input-cleanup-unverified"));
    }
}
