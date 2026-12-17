# Control handoff native barrier — milestone 2, 2026-11-16

Continues server policy checkpoint `b7c6a18`. This is a native safety milestone,
not a completed live handoff feature or deployment. Preserve current manual Host
approval, IPC v3 inputEpoch/focusEpoch, exclusive OS mutex and poison keeper.
Recovery tag: `3tview-before-native-control-barrier-b7c6a18`.
Pre-existing manual-runner edits remain untouched and excluded from checkpoint.

## Actual source changes

`RemoteInput` now maintains a separate local native generation. Configure and
disable invalidate previously captured generations. apply() checks the captured
generation and live authorization predicate under the same mutex as injection,
including ordinary mouse/key events and release messages, not just Unicode.
An in-flight callback can no longer pass an earlier authorization check and
then inject after disable/reconfigure. Authoritative disable() still releases
owned keys, buttons and partially injected Unicode independently of network
permission and rate limits. Current-generation owned-up rate bypass is retained.

libdatachannel input callbacks capture the local generation and recheck peer
closing/authorized/connected-failure state and expiry at dispatch. Queued Unicode
gets a locally overwritten generation stamp; the worker checks it before apply.
An untagged queue reset fails closed and retires the peer rather than applying
a potentially old release to a new authorization. No sender-controlled local
generation is trusted. No uncompressed video or extra UI-thread work was added.
Homogeneous locally stamped queues preserve their generation when producing
overflow/age/reset release barriers. Normal overload can therefore release the
correct generation without unnecessary peer recreation; mixed generations never
inherit the newest authority. Untagged Viewer queues retain their legacy shape.

`releaseController()` runs on the mutex-owning worker: fence peer callbacks,
clear inbound input, disable/release owned input with at most three attempts,
then release/poison the OS lease. Failed fencing/cleanup cannot produce a complete
receipt; poison remains sticky. The helper is used by the existing attempt RAII
cleanup path, including exceptions. The receipt carries local flags and native
generation; it is not an authenticated signaling message on its own.

## New tests

`control_release_contracts` uses the actual RemoteInput class with EVERY injection
function replaced by a fake adapter. Real private SID-protected Windows mutexes
and poison events test clean successor admission and rejection after failed
cleanup. It tests old key-up/release/text/mouse rejection, an in-flight callback
across reconfigure, bounded retries, fence exception and lease-release exception.
No SendInput, real Host approval, remote control or desktop session is automated.
Existing input, ownership, file, cursor and media regressions are retained.

Build/logs and final counts are recorded after execution:

- `.tools/control-handoff-native-build.log`: initial Release build passed.
- `.tools/control-handoff-native-final-build.log`: complete incremental build.
- `.tools/control-handoff-native-regression.log`: CTest, including new contract.
- Managed reruns: `.tools/control-handoff-m2-desktop.log`,
  `.tools/control-handoff-m2-server.log`.

An initial full native run failed input_contracts at check 56: checking the
Unicode predicate both on entry and before each unit consumed an extra check
and changed cancellation behavior. The implementation was corrected, preserving
the existing once-per-unit last-moment check and generation fencing. The focused
input and cleanup suites then passed 2/2; a complete rerun passed 21/21 native,
155/155 desktop and 190/190 server. These were followed by the queue-generation
regressions above. Final source logs for those queue changes are
`.tools/control-handoff-queue-tests.log`,
`.tools/control-handoff-m2-verified-build.log`,
`.tools/control-handoff-m2-verified-ctest.log`,
`.tools/control-handoff-m2-verified-desktop.log` (final counts after completion).
The failed raw log is preserved; it is not represented as a passing run.

Final source validation completed: Release build PASS; **21/21 CTest PASS**
(40.07 seconds), **155/155 desktop PASS** (35-second reported test duration).
Server **190/190 PASS** (58 seconds) was executed in this milestone; no server
source changed afterward. Native output and the engine copied into WPF output
have identical SHA256:
`7526F7F8B07BBC7597D296F60EA49A01B43BA7D8A242DBE61DD86E2F7853EADD`.
Existing C4244 scheduler conversion warnings and CS4014 FocusBurstTests warning
remain; no new compile errors. This is local output consistency, not a newly
packaged installer or an actual remote-control acceptance result.

## Still required before exposing buttons

The M1 coordinator is not yet wired to native receipts through SessionHub or
owner IPC. Existing product permissions are unchanged. Future integration must
authenticate the exact Host worker/session nonce/transaction, negotiate endpoint
capability and fence EACH input-channel packet with a wire control generation.
This local callback generation does NOT authenticate delayed packets arriving
after a future live regrant; it cannot substitute for that wire generation.
Never set CanControl=true or change server permission as a shortcut. New grants
require verified target native lease readiness, with expiry/revocation terminal.

Next: implement this authenticated protocol/IPC adapter, then WPF request/grant/
revoke commands and manually approved two-Viewer handoff tests. Real held-key
cleanup, physical LAN/Internet, reconnect during handoff and resource soak are
UNVERIFIED. No fresh latency/FPS benchmark was run; no speedup is claimed.
No server 166, certificate, firewall, credentials, installer or public setting
was changed. Server 166 remains operator-reported preview.37, quotas 4/4.

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```
