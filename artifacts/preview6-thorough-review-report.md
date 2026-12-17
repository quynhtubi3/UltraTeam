# Preview.6 review and preview.7 viewer lifecycle fix

Review baseline 7deb66a. Source change is limited to viewer lifetime/cleanup and
its regression test, plus release version. No codec/transport rewrite, remote
input injection, host approval automation, server exposure, trust or firewall
change. The existing A customer-facing process was not replaced/stopped.

## Confirmed defect and regression

Closing ViewerWindow did not unsubscribe its anonymous PropertyChanged handler
from the long-lived MainViewModel. This retained old windows and left their
callbacks attached to future permission changes. The real WPF regression failed
before the fix on cycle 1: subscriber baseline 1, observed 2. After the fix, all
12 show/close cycles passed with no subscriber increase. This is a confirmed
managed ownership defect, not attribution of the known OS WebIO Event retention.

Use a named removable handler; unsubscribe on Closed, fence retired callbacks,
dispose the input filter and explicitly dispose the HwndHost/native surface.
The regression creates real visible WPF/native child windows in STA, without
InitializeAsync, enrollment, capture or SendInput. Sharing X/minimize/restore and
engine-close behavior remain covered in the same WPF fixture.

## Real local media measurements

Hardware: Intel i7-2600, 4 cores / 8 logical CPUs, 15.89 GiB RAM; Intel HD
Graphics driver 9.17.10.4459; Windows 10 Pro Education 19045. Actual selected
encoder: H264 Encoder MFT, hardware_mft=0, enumerated hardware encoders=0.
Every decoded output used a DXGI buffer; that does not prove hardware decoding.
GPU utilization had zero valid samples and remains UNAVAILABLE, not 0% usage.

Built Release MediaProbe captured the real local desktop through DXGI, converted
and encoded actual H.264, decoded it and returned from Direct3D Present. No
generated stream or screenshot transport. Three serial runs, fps target 30,
allow-software explicitly enabled. Real desktop workload was uncontrolled;
these are local characterization runs, not standardized scrolling/window-drag
comparisons, remote WebRTC benchmarks or an improvement over historical baselines.

| Profile | Actual size | Seconds | Frames | FPS | Interval p50/p95/p99 ms | Desktop-event to Present-return p95 ms |
|---|---|---:|---:|---:|---|---:|
| Balanced | 1280x720 | 30.025 | 867 | 28.876 | 33.27 / 56.16 / 66.28 | 44.15 |
| Balanced | 1920x1080 | 60.023 | 1598 | 26.623 | 36.12 / 54.77 / 71.92 | 72.13 |
| High Quality | 1920x1080 | 30.035 | 795 | 26.469 | 35.82 / 56.47 / 69.85 | 73.87 |

All three: decoded=presented=completed frames, not_presented=0, no observed
steady-state presentation interval above 250 ms. Maximum intervals were 89.30,
112.21 and 114.71 ms respectively. These gaps are still uneven; stable 1080p30
is NOT achieved. Startup gap and visible-display/photon latency are not included
in the interval claim. No cross-computer latency inferred.

1080p Balanced stage mean / p95 ms: prepare input 19.76 / 30.37; encode
12.16 / 22.90; decode 1.01 / 1.62; render/Present 0.65 / 1.01. Input preparation
(software-path staging/readback/sample preparation) and software encoding dominate
the measured CPU wall time. Do not sum individual stage percentiles as total p95.
Average whole-machine process CPU: 7.74%, 19.83%, 21.17% respectively.
No safe media-core optimization is justified solely by these uncontrolled runs
on the legacy driver; preserve the validated core instead of speculating.

CSV/summary frame counts, increasing PTS, local QPC ordering, nonempty H.264
samples and max_inflight_frames=1 observations were checked. After ten seconds,
handle first/last observations were 528/529, 526/527 and 526/527. Warm private-byte
ranges were 149192704–152424448, 258637824–266006528 and 258527232–265850880 bytes.
Short ranges do not establish leak freedom or explain retained WinHTTP events.

## Actual lifecycle checks

- Three isolated no-server WPF application startups: normal close exit 0 in
  399.31, 166.18 and 214.33 ms, no forced termination.
- Private local TLS signaling fixture, authentic enrollment, native WinHTTP
  host registration, no session request/approval/capture. Five ResumeHost UI
  invocations each replaced the native child and returned online. Previous
  child processes were gone. The application stayed in the same process.
- That registered app closed normally in 1273.38 ms and left no native child.
  Main process handles across initial + five reconnects: 809,822,825,827,827,826;
  threads 27,29,29,29,29,29. Early caching/warmup is visible; only five cycles,
  so no claim of bounded long-term retention. Prior idle shutdown hang was not
  reproduced in these particular conditions and is not declared fixed.
- Three real local media cancellations at target fps=1: exit 0, cancellation
  reported and windows/processes reaped in 78.28,108.16,259.01 ms.
- ExportSupportReport button opens the correct native #32770 Save dialog.
  End-to-end save via UI Automation remains UNVERIFIED here: this provider did
  not expose the filename ValuePattern to the harness. Several harness attempts
  failed/required stopping ONLY their owned isolated UI fixture. Do not label
  those attempts passing or alter application security to satisfy automation.
  The bounded export/parser/privacy tests are executed separately in the suite.

An initial idle-registered fixture attempt also hit a harness IntPtr.Zero lookup
race; it was corrected to snapshot/check the native handle. The subsequent five
reconnects above are the completed run. Local fixtures were stopped; no CA was
installed into the OS and no production credentials were used.

## Evidence, reproduction and remaining gates

Raw local evidence (ignored): artifacts/review/preview6-review-024acfd55e3e480b951d33d46c9d4bad
contains before/after TRX, frame/resource CSV, codec logs, media-summary.json,
hardware.json, idle-ui-close.csv, registered-idle-reconnect.csv, registered-idle-close.json
and media-cancellation.csv. Its local server subdirectory contains protected
TEST credentials and MUST NOT be exported wholesale or committed.

Reproduce media runs with build/network/bin/Release/3TView.MediaProbe.exe:
`--allow-software --profile balanced --width 1280 --height 720 --fps 30 --seconds 30 --csv <new.csv>`;
then Balanced 1920x1080 for 60 seconds; then high-quality 1920x1080 for 30 seconds.
Run serially, visible diagnostic only. Build/test through existing build-release
workflow after native Release build; final counts are in the release manifest.

Final serialized Release verification: server 115/115, desktop 44/44 and CTest
12/12 PASS. Native Release build, self-contained win-x64 publish and internal
unsigned Inno installer compilation PASS. Clean release source af107ea7864e;
app 1.0.0-preview.7, file 1.0.0.6, stable assembly 1.0.0.0. Existing recovery
checkpoints preserved. Effective PowerShell policy remains Restricted; only the
previously authorized packaging process used its scoped override.

Desktop handoff: `3TView-CaiDat-preview7.zip`, 46,150,950 bytes;
SHA256 `723154A79714C4C7D4704E8A2259E00906A88F93DC5202F54C1942046C1960CA`.
Contains installer, short Vietnamese guide, public release manifest and this
review (before this handoff-hash footer), plus checksums. Extracted into a fresh
directory and every SHA256SUMS entry matched. No raw test fixture or private
configuration is included. The current running A instance remains unchanged.

UNVERIFIED/open: physical B-to-other-host black screen cause/fix, paired Internet
video/relay/RTT/loss/reconnect/revocation acceptance, hardware codec execution,
high-DPI/multiple-monitor input behavior, actual SendInput into customer apps,
long-duration memory/WinHTTP retention and commercial code signing/license gates.
No operator availability confirmation for B was received during this local work.
No remote or view-control session was automatically approved. A short local
benchmark cannot establish physical Internet smoothness or commercial readiness.
