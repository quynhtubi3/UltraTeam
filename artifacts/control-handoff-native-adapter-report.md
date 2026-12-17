# Live control handoff: native and owner IPC adapter

2026-11-16. Builds on server protocol checkpoint b631fb9. This is a source
checkpoint, not a delivered installer or public live-control qualification.

## Implemented scope

- Per-peer secret wire token and control epoch; validation before input effects
  and again under the input lock, including Unicode units. Local callback
  generation, owner inputEpoch and focusEpoch remain independent fences.
- Homogeneous queued-release/reset preservation. Stale ups/releases cannot
  release keys belonging to a later authority. Legacy packet shape preserved.
- Bounded four-command owner bridge, request/grant/revoke action allowlist,
  fresh owner generation per availability interval and invalidation on attempt
  exit. Host/Viewer actions are checked independently by managed/native/server.
- Worker-thread integration of authenticated revoke, native cleanup receipt,
  target OS lease preparation, intent-bound commit and registration recovery.
  Each grant must match a new local Host intent; signaling permission alone is
  insufficient. No capture or input during the registration recovery barrier.
- Five-second server transition and eight-second local intent deadlines;
  no implicit retry, permission extension or poison reset. Local timeout and
  blocked notifications clean up immediately but ACK only a bound server revoke,
  avoiding duplicate transaction completion when revoke is already in flight.
- Managed owner epoch fencing runs on the pipe reader, independently of journal
  I/O/UI. Delayed commands retain their observed generation, not a fresh one.
- Allowlisted diagnostics export status only, never wire tokens/nonces/intents.

## Delivery gate

WPF NativeConfig does NOT advertise controlHandoffProtocol yet. Server
liveControlHandoff defaults false. Viewer request buttons, Host target selection,
shared HostControlReservation changes and attended end-to-end handoff are the
next milestone. Existing server 166, packages, websites, firewall, trust stores
and credentials were not modified. The pre-existing local E2E script changes
were preserved and excluded from this checkpoint.

## Verification

Native Release build succeeded. Full native build plus 22/22 CTest passed;
the input release fixture additionally exercises both wire and local generation
with fake injectors. Protected mutex/poison tests use unique self-process test
identities; no fixture calls SendInput. A final adapter-only rebuild also passed
after the blocked ACK ordering correction.

Managed desktop Release build/test: **166/166 PASS**, 0 failed/skipped, 18s test
duration. Managed signaling Release build/test: **218/218 PASS**, 0 failed/skipped,
38s test duration. Existing scheduler.h C4244
and FocusBurstTests.cs CS4014 warnings are not introduced by this change.

Raw ignored logs:

- .tools/control-handoff-native-all-build.log
- .tools/control-handoff-native-final-build.log
- .tools/control-handoff-native-final-ctest.log
- .tools/control-handoff-native-adapter-build.log
- .tools/control-handoff-owner-desktop-test.log
- .tools/control-handoff-owner-server-test.log

No new real-video benchmark, physical LAN/Internet handoff, real control input,
resource soak or combined renewable authorization test was performed. These
remain UNVERIFIED. The existing 22 CTest contracts/GPU resources are not a new
four-viewer handoff or hardware codec acceptance result.

## Reproduce

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```

Run sequentially. Do not enable the opt-in flags merely because contracts pass.
Renewable sessions are a separate unfinished attended milestone; the previous
operator-reported checkbox selection still reached the engine as finite consent.
Public 166 was last operator-confirmed at preview.37 with 600-second sessions.
Completing that consent path and testing renewal/expiry/revocation/TURN lifetime
is required before offering continuous sessions. Live handoff plus renewable
authorization is currently rejected by server configuration.
