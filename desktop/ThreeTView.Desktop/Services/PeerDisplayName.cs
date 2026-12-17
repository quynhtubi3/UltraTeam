using System.Globalization;
namespace ThreeTView.Desktop.Services;
// A peer-reported display label, never a replacement for the authenticated ID.
public static class PeerDisplayName {
    public static bool Valid(string? name)=>name is {Length:>0 and <=63}&&!name.Any(c=>char.IsWhiteSpace(c)||char.IsControl(c)||char.GetUnicodeCategory(c)==UnicodeCategory.Format);
}
