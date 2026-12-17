# N:1 development — 2026-11-12

User requested up to four Viewers sharing one Host. Recovery baseline/tag:
`79533c4` / `3tview-before-n-to-1-preview36-79533c4`. Product changes are confined
to the incoming-participant boundary; capture/compositor/H.264/D3D and WebRTC
media implementation remain reused. Public server 166 has not been changed.

## Architecture and authorization

One authenticated Host device owns up to four signaling connections with
hostPoolProtocol=1 and unique hostSlot 0..3. Each slot can hold one pending,
approved or suspended session. Legacy registration remains one connection.
Server maxViewersPerHost defaults to one and needs explicit operator opt-in to
four; unsupported servers report no pool capacity and the client keeps one
worker. Slots are session-bound through reconnect; sibling slots cannot approve,
disconnect or resume each other's session. Each SDP fingerprint, nonce, ICE
exchange and TURN grant remains per session, never a device-wide media grant.

Slot zero keeps the existing desktop Host path. Additional HostParticipant
models each own their native process, protected user/PID pipe, media state,
consent, chat, files and cleanup. The extra-participants panel shows identity,
status and explicit View+chat / Control+chat / Reject decisions. Each file still
requires separate acceptance. The panel remains a taskbar window if minimized;
the main title indicates sharing. Global Stop begins stopping all workers before
awaiting teardown. Individual disconnect affects its slot.

Server admission allows only one approved control session per Host, retaining
the reservation through suspension. A UI reservation blocks competing manual
approvals. Native workers additionally acquire a nonblocking, SID-restricted
Windows mutex before enabling input; cleanup disables input and releases owned
keys/buttons before releasing the mutex. Failed cleanup or abandoned ownership
sets a shared manual-reset poison event. The WPF parent retains this event across
automatic worker replacement and never resets it automatically. IPC inputEpoch,
focusEpoch, replay checks, UIPI/UAC restrictions and owned-up handling remain.
Control handoff requires disconnecting the previous controller and a new
operator-approved request; no seamless live permission upgrade is claimed.

Four workers use independent capture/encode contexts. This deliberately reuses
the validated core and isolates state, but may cost four encoders/readbacks.
There is no shared GPU-surface pipeline or measured four-stream FPS claim.
Host encoder/device capacity and CPU load remain qualification gates.

## Validation progress and failures

Initial source suites: signaling 154/154, desktop 141/141 and native 18/18 PASS.
Managed tests cover control reservation, per-participant state/chat isolation,
slot bounds and consent remaining pending until a decision. The actual Windows
mutex tests cover contention, release and sticky failed-cleanup poison without
SendInput. A further managed test verifies parent-held poison persists through
worker replacement. Stop/dispose regressions cover synchronous-completion task
caching and disposal while a listener restart is in flight.

The N:1 manual runner is an additional guarded mode of desktop-local-e2e.ps1:
`-NToOneOnly -ManualApproval -StreamSeconds 20 -KeepWorkspace`. It uses one
private localhost signaling fixture and five isolated WPF profiles, requires
four manual view-only approvals, checks actual native presented counters,
independent viewer teardown, Host revocation and zero Host input_applied, and
retains raw CSVs/resource samples. This is not physical LAN/Internet evidence.
The local N:1 fixture explicitly uses 600-second sessions to match the current
public configuration; no production duration or existing grant is extended.

Runs e2e-20261112-100819 and -101128 failed before acceptance due to harness
issues: new Vietnamese literals were damaged by PowerShell's native stdin
encoding, then an unanchored regex misclassified "not granted control". Both
were fixed; UTF-8 BOM is preserved and both permission labels were checked.

Run e2e-20261112-101252 observed one real stream, then timed out on the second
approval/presentation. Run e2e-20261112-102650 observed real presentation for
two Viewers, then timed out on Viewer 3; these are NOT four-viewer acceptance.
Worker EOFs with native exit code zero were also observed. Added bounded,
privacy-safe owner exception kind/source line and numeric native exit diagnostics;
no raw exceptions, credentials, SDP or desktop pixels are retained by that change.
Native diagnostic exit codes distinguish pipe read/write/backlog failure and
unexpected window close/escape/destroy; no cause is assumed before observation.

Inspection found a concrete IPC cancellation race: the old read timeout path
discarded successful overlapped completion bytes, potentially consuming a header
without parsing its body. The completion helper now drains cancellation and
preserves successful bytes; only a zero-byte aborted boundary read is idle.
A real named-pipe fixture tests completed-header cancellation, the subsequent
frame, idle timeout and failure inside a frame. It captures no desktop and
performs no input. This fix is not proof that it explains every observed EOF.

N:1 four-stream stability, actual remote input to multiple physical machines,
long soak, resource retention, hardware codecs, public TURN and latency/FPS
remain UNVERIFIED. No preview.37 production deployment is authorized by these
local source results alone.

## IPC investigation update (2026-11-12)

Native regression build after the completion-race fix: 19/19 CTest PASS.
Owner observer regression initially failed after 12 seconds with the old reader;
with background reading and bounded ordered UI delivery, both asynchronous and
synchronously blocked observers pass (2/2, 145 ms). This tests IPC progress and
authorization/focus fencing, not input/display latency.

Runs 5, 7 and 8 reproduced native write failures before capture/approval. Run 9
recorded native exit 268436916 (0x10000000 | Windows ERROR_TIMEOUT 1460).
Run 10 additionally recorded ownerReadStage=2 and body lengths 43/47: the owner
had read a valid frame header and was awaiting its body when native writing
expired. No credentials or message contents were recorded. The one-second write
deadline and 64-event queue are not increased. The server pipe now requests one
maximum framed message (16388 bytes) of buffering per direction instead of the
zero/default buffer; initialization continuations do not require the Dispatcher.
This is a bounded startup/backpressure fix, not evidence of four-stream success.
Run 11 initialized four Host slots and advanced to manual approval, but did not
complete video acceptance; see the subsequent run results below.

Manual diagnostic profiles contain a restrictive view-only marker that disables
control approval for this run only, preventing an accidental control grant from
invalidating the diagnostic. It never approves a session. Shipping/default
profiles retain manually approved control subject to the exclusive lease.

## Current regression results

Release build and regression execution (local Windows A):
- Native CTest: 19/19 PASS, 22.10 seconds, including completed read AND write
  cancellation races (the write assertion was added to the existing fixture).
- Signaling: 154/154 PASS, 27 seconds.
- Desktop: 147/147 PASS, 24 seconds on the final UI changes. One pre-existing
  CS4014 warning remains in FocusBurstTests; the product build succeeded.
- Raw logs: `.tools/n1-final-build-tests.log`, `.tools/n1-desktop-final.log`.

Run 11 passed four-worker startup but did not produce viewer video; a viewer
signaling transport closure was observed. Run 12 presented real desktop on
Viewers 1 and 2 (13:48:05 and 13:48:13 local time), then timed out waiting for
Viewer 3 approval/presentation. No four-viewer acceptance is claimed from either.
The server pending window stays at its supported maximum 120 seconds; approved
session duration remains 600 seconds. Each additional pending participant now
gets its own explicit, topmost IncomingWindow; the panel is still available for
per-participant status/chat/disconnect. The UI regression exercises this dialog
without starting an engine or invoking an approval command.

## Latest source checkpoint status

Final desktop regression: 149/149 PASS (16 seconds), after adding sanitized
`consent-status` and active codec-selection diagnostics. Raw `approval-request`
messages remain excluded from support exports. The existing export regression
caught an overly broad allowlist during development; it was corrected and the
complete desktop suite passed. No IDs, credentials, SDP or chat contents were
added to the report. Hardware-MFT selection is not GPU-execution qualification.

The real MainWindow participant/dialog wiring was additionally exercised in the
existing STA UI regression (1/1 PASS, 9 seconds): an auxiliary pending actor opens
an independent visible topmost dialog; a terminal event closes it. The main
window was never shown/initialized and no native process, host approval command,
desktop capture or SendInput was executed by this fixture. Consent windows are
independent of main-window minimization. The participant panel also displays the
actual encoder fallback selection.

Run 13 (`artifacts/desktop/e2e-20261112-135250`) presented Viewer 1 but timed out
on Viewer 2 approval/presentation. Operator confirmation of the second dialog is
pending. These runs must not be described as successful four-stream tests.

| Gate | Result |
| --- | --- |
| Release native/managed compilation | PASS |
| Native contracts, GPU resource regression, dependency tests | 19/19 PASS |
| Signaling regression and host-pool security contracts | 154/154 PASS |
| Desktop regression, fencing, actor cleanup, privacy | 149/149 PASS |
| Four independent authenticated idle Host workers | PASS in local runs 11-13 |
| Two real simultaneous view-only streams | Observed in run 12; whole run FAILED waiting for Viewer 3 |
| Four concurrent real desktop streams | UNVERIFIED |
| N:1 independent participant disconnect and Host stop-all | UNVERIFIED: runner did not reach those steps |
| Actual one-controller handoff/OS cleanup across physical viewers | UNVERIFIED; contract fixtures perform no SendInput |
| Physical LAN/Internet N:1, TURN, long soak, resource retention | UNVERIFIED |
| Public server 166 update / preview.37 installer | NOT performed |

Known remaining limits: each slot independently captures and encodes, so four
Viewers may consume four software encoders/readbacks. No four-stream throughput
or latency claim is supported yet. An unexpected primary-worker exit currently
rebuilds the pool and interrupts siblings; an unexpected auxiliary-worker exit
retires that listener until the Host is rejoined. Clean session ends keep the
native listener alive. Crash-isolation/recovery qualification remains open.
The inherited WinHTTP/WebIO retention gate remains open. Do not classify this
source checkpoint as a production-ready N:1 release.

Reproduce automated checks from repository root:

```powershell
.tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release --parallel 4
.tools/cmake/cmake/data/bin/ctest.exe --test-dir build/network -C Release --output-on-failure
.tools/dotnet10/dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.tools/dotnet10/dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

Next step is one attended, fresh manual N:1 run with all four view-only approvals,
then independent disconnect and Host revocation, followed by resource/FPS review.
Use the previously authorized process-only policy bypass for this diagnostic:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/desktop-local-e2e.ps1 -NToOneOnly -ManualApproval -StreamSeconds 20 -KeepWorkspace
```

Do not install on server 166 or ship a four-viewer performance promise based on
contract tests or on a one-computer video run.

## Input/startup stabilization follow-up

Recovery source checkpoint: `64ae8b5` (qualification still pending). The operator
confirmed clicking the second approval; do not attribute the failed runs simply
to missing operator action. In run 14, consent-progress proved native acceptance
and signaling send, and the active encoder reported 1920x1080 hardwareMft=false.
The viewer then disconnected. In run 15 the added post-shutdown diagnostic
recorded `input-delivery-failed`, stage `owner-input`, before video presentation.

Two concrete lifecycle defects were reproduced by contract fixtures:
- RemoteSession.ReleaseInput could send while native initialization was still
  incomplete, fail on its unavailable pipe, then invoke the fail-closed abort.
- MainViewModel.ReleaseInput still targeted its incoming Host worker rather than
  the selected outgoing RemoteSession.
Both new tests FAILED on the old code (2/2), then passed after routing the release
to the selected Viewer and rejecting release before startup. No Viewer can own
remote keys/buttons before startup/focus authorization completes. Active-session
releases and native disconnect cleanup remain in place. Initialization now uses
the same serialized writer as all later IPC frames.

Another regression held the diagnostic journal writer while exercising actual
local named-pipe focus acknowledgements and epoch updates. Old code FAILED that
case after 12 seconds because the pipe reader awaited disk logging. Diagnostics
and UI delivery now share a bounded ordered 64-event queue off the reader;
critical focus/epoch handling remains on the reader. IPC writes no longer require
Dispatcher continuations. Journal writes are serialized and shutdown drains the
observation queue. Post-fix related tests: 7/7 PASS in 172 ms; this is contract
suite duration, NOT measured remote-input latency.

Final complete desktop suite after the lifecycle changes: 153/153 PASS, 11 seconds
(`.tools/n1-input-final-suite.log`). Native 19/19 and server 154/154 remain passing;
subsequent native changes only add sanitized consent-progress markers and were
rebuilt/tested (`.tools/n1-consent-build-tests.log`, native 19/19). Raw approval
requests/IDs remain excluded. A new manual run is required to close the real
four-stream gate; do not infer acceptance from these contract results.

## Latest attended result: local four-viewer PASS (supersedes earlier local gates)

Run `artifacts/desktop/e2e-20261112-143302`, command exit 0:
- Four separate manual view-only approvals; the operator visually confirmed real
  desktop video in all four Viewer windows.
- Per-viewer final presented/decoded counters: V1 1732, V2 1189, V3 1052, V4 910.
  Durations differ because approvals were sequential; these totals are not FPS.
- Closing V2 left V1/V3/V4 presenting. Host stop-all revoked all remaining peers.
- Four distinct Host encoders captured/encoded real desktop; input_applied=0 in
  every Host worker. No approval command or OS input was injected by the runner.
- All 29 sampled fixture processes had exited after cleanup. This short result
  is not evidence of leak-free long-duration operation.

Hardware: i7-2600, 8 logical processors, 15.89 GiB RAM; Intel HD Graphics driver
9.17.10.4459; Windows 10 Pro Education build 19045. All FOUR active Host codec
journals report 1920x1080 and hardwareMft=false (software encoding). Decoder GPU
execution and GPU-utilization qualification remain UNVERIFIED.

Measured common overlap window uses min/max QPC from the resource samples:
282558234778..282575558381 microseconds, **17.323603 seconds**. The runner's
20-second phase includes sampling overhead; do not call this an exact 20-second
measurement. FPS is number of Present-return records in that common window
 divided by its duration. Percentiles use linear interpolation. These are
Present-return intervals, not visible-display latency or Internet measurements.

| Viewer | Frames in window | Presented FPS | Interval p50 / p95 / p99 ms | Maximum interval ms |
| --- | ---: | ---: | --- | ---: |
| V1 | 377 | 21.76 | 42.98 / 75.18 / 90.74 | 281.44 |
| V2 | 375 | 21.65 | 44.42 / 72.98 / 95.54 | 272.65 |
| V3 | 376 | 21.70 | 44.66 / 73.92 / 100.37 | 180.20 |
| V4 | 388 | 22.40 | 42.72 / 73.07 / 104.10 | 233.32 |

In-window decode p95 is 4.80..5.56 ms; render submission/Present-return p95 is
1.08..1.14 ms; frame-queue age p95 is 3.46..3.66 ms. Four-stream stable 30 FPS is
NOT achieved by this run, and occasional presentation spikes remain. No claim is
made about the dominant encode/readback stage without further host profiling.

Combined owned processes (five WPF apps plus 24 native workers including idle
listeners): mean CPU 51.08% of whole machine, peak private bytes 1509.05 MiB,
aggregate handles 18675..18790 and threads 517..563 during this short window.
Signaling and unrelated processes are excluded. These totals combine Host AND
four Viewer roles on one machine; they are not physical-Host-only resource costs.
Raw evidence: n1-resources.csv, n1-window-summary.json, n1-hardware.json, per-peer
media/presentation/ownership CSVs and n1-result.txt under the run directory.

Public server 166 is unchanged. A separate plan-first updater source,
`deploy/windows/Update-MultiViewer166.ps1`, prepares quota 4/4 and preview.37.
Its syntax/quota-preservation function passed offline checks, including keeping
sessionSeconds=600 and non-quota settings intact. Actual server execution is
UNVERIFIED and requires operator review/manual UPDATE-N1; no IIS/TLS/firewall/
trust/service/token/session-duration change is included. The old updater remains
unchanged. Package manifests/hashes must be generated from the actual release.

The next performance task is profile the independent software capture/readback/
encode contexts under concurrent load, preferably on supported modern hardware;
do not rewrite the encoder solely on this short legacy-machine result. Physical
LAN/Internet N:1, real controller exclusivity, reconnect soak and retained-handle
characterization remain separate qualification gates.
