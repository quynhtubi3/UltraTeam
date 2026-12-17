using System.Runtime.InteropServices;

namespace ThreeTView.Desktop.Views;

internal static class LocalConsentInput {
    [StructLayout(LayoutKind.Sequential)]
    private struct MessageSource {
        internal uint Device;
        internal uint Origin;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCurrentInputMessageSource(out MessageSource source);

    // Only inspect synchronously inside an input handler. 3TViewer runs without
    // UIAccess, so its SendInput events have IMO_INJECTED rather than IMO_HARDWARE.
    // Treat unclassified/programmatic activations as having no local consent.
    internal static bool IsLocalGesture() =>
        GetCurrentInputMessageSource(out var source) && IsEligible(source.Origin,source.Device);

    internal static bool IsEligible(uint origin,uint device) =>
        origin==1 && device is 1 or 2 or 4 or 8 or 16; // keyboard, mouse, touch, pen, touchpad
}
