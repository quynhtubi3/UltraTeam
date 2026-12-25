using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using ThreeTView.Signaling;

if (args.Length == 2 && args[0] is ("--check-support-db" or "--check-desk"))
{
    try
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await new SqlStaffLookup(args[1]).Check(timeout.Token);
        if(args[0]=="--check-desk") await SupportDirectory.CheckDesk(args[1],timeout.Token);
        Console.WriteLine(args[0]=="--check-desk"?"SUPPORT_DESK_OK":"SUPPORT_SQL_OK");
    }
    catch(Exception e)
    {
        Console.Error.WriteLine("SUPPORT_SQL_FAILED: " + e.GetType().Name +
            (e is Microsoft.Data.SqlClient.SqlException sql ? " " + sql.Number : ""));
        Environment.ExitCode=1;
    }
    return;
}
if (args.Length == 2 && args[0] == "--probe-cloudflare") {
    try {
        var probe=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(args[1]),Json.Options) ?? throw new InvalidOperationException();
        ServerConfiguration.Validate(probe);var external=probe.CloudflareTurn??throw new InvalidOperationException();
        using var issuer=new CloudflareTurnIssuer(external.KeyId,CloudflareTurnIssuer.ReadProtectedToken(external.ApiTokenFile));
        var grant=await issuer.IssueAsync(DateTimeOffset.UtcNow.AddMinutes(1),CancellationToken.None);
        Console.WriteLine("CLOUDFLARE_ISSUANCE_OK udp_server_entries="+grant.Servers.Length+"; credentials omitted; allocation/video not tested");
    }catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or TurnIssuanceException) {
        Console.Error.WriteLine("CLOUDFLARE_ISSUANCE_FAILED; secrets and response omitted");Environment.ExitCode=1;
    }
    return;
}
if (args.Length == 2 && args[0] == "--validate-config") {
    try {
        var candidate=JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(args[1]),Json.Options) ?? throw new InvalidOperationException("Invalid server configuration");
        ServerConfiguration.Validate(candidate);
        if(candidate.CloudflareTurn is { } external)CloudflareTurnIssuer.ReadProtectedToken(external.ApiTokenFile);
        Console.WriteLine("CONFIG_VALID; no listener or credentials emitted");
    } catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException) {
        Console.Error.WriteLine("CONFIG_INVALID; no listener started; configuration details omitted");Environment.ExitCode=1;
    }
    return;
}
if (args.Length == 2 && args[0] == "--generate-endpoint-key") { EndpointTool.GenerateKey(args[1],args[1]+".pub"); return; }
if (args.Length == 4 && args[0] == "--sign-endpoint") { EndpointTool.Sign(args[1],args[2],args[3]); return; }
if (args.Length == 3 && args[0] == "--verify-endpoint") { Environment.ExitCode=EndpointTool.Verify(args[1],args[2])?0:1; return; }
if (args.Length == 3 && args[0] == "--verify-embedded") { Environment.ExitCode=EndpointTool.VerifyEmbedded(args[1],args[2])?0:1; return; }
if (args.Length >= 2 && args[0] == "--provision") { Provision.Create(args[1]); return; }
if (args.Length is 5 or 6 && args[0] == "--provision-lan") { Provision.CreateLan(args[1],args[2],args[3],int.Parse(args[4]),args.Length==6?args[5]:null); return; }
var configurationPath = Environment.GetEnvironmentVariable("NOVA_SIGNAL_CONFIG") ?? throw new InvalidOperationException("NOVA_SIGNAL_CONFIG is required");
var settings = JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(configurationPath), Json.Options) ?? throw new InvalidOperationException("Invalid server configuration");
ServerConfiguration.Validate(settings);
var staffConfig = Environment.GetEnvironmentVariable("NOVA_SUPPORT_CONFIG") ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configurationPath))!, "support-settings.json");
var support = File.Exists(staffConfig) ? new SupportDirectory(new SqlStaffLookup(staffConfig),TimeProvider.System) : null;
support?.ConfigureDesk(staffConfig);
var builder = WebApplication.CreateBuilder(args);
if(settings.BehindProxy) {
    builder.Services.Configure<ForwardedHeadersOptions>(options => {
        options.ForwardedHeaders=ForwardedHeaders.XForwardedFor|ForwardedHeaders.XForwardedProto;
        options.ForwardLimit=2;
        options.KnownProxies.Clear();options.KnownIPNetworks.Clear();
        foreach(var value in settings.TrustedProxies!) {
            if(!IPAddress.TryParse(value,out var address))throw new InvalidOperationException("TrustedProxies accepts explicit proxy IP addresses only");
            options.KnownProxies.Add(address);
        }
    });
}
builder.WebHost.ConfigureKestrel(k => {
    k.Limits.MaxRequestBodySize = 65536;
    k.AddServerHeader = false;
    if(settings.BehindProxy) {
        // TLS terminates at the explicitly trusted reverse proxy; Kestrel only
        // accepts loopback traffic and requires X-Forwarded-Proto=https.
        k.Listen(IPAddress.Loopback,settings.Port);
    } else {
        var certificate=X509CertificateLoader.LoadPkcs12FromFile(settings.CertificateFile,settings.CertificatePassword);
        if(settings.ListenAddress=="127.0.0.1")k.ListenLocalhost(settings.Port,listen=>listen.UseHttps(certificate));
        else k.Listen(ServerConfiguration.ListenerAddress(settings),settings.Port,listen=>listen.UseHttps(certificate));
    }
});
builder.Services.AddRateLimiter(o => {
    o.RejectionStatusCode=429;
    o.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(context=>RateLimitPartition.GetFixedWindowLimiter(ClientKey(context),_=>new FixedWindowRateLimiterOptions{PermitLimit=120,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
    o.AddPolicy("enroll",context=>RateLimitPartition.GetFixedWindowLimiter(ClientKey(context),_=>new FixedWindowRateLimiterOptions{PermitLimit=12,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
    o.AddPolicy("presence",context=>RateLimitPartition.GetFixedWindowLimiter(ClientKey(context),_=>new FixedWindowRateLimiterOptions{PermitLimit=30,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
    o.AddPolicy("lease",context=>RateLimitPartition.GetFixedWindowLimiter(ClientKey(context),_=>new FixedWindowRateLimiterOptions{PermitLimit=120,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
});
var app = builder.Build();
var shuttingDown=0;
app.Lifetime.ApplicationStopping.Register(()=>Volatile.Write(ref shuttingDown,1));
if(settings.BehindProxy)app.UseForwardedHeaders();
app.UseRateLimiter();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval=TimeSpan.FromSeconds(10) });
var desktop=settings.EnableDesktopEnrollment?new DesktopDirectory(passwordSeconds:settings.DesktopPasswordSeconds,statePath:settings.StateDirectory is null?null:Path.Combine(settings.StateDirectory,"desktop-devices.json")):null;
using var cloudflareIssuer=settings.CloudflareTurn is { } externalTurn?new CloudflareTurnIssuer(externalTurn.KeyId,CloudflareTurnIssuer.ReadProtectedToken(externalTurn.ApiTokenFile),includeTls:externalTurn.EnableTlsFallback):null;
var directCalls=new DirectCalls();
var hub = new SessionHub(settings,desktop,cloudflareIssuer,logger:app.Logger);
app.Logger.LogInformation("3TView signaling starting; enrollment={Enrollment}; persistence={Persistence}; ice={Ice}; proxy={Proxy}",settings.EnableDesktopEnrollment,desktop is null?"disabled":desktop.Persistent?"persistent":"memory",settings.Ice is null&&settings.CloudflareTurn is null?"disabled":"configured",settings.BehindProxy);
if(desktop is not null) {
    if(desktop.PersistenceError is not null)app.Logger.LogError("Desktop state unavailable: {Reason}",desktop.PersistenceError);
    app.MapPost("/desktop/challenge",(HttpContext context,DesktopChallengeRequest request)=>{
        context.Response.Headers.CacheControl="no-store";
        if(!context.Request.IsHttps)return Results.BadRequest();
        try{return Results.Ok(desktop.Begin(request));}catch(Exception e) when(e is ProtocolException or NullReferenceException or ArgumentException){return Results.BadRequest(new{error="enrollment-rejected"});}
    }).RequireRateLimiting("enroll");
    app.MapPost("/desktop/register",async (HttpContext context,DesktopEnrollmentRequest request)=>{
        context.Response.Headers.CacheControl="no-store";
        if(!context.Request.IsHttps)return Results.BadRequest();
        try {
            var id=desktop.Verify(request);await desktop.EnrollmentGate.WaitAsync(context.RequestAborted);
            try{hub.RevokeDevice(id);return Results.Ok(desktop.Activate(id,request.ApplicationPassword));}finally{desktop.EnrollmentGate.Release();}
        }catch(Exception e) when(e is ProtocolException or NullReferenceException or ArgumentException){return Results.BadRequest(new{error="enrollment-rejected"});}
    }).RequireRateLimiting("enroll");
    app.MapPost("/desktop/renew",(HttpContext context,DesktopLeaseRequest request)=>{
        context.Response.Headers.CacheControl="no-store";
        if(!context.Request.IsHttps)return Results.BadRequest();
        var renewed=desktop.RenewApplication(request);
        return renewed is null?Results.Json(new{error="unauthorized"},statusCode:401):Results.Ok(renewed);
    }).RequireRateLimiting("lease");
    app.MapPost("/desktop/end",async (HttpContext context,DesktopLeaseRequest request)=>{
        context.Response.Headers.CacheControl="no-store";
        if(!context.Request.IsHttps)return Results.BadRequest();
        await desktop.EnrollmentGate.WaitAsync(context.RequestAborted);
        try{
            if(!desktop.EndApplication(request))return Results.Json(new{error="unauthorized"},statusCode:401);
            hub.RevokeDevice(request.DeviceId);return Results.Ok(new{ended=true});
        }finally{desktop.EnrollmentGate.Release();}
    }).RequireRateLimiting("lease");
    // Authenticated presence lookup: exact-ID only, no search, no password state.
    app.MapPost("/desktop/presence",(HttpContext context,PresenceRequest request)=>{
        context.Response.Headers.CacheControl="no-store";
        if(!context.Request.IsHttps)return Results.BadRequest();
        if(request.DeviceId is null || request.RequesterId is null || request.Token is null)return Results.BadRequest(new{error="invalid-request"});
        var credential=desktop.Credential(request.RequesterId);
        if(credential is null)return Results.Json(new{error="unauthorized"},statusCode:401);
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes(request.Token));
        if(!CryptographicOperations.FixedTimeEquals(digest,Convert.FromHexString(credential.TokenSha256)))return Results.Json(new{error="unauthorized"},statusCode:401);
        var id=request.DeviceId.Replace(" ","").Replace("-","").ToUpperInvariant();
        if(!DesktopDirectory.NumericId(id) && (id.Length!=24 || !id.All(Uri.IsHexDigit)))return Results.BadRequest(new{error="invalid-device-id"});
        var resolved=desktop.ResolveId(id);
        return Results.Ok(new{online=resolved is not null && hub.HostOnline(resolved),deviceId=resolved});
    }).RequireRateLimiting("presence");
}
if(settings.SignedEndpointFile is not null) {
    app.MapGet("/desktop/endpoint",async (HttpContext context)=>{
        context.Response.Headers.CacheControl="no-store";
        if(!context.Request.IsHttps)return Results.BadRequest();
        try {
            var info=new FileInfo(settings.SignedEndpointFile);
            if(!info.Exists)return Results.StatusCode(503);
            if(info.Length is < 64 or > 16384)return Results.StatusCode(503);
            var bytes=await File.ReadAllBytesAsync(settings.SignedEndpointFile,context.RequestAborted);
            return Results.Bytes(bytes,"application/json");
        }catch(IOException){return Results.StatusCode(503);}
    });
}
app.MapGet("/health", (HttpContext context) => {context.Response.Headers.CacheControl="no-store";return Results.Ok(new {service="ThreeTView signaling", status="ok", protocol=2, supportPresence=support is null ? 0 : 1, supportDesk=support?.DeskEnabled==true ? 1 : 0});});
app.MapGet("/ready", () => {
    var persistence=desktop is null?"disabled":desktop.PersistenceError is not null?"error":desktop.Persistent?"persistent":"memory";
    var ready=Volatile.Read(ref shuttingDown)==0 && desktop?.PersistenceError is null;
    return ready
        ? Results.Ok(new{status="ready",persistence,ice=settings.Ice is null&&settings.CloudflareTurn is null?"disabled":"configured",iceMode=settings.CloudflareTurn is not null?"cloudflare-udp":settings.Ice is null?"disabled":settings.Ice.TurnUrls.Length==0?"stun-only":"turn",peers=hub.PeerCount})
        : Results.Json(new{status="degraded",persistence},statusCode:503);
});
app.Map("/ws", async context => {
    if (!context.Request.IsHttps || !context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode=400; return; }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    Peer? peer = null;
    bool allowResume=false;
    try {
        using var authenticationTimeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        authenticationTimeout.CancelAfter(TimeSpan.FromSeconds(5));
        var registration = await Json.Receive(socket, authenticationTimeout.Token);
        if(Json.Text(registration,"type",32)=="desktop-call"){
            if(desktop!=null&&!context.Request.Headers.ContainsKey("Origin"))
                await directCalls.Listen(desktop,socket,registration,context.RequestAborted);
            return;
        }
        if (Json.Text(registration,"type",32) == "support-v1")
        {
            if (support != null && !context.Request.Headers.ContainsKey("Origin"))
                await support.Run(socket,Json.Text(registration,"mode",12),ClientKey(context),context.RequestAborted);
            return;
        }
        if(Json.Text(registration,"type",32)=="lease-proof"){
            hub.ProveRenewal(registration);
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"",authenticationTimeout.Token);
            return;
        }
        peer = hub.Register(registration, socket);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var sender = peer.SendLoop(lifetime.Token);
        try {
            while (socket.State==WebSocketState.Open && !lifetime.IsCancellationRequested) {
                var message = await Json.Receive(socket, lifetime.Token);
                await hub.HandleAsync(peer, message,lifetime.Token);
            }
        } finally { lifetime.Cancel(); try { await sender; } catch (OperationCanceledException) { } }
    } catch (Exception error) when (error is ProtocolException or JsonException or WebSocketException or OperationCanceledException or PeerTransportClosedException or KeyNotFoundException or InvalidOperationException or FormatException) {
        allowResume=error is WebSocketException or OperationCanceledException or PeerTransportClosedException;
        app.Logger.LogInformation("Signaling connection ended: {ErrorType}", error.GetType().Name); // No tokens/SDP in logs.
        socket.Abort();
    } finally { if (peer is not null) hub.Disconnect(peer,allowResume); }
});
using var timerCancellation = new CancellationTokenSource();
var expiration = Task.Run(async () => {
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    try { while(await timer.WaitForNextTickAsync(timerCancellation.Token)) {hub.Expire();desktop?.Expire();support?.Expire();} }
    catch(OperationCanceledException) { }
});
// Keep provider latency off the heartbeat loop and signaling readers.
var preparation=Task.Run(async ()=>{
    if(settings.CloudflareTurn is not {RenewableCredentialSeconds: >0})return;
    using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
    try{
        while(await timer.WaitForNextTickAsync(timerCancellation.Token))
            await hub.PrepareRelayAsync(timerCancellation.Token);
    }catch(OperationCanceledException) when(timerCancellation.IsCancellationRequested){}
});
try { await app.RunAsync(); }
finally { timerCancellation.Cancel(); await Task.WhenAll(expiration,preparation); hub.Close(); }

static string ClientKey(HttpContext context)=>context.Connection.RemoteIpAddress?.ToString()??"unknown";
public partial class Program;
