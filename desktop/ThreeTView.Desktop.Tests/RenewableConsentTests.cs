using ThreeTView.Desktop.Services;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class RenewableConsentTests {
    [Fact] public void ContinuousModeIsAutomaticOnlyAfterManualDecisionAndNegotiatedSupport(){
        const string session="0123456789ABCDEF0123456789ABCDEF";
        Assert.False(SessionConsent.Decision(session,true,"view-only")["renewable"]!.GetValue<bool>());
        Assert.True(SessionConsent.IncomingDecision(session,true,"view-only",true)["renewable"]!.GetValue<bool>());
        Assert.True(SessionConsent.IncomingDecision(session,true,"view-control",true)["renewable"]!.GetValue<bool>());
        Assert.False(SessionConsent.IncomingDecision(session,false,"view-control",true)["renewable"]!.GetValue<bool>());
        Assert.False(SessionConsent.IncomingDecision(session,true,"view-control",false)["renewable"]!.GetValue<bool>());
        // Serialization only: no real consent command is sent/executed.
    }
    [Fact] public void LegacySupportIsNeverPresentedAsContinuous(){
        Assert.Contains("đến khi ngắt",SessionConsent.DurationNotice(true));
        Assert.Contains("giới hạn",SessionConsent.DurationNotice(false));
    }
}
