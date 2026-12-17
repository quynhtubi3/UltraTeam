# Concurrent controllers — source milestone, 2026-11-18

Recovery tag: `3tview-before-concurrent-control-32d6201`.
The user approved up to four controllers sharing one Windows desktop, retaining
individual manual Host approval. This supersedes exclusive handoff as the
product priority. No update has been executed on 166. Existing preview.40
packages remain unchanged; this is not a release or physical acceptance.

## Implemented

New operator setting `concurrentControl` defaults OFF. Deployment validation
requires persistent enrollment, no legacy tokens, at most four Host viewers and
no live-control-handoff mode. Both peers advertise `concurrentInputProtocol=1`;
all connected isolated Host slots must support it. Each individually approved
control grant carries `concurrentControl=true`. Missing support retains the
exclusive path. Concurrent and exclusive reservations cannot mix, view-only
remains view-only, and resume cannot lose concurrent capability. Renewable
leases preserve expiry, fresh-peer, nonce rotation and revocation rules.

WPF admits each approved slot when the authenticated server advertises support,
retains the native mapping/poison event across worker replacement, and preserves
existing stop-one/stop-all actions. Updated text explains shared keyboard/mouse.
Native input stays on the existing authenticated data-channel callback path;
text retains worker acknowledgements. No video or input processing is moved
through WPF. Existing queue/rate limits and inputEpoch/focusEpoch fences remain.

## Ownership

The pointer-free SID-restricted 4 KiB native ledger contains per-slot generation,
held-key/button bits, partial Unicode ownership, PID and process creation time.
It contains no credentials, chat content or pixels. One short transaction on the
existing HostControl mutex serializes an entire move/click, key, text or cleanup
operation. A second holder joins ownership without an extra OS down. Unowned ups
do nothing; only the final owner emits OS up. Generic Ctrl/Alt/Shift and left-key
aliases share physical ownership, preserving their original held bits.

Text is rejected while another participant holds modifiers/buttons or a partial
Unicode unit, rather than releasing that person's keys. Existing cleanup can
finish after poison. A bounded 25 ms mutex timeout, abandonment, failed cleanup
or dead recorded owner poisons control; cached process handles/creation times
avoid PID-reuse confusion. Other controllers stop, automatic replacement cannot
reset poison, and the Host receives `input-cleanup-unverified` with manual review
instructions. No key-up is guessed for a dead worker and no undocumented handles
are closed. Updated legacy workers check that the ledger is quiescent before
acquiring an exclusive lease.

Existing named objects are checked before use with GetSecurityInfo: owner must
be this user, the current token's trusted default owner, or SYSTEM; the protected
DACL must only allow this user and SYSTEM. A world-accessible pre-created map is
rejected before any input. Native tests cover this negative case and a managed
fixture verifies an actual WPF-style keeper mapping through a separate native
process with fake injectors.

All participants still share one Windows pointer and keyboard state. Other
controllers' modifiers and local physical input can affect shortcuts. Users must
coordinate. Normal SendInput UIPI/secure-desktop restrictions remain unchanged.

## Executed results

| Check | Result |
| --- | --- |
| Native Release build | PASS |
| Native CTest | 25/25 PASS |
| Full signaling suite | 233/233 PASS |
| Full desktop suite | 175/175 PASS |
| Dedicated concurrent signaling cases (included above) | 8/8 PASS |
| Two manually approved concurrent local grants + real video | PASS |
| Explicit server revocation for every Viewer in pre-fix manual runs | FAIL: one Viewer per run ended by reconnect-timeout; fixed path needs another attended run |
| Actual control from both Viewers | UNVERIFIED; operator twice confirmed testing only one |
| Physical concurrent input, resource soak, latency/FPS | UNVERIFIED |

Native fixtures replace every injector. They exercise four owners, modifier
aliases, three buttons, unowned ups, independent cleanup, stale generations,
failed releases and partial Unicode. Actual mappings/mutexes coordinate multiple
instances; an isolated child exits without destructors while owning FAKE input.
Replacement is rejected after poison. A deliberately blocked transaction checks
bounded failure/cleanup. No contract fixture approves a desktop or calls SendInput.

Server cases cover four grants, manual-approval boundaries, foreign/revoked
sessions, compatibility fallback, configuration guards and fresh-capability
renewal while another controller remains independent. Desktop cases cover
reservation isolation, view-only/poison fences and privacy-safe diagnostics.

Final logs: `.tools/concurrent-final-{native-build,native-tests,server,desktop}.log`.
Scheduler C4244 / FocusBurstTests CS4014 and ASCII-only fixture argument narrowing
warnings remain. No measured
latency or FPS gain is claimed from these tests.

Local run `artifacts/desktop/concurrent-20261118-090307` exited 0 after separately
manual-approved control grants and both real H.264 streams. Review found that
the original runner counted a reconnect timeout as revocation; its original
PASS is superseded by `acceptance-review.json` preserved beside the raw result.
The operator authorized process-only Bypass for the exact two-Viewer, 120-second
diagnostic. Both Host encoders reported software MFT at 1920x1080. Viewer1
presented 3,756 additional frames across 128.13 s between its first positive and
last complete media samples (29.31 FPS); Viewer2 presented 3,594 across 122.18 s
(29.42 FPS). These unequal windows include ordinary diagnostic-desktop activity,
not a controlled before/after benchmark or physical/Internet measurement.
Presentation counters describe Present return, not visible-display latency.

All 17 sampled client/engine fixture processes were absent after cleanup.
The Host streams recorded 0 and 4 accepted input commands respectively; all four
were mouse events, with zero recorded release failures. Keyboard operation on
both Viewers and true simultaneous human interaction are NOT proven by this run.
The operator confirmed only one Viewer was manually exercised. Short cleanup does not establish leak-free
operation or resolve known WinHTTP/WebIO process-lifetime retention.

The labelled repeat, `concurrent-20261118-091429`, also admitted two manually
approved control grants and both real streams, but again only one input worker
was exercised. One Viewer ended `peer-disconnected`; the other ended
`reconnect-timeout` about 20 seconds later. Its raw result also has a superseding
acceptance review. The label helper initially failed under PowerShell 5 (`nint`
type unavailable), before any connection request. It was corrected to IntPtr;
the unapproved diagnostic Host and verified loopback server were cleaned up.

## Cancellation fix discovered during the manual run

Media cancellation could unwind runAttempt before the normal disconnect send.
This left an approved peer to end through the server resume grace. A new
LocalStopNotice now runs on explicit-stop unwinding, AFTER the native input
release guard and BEFORE peer/signaling destruction. It sends the current
session/nonce (preferring a pending renewed approval), then waits up to 250 ms
for the server's matching terminal event after the existing bounded write.
An outage never obtains an invented acknowledgement. Network interruption
without local stop stays resumable. The server acknowledgement is not key-up
proof; native cleanup and poison enforcement remain independent.

Cancellation/order/nonce/timeout fixtures pass without actual input. An actual
WinHTTP private-TLS fixture runs three dummy registration/disconnect cycles,
with no actual session approval or media: all three disconnects were confirmed,
maximum stop 18.306 ms, 12/12 owned HTTP handles closed, zero live callback
contexts after drainage. This tests the signaling mechanism, not the complete
post-fix media-cancellation path. The manual runner now FAILS explicit revocation
when a Viewer only reaches reconnect-timeout. No post-fix attended desktop run
is claimed. Support journals retain safe local-stop sent/confirmed booleans.

## Reproduction

```powershell
& .tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release --parallel 4
& .tools/cmake/cmake/data/bin/ctest.exe --test-dir build/network -C Release --output-on-failure
& .tools/dotnet10/dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
& .tools/dotnet10/dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

Manual runner: `scripts/concurrent-control-local.ps1 -ManualApproval -ViewerCount 2 -ObserveSeconds 120`.
It creates protected localhost TLS/enrollment/state and three WPF instances,
automates connection requests only, then waits for manual **control + chat**
approval. The operator tests a blank document from each Viewer. It never sends
control input. A process-only execution-policy bypass needs operator approval
for this exact script. No firewall/trust/persistent policy/166 change occurs.
The runner records real video, resource samples and Host Stop/revocation;
accepted native input counts alone do not prove visible Windows application
behavior. Incomplete control runs are left for operator cleanup rather than
force-killing active workers. Never distribute protected `.tools` profiles.

Next gates: two then four manually approved live participants; isolated disconnect
while another holds a key; revocation/reconnection/renewal; responsiveness under
software encode load and resource soak. One physical keyboard on localhost
cannot qualify simultaneous human input across physical computers. Deployment
needs newly versioned matched clients/server, a reviewed backup/updater and
explicit `concurrentControl=true` with quotas at most 4/4. Do not blindly edit
166 or overwrite preview.40 packages.

## API references

- [SendInput restrictions](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)
- [Shared mapping lifetime and synchronization](https://learn.microsoft.com/en-us/windows/win32/memory/sharing-files-and-memory)
- [Mapping security](https://learn.microsoft.com/en-us/windows/win32/memory/file-mapping-security-and-access-rights)
- [GetSecurityInfo](https://learn.microsoft.com/en-us/windows/win32/api/aclapi/nf-aclapi-getsecurityinfo)
