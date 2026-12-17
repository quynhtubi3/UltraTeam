using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace ThreeTViewer.Sdk;

public enum ViewerMode { Separate, Workspace, Video }
public sealed record SessionInfo(string Id, string Target, string Title, bool Presenting, bool Ended);
public sealed record ViewerState(string DeviceId, string Status, bool Online, bool CanConnect,
    bool Hosting, bool Pending, SessionInfo[] Sessions);

internal sealed class Request
{
    public string Action { get; init; } = "";
    public string? Id { get; init; }
    public string? Pin { get; init; }
    public long Handle { get; init; }
    public ViewerMode Mode { get; init; }
}
internal sealed record Response(string? Error, ViewerState? State);

internal static class Wire
{
    internal const string Prefix = "3TViewer-v1-";
    internal static async Task Send<T>(PipeStream stream, T data, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        if (bytes.Length > 65536) throw new InvalidDataException();
        await stream.WriteAsync(BitConverter.GetBytes(bytes.Length), token);
        await stream.WriteAsync(bytes, token);
    }

    internal static async Task<T> Receive<T>(PipeStream stream, CancellationToken token) where T : class
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        int length = BitConverter.ToInt32(header);
        if (length is < 1 or > 65536) throw new InvalidDataException();
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, token);
        return JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidDataException();
    }
}