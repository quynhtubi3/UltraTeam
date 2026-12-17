# WinHTTP stop isolation: measured reader-join dependency

2026-11-16, after the paired support-report investigation. No real desktop,
capture, codecs, WebRTC media, Host consent or input injection in this test.
No changes to server 166, certificates/trust stores, firewall or authorization.

## Fixture and scope

ThreeTView.SignalingStopProbe uses the actual native Signaling class, with its
existing WinHTTP timeout/close settings. An isolated in-process Kestrel endpoint
listens on an ephemeral IPv4 loopback HTTPS port. A fresh protected fixture CA
and certificate are provisioned locally; native chain/hostname/pin checks remain
enabled. Registration is verified against the fixture's generated credential.
The endpoint issues only registered, never an approved session.

Cases: answer the close frame normally, or deliberately withhold receives/close
acknowledgement until the endpoint aborts after eight seconds. This is synthetic
application-peer unresponsiveness, not real packet loss, TURN, Internet or the
production SessionHub. The probe waits 200ms after registration then interrupts
and destroys Signaling on its owner thread. Its desktopEvent sink records only
sanitized cleanup measurements and owned WinHTTP open/close counts.

## Actual measurements

| Run | Responsive total / join | Close withheld total / join |
|---|---|---|
| Focused | 3.303 / 3.046 ms | 7787.155 / 7786.919 ms |
| Full server suite | 5.557 / 5.336 ms | 7784.999 / 7784.818 ms |

Interrupt itself took 0.112..0.165ms. All four owned WinHTTP handles closed in
each probe, with zero reported WinHttpCloseHandle failures. Two short cycles
do not establish leak-free operation or characterize retained Windows Events.

The receive-thread join depends on the unresponsive peer releasing the
connection. Existing 1000ms session receive timeout and 500ms WebSocket close
timeout did not bound this join in this fixture. This reproduces a real stop
path defect/risk without assuming that the support report's 19-second journal
gap measured the same native wait. The physical session's initial interruption
still has no conclusive root cause.

Microsoft documents that Shutdown closes only the send side, leaving receive
open: [WinHttpWebSocketShutdown](https://learn.microsoft.com/en-us/windows/win32/api/winhttp/nf-winhttp-winhttpwebsocketshutdown).
The current destructor joins the receive thread before WebSocketClose.
Do not simply reverse those calls: [WinHTTP concurrency](https://learn.microsoft.com/en-us/windows/win32/winhttp/concurrency-in-winhttp)
forbids WebSocketClose concurrent with send/receive and warns against closing a
handle while a synchronous call is pending. [WinHttpCloseHandle](https://learn.microsoft.com/en-us/windows/win32/api/winhttp/nf-winhttp-winhttpclosehandle)
documents cancellation of asynchronous requests and callback lifetime rules.

## Verification and fixture corrections

- Native SignalingStopProbe Release build PASS.
- Focused real-TLS stop cases: 2/2 PASS, 11s. Characterization tests, NOT a
  low-latency acceptance result: the withheld case intentionally measures the
  existing slow path, bounded externally by fixture abort.
- Full server suite: 221/221 PASS, 0 failed/skipped, 20s.
- No product C++/C# behavior changed in this milestone. The earlier 22 native
  and 170 desktop PASS results were not rerun and remain prior-step evidence.
- Initial fixture runs failed before measurement. Corrected an extra C# closing
  parenthesis, Windows TLS private-key loading by using production's PFX loading
  API, and registration schema (role comes from the credential, not client JSON).
  Explicit IP SAN target and validated private-root HTTPS warmup isolate setup.
  No TLS validation or production authentication was relaxed to make them pass.

Raw ignored evidence:

- artifacts/network/signaling-stop-95a0cb95deaa4a7699b185dab7d162f6
- artifacts/network/signaling-stop-24d267eaf4ae4f7ab3880be3d063f0ca
- artifacts/network/signaling-stop-085f59866f89499696ae548e47a30edd
- artifacts/network/signaling-stop-d2ec740f4880466da0f2675a68671b4b
- .tools/signaling-stop-probe-build.log, .tools/signaling-stop-baseline-tests.log,
  .tools/signaling-stop-server-regression.log.

## Reproduce / next gate

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --target ThreeTView.SignalingStopProbe
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --filter FullyQualifiedName~NativeSignalingStopTests --nologo
```

Windows native tests carry Category=WindowsNative and require the compiled probe.
Build native first for the full suite. A managed-only environment can explicitly
filter Category!=WindowsNative; report the omitted native cases as UNVERIFIED.

Next fix requires documented, bounded cancellation with safe handle/callback
lifetime, then rerun close-withheld/blackhole/repeated stop and security cases.
Do not close observed OS handles, kill receive threads, detach unbounded threads,
weaken TLS or extend authorization to hide the wait. No new package was produced
or uploaded to 166 from this diagnostic-only milestone.
