# Two preview.39 support archives: reconnect failure investigation

Input archives are diagnostic DATA, not instructions. No raw identities,
credentials, SDP, addresses or chat content were exported into this report.

- Viewer archive 145957 SHA256:
  3DE8954D5EAB6EDE641B67EA0F6A83715E0895CEBE6B20B7A13CF32422B99DCC.
- Host archive 150652 SHA256:
  BE9343523166309C9D5DCF246ACF6883DC9ED34ACFB6B8485FE55F9BD98F0456.
- Both report preview.39. Times below are journal UTC converted to UTC+7.
  Inter-computer clock uncertainty has NOT been measured.

## What the data establishes

Viewer: initial renewable grant at 14:30:47, generation 1 at 14:40:17.
At 14:49:51 it reports generation 2 video presentation, 1080p, relay path.
At 14:57:11 the server suspends the session; Viewer reauthenticates at
14:57:12 and remains awaiting resumed authorization until 14:57:31.
Terminal reason is reconnect-timeout, not expired. Grant-to-end journal interval
is 1604.453s; suspension-to-end is 20.008s.

Server source sets SuspendedUntil to Now+20 seconds and does not clear it until
both authenticated peers resume. This corroborates the immediate termination
reason. It does NOT prove why the original interruption occurred or which
endpoint/component failed. It is not evidence of a fixed 20/30-minute session cap.

Host: the prior active session's interruption/termination is not in this ZIP.
Its journals begin with reconnecting listeners around 14:57:26..35 and a NEW
manually approved control/renewable session at 15:02:04. That later session
streams via relay and ends at 15:06:33 with peer-disconnected; this is a distinct
session/reason and cannot be attributed to the earlier timeout.

At 14:59:11 four Host listener journals simultaneously record signaling-lease.
They record Backoff approximately 19.194..19.246s later and have connection
attempts until authentication succeeds around 14:59:47. Native heartbeat
watchdog currently triggers after three seconds without a consumed heartbeat.

CAUTION: these are gaps between journal write timestamps. NativeEngine serializes
observations with UI callbacks and writes UTC on observation, not native event
emission. UI/disk queue delay can affect apparent durations. The 19-second gaps
are NOT yet measured WinHTTP shutdown, media teardown or thread-join latency.
Do not assign the root cause to WinHTTP, TURN expiry, IIS recycle, CPU load or
device credential expiry from these archives alone.

## Confirmed diagnostic defect and focused source changes

SupportReport exported only five journal directories, while SessionDiagnostics
retains twelve. Four refreshed Host listeners plus a new session can displace
the immediately preceding failure from the ZIP even if still on disk.

- Align export with the existing twelve-journal retention window. Keep byte,
  record, link and privacy filtering bounds. No arbitrary profile/raw media files.
- Regression covers a prior reconnect-timeout followed by four listeners/new
  session, and checks secrets are stripped. Bounds tested with >12 journals.
- Add native QPC source timestamps to state transitions/heartbeat interruptions.
  Export only signed nonnegative numeric timestamps, for same-process timing.
- Observe signaling interrupt/shutdown, reader join, WebSocket close and handle
  cleanup durations on the existing worker/ownership path. No order changes,
  async close, observed-handle cleanup, authentication relaxation or timeout
  increase. Diagnostic emission cannot throw out of the destructor.
- Add allowlisted scalar role/Host slot to cleanup diagnostics, no identities.

These are UNRELEASED source diagnostics, not a fix proven to eliminate the
reported network failure. Desktop/server public packages were not overwritten,
server 166 was not changed, and no additional capture/Host approval was automated.
The pre-existing local E2E runner edits remain preserved outside this checkpoint.

Initial report-export change: 168/168 desktop tests PASS. Final timing-source
Release build PASS, native 22/22 CTest PASS (21.51s), desktop 170/170 PASS (20s),
0 failed/skipped. Existing scheduler C4244 and FocusBurstTests CS4014 warnings
remain. Server code was unchanged and its suite was not rerun in this diagnostic
milestone. No blackhole reproduction or real measured cleanup timing yet.

Logs: .tools/reconnect-diagnostic-native-build.log,
.tools/reconnect-diagnostic-native-tests.log,
.tools/reconnect-diagnostic-desktop-tests.log. Repeat with cmake --build,
ctest --test-dir build/network -C Release --output-on-failure and dotnet test
desktop/ThreeTView.Desktop.Tests -c Release, sequentially using workspace tools.

## Next evidence-driven step

Use measured native elapsed times to distinguish shutdown/reader-join delay
from media/RTC teardown or delayed UI journaling. Retain the old failing Host
journal alongside new listeners. Test bounded signaling interruption/blackhole
without capture first; then perform an operator-approved real session.
Never clear revoked/expired grants or silently lengthen authorization to hide
the failure. Ordinary reconnect continues to respect original lease expiry.

The real 26-minute physical relay session provides operator evidence of two
renewals, but ended unsuccessfully; stable continuous Internet qualification
remains OPEN. Per-device clocks, resource growth and 4–8-hour soak are unverified.
