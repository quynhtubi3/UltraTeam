using System.Net;
using System.Net.Sockets;
namespace ThreeTView.Signaling;
public static class LanAddress {
    public static IPAddress PrivateV4(string text) {
        if(!IPAddress.TryParse(text,out var ip) || ip.AddressFamily!=AddressFamily.InterNetwork)throw new ArgumentException("Explicit RFC1918 IPv4 required");
        var b=ip.GetAddressBytes();if(!(b[0]==10 || b[0]==172 && b[1]>=16 && b[1]<=31 || b[0]==192 && b[1]==168))throw new ArgumentException("Development LAN endpoint must be RFC1918, never public, wildcard or loopback");
        return ip;
    }
    public static IPAddress Binding(string text)=>IPAddress.TryParse(text,out var ip) && IPAddress.IsLoopback(ip)?ip:PrivateV4(text);
}
