# STUN-only Internet P2P preparation — 2026-11-04

Recovery baseline: 6b941b0 (working public IIS443 signaling + A registration).
User selected trying direct Internet connections without renting a TURN server.
This is preparation, not physical Internet-video qualification.

## Changes

- Server ICE validation previously required at least one TURN URL. It now permits
  one explicit UDP STUN URL and zero TURN URLs with an empty TURN secret. Empty
  endpoint sets, unexpected STUN secrets/transport query, invalid ports and
  unsupported schemes fail closed. Configured TURN still requires its original
  secret, realm and full-session credential validation.
- Approval emits credential-free STUN entries only after existing host consent.
  No fabricated TURN credentials. TURN approval behavior is retained.
- Offline --validate-config checks configuration without opening a listener or
  enrollment/state access. Invalid configuration exits 1 with sanitized output.
- /ready exposes additive iceMode disabled/stun-only/turn for deployment checks.
- Separate 3TView.StunProbe uses installed libdatachannel to gather ICE candidates,
  reports types/counts only, and closes peer/library resources. No capture,
  registration, authentication tokens or custom UDP/STUN implementation. External
  diagnostic is deliberately not an offline CTest dependency.
- Start-P2P166.ps1 defaults to plan-only. Explicit START-P2P approval can replace
  only the recorded loopback 18081 process after executable/PID/config/ACL/hash
  checks. Separate executable directory/config, same persistent state, original
  config/executable and 8443 server preserved. No binding/certificate/firewall/
  trust-store/ANCM changes. Existing 3TView sessions disconnect at backend swap.
  Target apply, stop and rollback are UNVERIFIED until operator execution.

## Actual execution on A

- Release native full build: PASS.
- CTest: 12/12 PASS, 19.01 s (includes captured-desktop GPU resource regression).
- Signaling: 93/93 PASS, including eight new STUN configuration/consent cases;
  existing TURN, authentication, revocation and resume cases remain passing.
- Desktop: 36/36 PASS, 7 s.
- Server self-contained win-x64 publish: PASS using local .NET 10 toolchain.
- Published executable CLI valid fixture: exit 0; missing TURN secret fixture:
  sanitized rejection exit 1. Initial CLI rejection threw an unhandled exception;
  corrected before packaging and retested.
- Published runtime with fresh private loopback fixture: /ready reports ready,
  persistent, stun-only. Owned fixture process stopped afterwards. No server166
  configuration or OS security settings modified.
- Real STUN gathering from A: host_candidates=1, srflx_candidates=1,
  elapsed_ms=59.9115, PASS. This is gathering duration, NOT network RTT, peer
  establishment time or video latency. No candidate addresses logged.
- PowerShell helper: PS5.1 AST parse PASS; target IIS/process lifecycle not run
  locally. No script policy bypass or installer execution.

## Reproduction

```powershell
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 2
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\build\network\bin\Release\3TView.StunProbe.exe
```

## Open gates

No server166 deployment of this build yet. Paired physical desktop/H.264 video,
selected direct ICE path, different-network NAT behavior, paired performance,
revocation/reconnect and resource retention remain UNVERIFIED. No new FPS claim.
No TURN fallback exists; restrictive NAT/UDP-blocking networks may fail. No
implicit approval, background capture, input injection or client/server rewrite.
Public STUN is an external dependency, sees source IP/port, and provides no
product-specific availability guarantee. Existing server service/autostart,
certificate renewal and WinHTTP/WebIO retained Event investigation remain open.

Public endpoint reference (operator-selected test configuration, not a built-in
client fallback): https://developers.cloudflare.com/realtime/turn/faq/ and
https://developers.cloudflare.com/realtime/turn/ .
See deploy/windows/README-P2P166-VI.md for guarded apply and rollback instructions.

## Internal operator package

Created Desktop 3TView-P2P166-STUN-20261104.zip from source b925cfe, self-contained
win-x64 server, scoped helper, Vietnamese runbook, diagnostic and license notices.
Size 49,663,268 bytes; SHA256
14894E6361BBA8273A7E843BE12F47E182011440517063FB89FC1E0D5B21FEEA.
Fresh archive extraction verified all 352 manifest-listed files; archived server
--validate-config accepted the valid fixture. No PFX/private key, device identity,
host/viewer/server configuration or fixture state was packaged. Not transferred
or applied to server166 by the agent. Final public /ready still reports ice
disabled, peers=1, confirming deployment has not been claimed as completed.

## Operator deployment and independent public check

The server166 operator verified/extracted the ZIP, ran plan-only, then -Apply
and explicitly typed START-P2P. Reported CONFIG_VALID and P2P_BACKEND_READY with
no errors. Independent curl from A, with normal public TLS and no proxy,
subsequently returned /ready: ready, persistent, configured, iceMode=stun-only,
peers=0; /health: ThreeTView signaling, ok, protocol=2. This confirms the new
backend is publicly reachable through the existing proxy. No paired session,
capture or host approval was initiated by this check. Post-swap legacy-site
metadata comparison, desktop re-registration and physical Internet video remain
pending; neither peer count zero nor readiness proves media connectivity.

Operator subsequently ran the existing corrected legacy inspector and reported
CHANGED_FIELDS=0 with the same five-site order. Agent invoked ONLY ResumeHost
in the known A application via its UI Automation ID, preserving manual consent.
UI reports online/awaiting requests and ready/no screen sharing; one owned native
child and public /ready peers=1 confirmed re-registration on STUN-only backend.
No incoming session, capture or remote input was approved. Second physical
machine availability and different-network video remain unconfirmed.
