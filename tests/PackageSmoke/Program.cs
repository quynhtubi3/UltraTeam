using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

// Load the exact desktop assembly from each staged release. Do not enter App
// startup, use an audio device, download an update or access an installed profile.
if (args.Length != 2 || args[1] != (Environment.Is64BitProcess ? "win-x64" : "win-x86"))
    throw new InvalidOperationException("Incorrect test process architecture");
var app = Assembly.LoadFrom(Path.Combine(args[0], "3TViewer.dll"));
const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
var release = app.GetType("ThreeTView.Desktop.Services.DesktopRelease", true)!;
var feed = (string)release.GetProperty("Feed", methods)!.GetValue(null)!;
if (feed != "https://3tview.ezsoft.vn/updates/" + (Environment.Is64BitProcess ? "" : "win-x86/"))
    throw new InvalidDataException("Wrong update path");
using var key = RSA.Create(2048);
foreach (var rid in new[] { "win-x86", "win-x64" })
foreach (var format in new[] { "preview", "zip" })
{
    var body = $"3TViewer-{rid}-{format}-v1|162|1|{Convert.ToHexString(SHA256.HashData(new byte[]{1}))}";
    var signed = body + "|" + Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes(body),
        HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    var read = release.GetMethod(format == "zip" ? "ReadZip" : "Read", methods)!;
    try
    {
        read.Invoke(null, new object[] { signed, 161, key });
        if (rid != args[1]) throw new InvalidDataException("Accepted a foreign architecture");
    }
    catch (TargetInvocationException ex) when (rid != args[1] && ex.InnerException is InvalidDataException) { }
}
var media = app.GetType("ThreeTView.Desktop.ViewModels.LocalMedia", true)!;
var play = media.GetMethod("tryPlayVoice", methods)!;
for (int i = 0; i < 128; i++)
    if (!Equals(play.Invoke(null, new object[] { IntPtr.Zero, new byte[1] }), 0))
        throw new InvalidDataException("Invalid null-device result");
Console.WriteLine($"{args[1]} update isolation and audio interop passed.");
