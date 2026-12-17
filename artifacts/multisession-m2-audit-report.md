# Continuation of interrupted Qoder multi-session work — 2026-11-11

## Recovery and actual starting point

Read the user's multi-session specification and Qoder handoff transcript.
Server M1 was committed as `35455c4`; previous full-work checkpoint `f5b82ab`
and `3tview-before-multisession` remain. Preserved ALL interrupted M2 changes
and untracked RemoteSession/MultiSessionChecks as `02648db`, tag
`3tview-qoder-m2-recovery-20261111`. This recovery commit is deliberately not
labelled a validated release. No reset, discard or user-file deletion occurred.

Source metadata remains preview.34; this turn does not repackage or replace the
existing preview.34 installer. WPF/native changes must ship together in a future
versioned release after media validation. Nothing was deployed to server166.

## Audited implementation

| Ownership | Current implementation |
| --- | --- |
| Local Host | MainViewModel retains its original engine while viewing |
| Outgoing session | RemoteSession owns native process/pipe, state, chat/files |
| Video surface | ViewerWindow keeps a separate HWND alive until engine stops |
| Input | Selected authorized session only; native gating is also required |
| Session server | Session binds to actual HostPeer/ViewerPeer connections |
| Capacity | Local Viewer setting 1–4; server quota separately enforced |
| N:1 Host | Not implemented in native; keep single-participant capability |

Existing globals in native input/media are process-local, so separate outgoing
viewer processes isolate them. This is an incremental reuse of the working
engine, not a completed shared-capture Host design. No extra capture/encoding
pipeline per participant was added to the single Host.

## Reproduced defects and fixes

1. **Engine disposal skipped on focus failure.** A failing focus task made
   CloseCoreAsync jump straight to the removal callback; engine.DisposeAsync
   was never called. New regression failed with `disposed=0`, expected 1.
   Disposal now runs in finally even when startup/focus fails.
2. **Reentrant close removed a session twice.** `closing ??= CloseCoreAsync()`
   did not publish its task until synchronous removal callbacks returned.
   Reentry ran teardown again; regression observed removal count 2. Publish a
   shared completion BEFORE teardown. All callers now await the same task.
3. **Diagnostic ownership retained after read failure.** NativeEngine.DisposeAsync
   skipped ownership removal/CTS/semaphore disposal when StopAsync threw.
   A faulted-read regression reproduced an activeDiagnostics entry left behind.
   Cleanup now runs in finally; the process wrapper also disposes if reading fails.
   This is a confirmed managed bookkeeping retention defect, NOT attribution of
   the historical Windows WinHTTP/WebIO Event retention or a leak-free claim.
4. **Pipe write did not prove native deselection.** RemoteSession awaited only
   SendAsync. A completed write cannot prove the native reader changed its gate.
   Added `NativeFocusHandshake`: one in-flight transition, matching ID/value ACK,
   2 s timeout, cancellation and no automatic retry. The next tab waits for native
   acknowledgement; failure retires the affected engine through existing cleanup.
   No remote input is authorized by focus alone.
5. **Late input after reselect.** New `focusEpoch` fences owner commands across
   tab changes without changing authorization inputEpoch. Native rejects older
   focus commands and input, including old key-ups/text after returning to a tab.
   Each transition retains a bounded release barrier.
   Final dispatch is also serialized with the focus gate, so an event already
   popped by the media worker cannot slip past a completed deselection ACK. Its
   local generation marker is removed before the WebRTC send. Packets already
   handed to the transport cannot be recalled; remote release still follows in
   ordered-channel delivery.
   Standalone native mapping and owned key/button-up cleanup remain.
   ACK confirms LOCAL producer gating,
   NOT delivery of key-up to the remote OS; N:1 handoff needs its own lease protocol.
   Owner IPC is explicitly bumped from v2 to v3 for these mandatory fields;
   mismatched old/new executable pairs fail closed at initialization, while
   signaling protocol v2 remains unchanged.
6. **Live TLS test assumed a cross-socket receive order.** Initial server run was
   146/147: replacement received TCP close if revocation won before resume was
   processed. A SendAsync on one socket does not serialize another socket.
   Accept either terminal outcome (ended if bound; close if never bound), never
   an approval. Added deterministic hub coverage for BOTH orderings; revocation
   remains terminal, with no session resurrection.
7. **Manually pumped STA test lacked WPF synchronization context.** Full desktop
   suite exposed a cross-thread continuation during enrollment renewal. Install
   DispatcherSynchronizationContext only during the MultiSessionChecks fixture,
   restoring it afterwards. Do not disable UI-thread access checks.
8. **Silent capacity increase on upgrade.** Qoder's new ServerSettings defaults
   were 4/3. Old configurations omit these fields. Preserve default 1/1 and test
   deserialization of an old config. Multi-session tests explicitly opt in; the
   local `server-multi` fixture specifies maxSessionsPerViewer=4. No public quotas
   or server configuration were changed.

## Executed validation

| Final executed check | Actual result |
| --- | --- |
| Native Release build | PASS, exit 0 |
| Signaling xUnit | 150 passed, 0 failed/skipped; 26 s |
| Desktop xUnit | 134 passed, 0 failed/skipped; 13 s |
| Native CTest | 17 passed, 0 failed; 20.00 s |
| Input adapter contracts | 2,564 checks, mock adapter only |
| Real managed/native focus pipe | PASS, no capture/SendInput |
| Old owner IPC v2 rejection | PASS in managed framing tests; native requires v3 |
| New actual multi-video/physical Internet run | UNVERIFIED, not performed |

Managed build reported zero warnings/errors. Native build retained existing
scheduler C4244 conversion warnings. Builds, CTest and suites were serialized.
The STA fixture now uses a bounded dispatcher frame instead of a wall-clock
busy loop while awaiting async completion. Test duration differences are not
application FPS or latency benchmarks.

Raw final evidence (kept locally, not committed):
`.tools/m2-audit-native-build-final.log`, `.tools/m2-audit-ctest-final.log`,
`.tools/m2-audit-server-after.log`, `.tools/m2-audit-desktop-v3.log`.
Before-fix failures: `.tools/m2-lifetime-before.log` (2/2 failed),
`.tools/m2-diagnostics-before.log` (ownership retained),
`.tools/m2-audit-server.log` (146/147), `.tools/m2-audit-desktop.log`
(STA cross-thread failure). These failures were investigated, not hidden by
excluding tests. All corresponding cases are in the final complete suites.

Reproduction on the provisioned Windows development machine:

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 2
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

Changed source: RemoteSession and NativeEngine lifecycle; new
NativeFocusHandshake; native DesktopPipe/input focus fence; ServerSettings quota
defaults; native NetworkTests pipe fixture and its bcrypt dependency; regression
tests for lifetime, diagnostics ownership, focus protocol, stale input, old IPC,
revocation receive ordering and legacy quota configuration. Qoder's existing M2
implementation remains preserved in the recovery checkpoint.

The dedicated native pipe fixture uses a message-only HWND, a private
CurrentUserOnly named pipe, owner/client PID verification and the production
DesktopPipe parser. It runs no peer, capture or SendInput. It verifies matching
focus ACKs and that focus=true still cannot inject text without authorization.

Qoder's PRE-CHANGE evidence is retained separately:
`artifacts/desktop/e2e-20261111-124724/result.txt` and `e2e.log` report two
presenting tabs, independent reconnect/close and local Host survival. That is
prior same-machine evidence, NOT a rerun of our focus/cleanup changes and NOT
physical multi-computer or Internet qualification. No claimed FPS improvement.

## Deployment and remaining gates

- Current installed server166 was NOT updated. Unlike client preview.29 UI fixes,
  actual 1:N deployment needs the reviewed multi-session server AND explicit
  quota configuration. For M2, operator opt-in is maxSessionsPerViewer=4 and
  maxViewersPerHost=1. Never edit private server config or quotas automatically.
- N:1 multi-viewer native Host, controller lease/handoff, participant list,
  global-stop fan-out and shared encoding remain M3/M4 work. Do not advertise
  maxViewers>1 from native until these exist and are tested.
- Retest actual multi-video after these changes with operator MANUAL approval.
  The existing desktop-local-e2e script automates real approval/input, so it was
  inspected/kept but NOT executed in this audit. Physical B/C availability has
  not been confirmed. Actual input is never invoked in contract fixtures.
- Multi-session chat/file network isolation, slow-peer behavior, sustained
  four-tab CPU/GPU/memory, background decode budgets, real Internet/TURN,
  hardware execution and long-duration handle retention remain UNVERIFIED.
- No installer is labelled multi-session qualified, and no 30/60 FPS, latency
  improvement or commercial readiness is inferred from unit test passes.
- Next priority: manually approved 1:N media retest (two Hosts), including
  modifier/button release while changing tabs and independent revocation. Then
  implement native N:1 control leases before sharing capture/encoding.
