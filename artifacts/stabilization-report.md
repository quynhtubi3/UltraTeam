# Phase 2A stabilization and profiling — 2026-10-27

Recovery baseline: `74e5985c0f4cc6e11a409470eaf6e92a72f91e3b`, preserved as
`phase2a-verified-74e5985`. This work preserves the existing DXGI → H.264 →
authenticated, host-approved libdatachannel → MF decode → D3D presentation path.
No remote input, UI redesign, new media transport or new dependency stack was added.

## Ownership findings

Two retention patterns were reproduced. They must not be combined into one leak:

1. Repeated COM/MF startup/shutdown around encoder initialization intermittently
   left Windows thread-pool clusters (Events, TpWorkerFactory, IRTimer,
   IoCompletion, WaitCompletionPacket). In a fresh 50-cycle encoder-only process,
   post-cycle handles increased **185 → 283**, Events **24 → 59**. With one owned
   COM/MF runtime covering the same 50 cycles, post-cycle counts were **261 → 259**
   while that runtime was active, then **185 handles / 24 Events** after its final
   shutdown. This justifies owning COM/MF on the same media worker across retries,
   rather than initializing/shutting it down for each peer attempt. Peers, codecs,
   capture and D3D resources still belong to individual attempts. This is a
   lifetime fix for the demonstrated churn; it does not prove Windows has no
   process-lifetime caches or that every possible COM reference has been audited.
2. A separate **one unnamed Event per signaling reconnection after warmup** survives
   all tracked WinHTTP handle closes. Fifteen secure signaling-only registration
   cycles showed Events **110 → 126**, including warmup, then **126** at both 3 and
   30 seconds idle. Total handles were **411 → 429 → 427** after idle, GDI **0**,
   USER **1**, and **60 opened / 60 closed / 0 close failures** for WinHTTP handles.
   Creation stacks for surviving Events include `NtCreateEvent` → `KERNELBASE` →
   `webio.dll+0x6f7a` → `webio.dll+0x6e30/+0x6d8e/+0x6d0e` →
   `WINHTTP.dll+0x5fdc/+0x5dee/+0x3980e` → the application. They first appear in
   the TLS request/response interval, before application certificate validation
   and before starting the WebSocket reader. The tested DLLs are WebIO
   **10.0.19041.1**, WinHTTP **10.0.19041.3636**. This localizes the persistent Event
   retention to the Windows WebIO/WinHTTP path, independently of video or WebRTC.
   Local export/module offsets do not identify Microsoft's private allocation
   policy. It is **unresolved** whether a longer OS cache lifetime or an OS defect
   explains it; no bounded-cache or leak-free claim is justified. Do not close
   opaque observed handles or transplant a session cache without further evidence.

COM-only, MF-runtime-only, D3D-device-only, decoder-only and peer-construction-only
15-cycle fresh processes had stable post-cycle handle/Event counts:

| Component | Total handles, first → last | Events, first → last |
| --- | ---: | ---: |
| COM | 141 → 141 | 19 → 19 |
| MF runtime | 144 → 144 | 21 → 21 |
| D3D device/manager | 162 → 162 | 23 → 23 |
| Decoder initialization | 168 → 168 | 25 → 25 |
| Peer construction/cleanup, no negotiation | 141 → 141 | 17 → 17 |

These are component isolation tests, **not fake media acceptance tests**. GDI/USER
counts stayed 0/1 in these console probes. Private bytes and working sets are in
the raw CSVs and are not identical to live allocations. Decoder private bytes
rose approximately 0.95 MiB despite stable handles; heap call-stack attribution
is not available. Code uses scoped COM ownership and codec shutdown, but global
COM reference counts, live D3D object counts and individual allocation stacks
were not measured. No blanket resource-leak certification is made.

Raw ownership artifacts: `artifacts/network/stabilization/final-isolation/`,
`encoder-50.ownership.csv`, `encoder-shared-50.ownership.csv`,
`signaling-staged/`, `signaling-traced/`. Snapshot records explicitly distinguish
an active runtime from full runtime shutdown. Handle values can be reused; the
NT creation-history ring is bounded and may omit older creation stacks.

## Pacing and startup changes

The existing thread census ran on the media worker. Measured census wall time
was **106.32 ms mean, 146.76 ms maximum**, approximately once per second. Moving
that census to an owned, cancellable collector thread removes that synchronous
media-worker stall. The collector is joined before its output/state is destroyed.
No process-global timer-resolution change was added.

The receiver occasionally saw an initial IDR without available SPS/PPS. Previously
it reached the MF decoder, caused a **300 ms decoder-output timeout**, then waited
behind the normal PLI gate. A matched 8-second 3% burst-three synthetic-loss test
showed **213 → 233 presented frames**, **one → zero decoder errors**, and maximum
presentation gap **498.96 → 189.22 ms**. The latter includes startup; steady-state
must be assessed separately. The receiver now caches/repeats parameter sets for
IDRs, rejects an undecodable IDR before MF, invalidates dependent frames and uses
a bounded 100 ms urgent PLI gate for this recovery. Ordinary PLI pacing remains
bounded. It does not decode arbitrary dependent frames after loss.

A queue-age diagnostic could previously show a small negative value because the
loop timestamp preceded an asynchronous frame arrival. It now takes a fresh
monotonic timestamp after dequeue, also used for the existing 150 ms age bound.
Drop diagnostics distinguish missing parameters, old frames, decoder recovery,
dependency waiting and frame-queue overflow. Capture misses are observable as
capture attempts minus successful acquisitions; they are not all encoded-frame
losses. Queues retain their existing limits (three complete frames; bounded RTP
repair/history and synthetic delay queues).

## Comparable short before/after runs

Fresh processes, same machine/unlocked desktop/output, actual local window
movement, explicit dimensions, low-latency profile, 30-FPS target, 6-Mbit target,
software encoder, local host ICE path, no synthetic impairment, no GPU query
instrumentation. Builds/probes were not run concurrently with this matrix.
The preserved baseline binary lacks profile flags, so its paired current run
explicitly uses its original low-latency settings. Each run lasts about 20 seconds.
These results isolate the pacing/startup changes; they preceded the subsequent
runtime-owner change, whose purpose and separate lifecycle validation are above.

| Dimension | Revision | Frames / active seconds | Presented FPS | Steady gap p95 / p99 ms | Steady gaps >100 / >250 ms |
| --- | --- | ---: | ---: | ---: | ---: |
| 720p | `74e5985` | 575 / 20.0191 | 28.7225 | 62.49 / 78.21 | 0 / 0 |
| 720p | pacing/startup fixes | 600 / 20.0254 | 29.9619 | 37.81 / 48.93 | 0 / 0 |
| 1080p | `74e5985` | 548 / 20.0165 | 27.3774 | 70.45 / 103.75 | 7 / 1 |
| 1080p | pacing/startup fixes | 581 / 20.0219 | 29.0183 | 51.42 / 76.95 | 0 / 0 |

Historical verified 60-second results remain **28.94 FPS at 720p / 27.94 FPS at
1080p**. Do not present the shorter new samples as equivalent sustained runs or
claim stable 1080p/30 FPS.

## Current profile/workload matrix

Each cell is a separate approximately 20-second two-process run, not a real LAN
or Internet test. Pixels come exclusively from actual desktop duplication. Both
processes share the same CPU/GPU/display. The viewer can be visible inside the
captured desktop, so the nominal Static workload means no deliberate motion,
not an independently verified perfectly static source. The
document workload scrolls a visible local RichTextBox containing repeated text;
it is a controlled text workload, not a representative document application.
Balanced initially targets 8 Mbit/s and High Quality 16 Mbit/s; the existing viewer
requests a **6 Mbit/s ceiling** in both. All runs explicitly target 30 FPS/size.
Thus this matrix does not establish a steady-state quality advantage for High
Quality, and the bitrate ceiling was not redesigned in this stabilization work.

| Profile / size | Static FPS | Window movement FPS | Document scrolling FPS |
| --- | ---: | ---: | ---: |
| Balanced 720p | 29.6790 | 29.9087 | 29.4241 |
| Balanced 1080p | 28.8147 | 27.4716 | 25.9147 |
| High Quality 1080p | 26.9580 | 27.7658 | 25.0552 |

Steady-state p99 presentation intervals, respectively static/movement/scrolling:
720p Balanced **52.60 / 55.85 / 64.92 ms**; 1080p Balanced **68.75 / 86.37 / 94.92 ms**;
1080p High Quality **90.09 / 81.13 / 84.67 ms**. No matrix run had a steady gap above
250 ms. Startup connected-to-first-Present was **62.75–175.91 ms** across the nine
current matrix runs, distinct from approval, setup, ICE and authorization time.
Initialization and first transmission/first presentation anchors are logged as
`STARTUP` using monotonic QPC timestamps.

For example, the 1080p Balanced movement run measured combined host
capture/device/encoder setup **246.654 ms**, combined viewer decoder/renderer setup
**104.173 ms**, approval-to-connected **447.830 ms** at the viewer, first host
transmission **493.814 ms** after approval, and first viewer Present return
**530.912 ms** after approval (**83.082 ms** after connection). These are individual
observations, not p95 initialization guarantees. Codec construction was not
separately traced from device/capture construction; no claim is made that the
entire 246.654 ms belongs to the encoder. First encode-stage duration is available
in the first host CSV sample. Setup and user-consent delay must not be confused
with steady-state frame intervals.

## Detailed 1080p bottleneck

Representative query-free Balanced 1080p/window movement run: 552 successful
host samples, 550 decoded/presented frames in 20.0207 seconds. All values are
**milliseconds of measured CPU elapsed time**, including waits where specified.
Percentiles are linearly interpolated from finite samples; raw CSVs are retained.

| Stage | Mean | p50 | p95 | p99 |
| --- | ---: | ---: | ---: | ---: |
| DXGI acquisition | 0.358 | 0.067 | 0.323 | 9.676 |
| Cursor CPU submission | 0.242 | 0.185 | 0.402 | 1.102 |
| Color-conversion CPU submission | 0.691 | 0.530 | 1.282 | 3.854 |
| Readback CopyResource submission | 0.533 | 0.396 | 1.030 | 3.479 |
| Blocking readback Map | **13.966** | **13.985** | **19.530** | **24.763** |
| MF buffer allocation + Lock | 0.055 | 0.047 | 0.091 | 0.222 |
| NV12 pitched row copying | 1.809 | 1.517 | 3.212 | 7.604 |
| MF input → H.264 availability/normalization | **11.278** | **9.167** | **24.603** | **37.426** |
| Capture through encoded output | 29.017 | 27.050 | 45.972 | 62.912 |
| H.264 RTP packetization boundary | 0.259 | 0.112 | 0.458 | 3.767 |
| Library encrypted send-callback wall sum | 1.449 | 0.750 | 2.637 | 18.147 |
| Entire synchronous sendFrame | 1.801 | 0.930 | 3.393 | 23.003 |
| Decode output | 1.007 | 0.774 | 1.767 | 5.722 |
| D3D render → Present return | 0.678 | 0.482 | 1.307 | 3.825 |

In that run, measured machine-normalized process CPU averaged **20.08% host /
2.84% viewer** (p95 **27.20% / 4.10%**). Peak private bytes were **163.70 MiB /
104.00 MiB**, live thread census peaked at **35 / 26**, GDI **9 / 9**, USER
**16 / 19**. These are active-session peaks, not retained-after-cleanup values.
The queue held at most one complete frame in this run, with no queue drops or
decoder errors. These CPU/GPU resources are shared between both processes;
two-computer behavior must be measured separately.

The primary software-fallback cost is the synchronous GPU-completion/readback
boundary followed by CPU H.264 encoding, **not memory allocation**. Map includes
earlier cursor/conversion/copy work and scheduling; it is not an isolated PCIe
transfer measurement. Encoder outliers also exceed the entire 33.33 ms frame
budget. Transport is smaller on average but has measurable keyframe bursts; it
is not free. Packetization/send callbacks overlap and must not be summed.
No measured one-way wire transit is available from these callbacks.

No NV12 allocation pool or extra staging/surface backlog was added: allocation
averages only 0.055 ms, and extra readback buffering could add latency or violate
ownership on this hardware. Pitch/padding copies, sample lifetime, cursor
composition and codec bitstream behavior are preserved. Further media-core
rewrites on this unsupported hardware are not justified by the evidence.

The active encoder is explicitly **Microsoft H264 Encoder MFT, hardware_mft=0,
CPU NV12 input**. The decoder produces real DXGI output buffers, but hardware
silicon execution is **UNVERIFIED**. GPU utilization has no valid process-engine
samples on this legacy driver and remains unavailable. Separate D3D query runs
are retained under `profile-1080/`: enabling queries reduced measured throughput
to approximately **22.6 FPS**, so they are not normal-throughput results or
validated isolated conversion/transfer timings. An exploratory 60-second run
also overlapped a diagnostic build and is excluded from comparable results.

## Tools, limitations and security

`wpr -start Handle -start CPU -filemode` failed with **0xc5585011** (performance
profiling policy could not be enabled). No WPR trace was collected. WPA,
WPAExporter, xperf, debugger/Handle utilities and the D3D SDK debug-layer DLLs
were unavailable in the inspected environment. The optional self-process NT
snapshot/handle tracing and local DbgHelp module offsets provide narrower
evidence; they do not substitute for heap, COM or GPU live-object tracing.

An initial experimental NT tracing run of the encoder probe failed before its
final snapshot. NT creation tracing is consequently confined to the isolated
signaling probe; codec modes use read-only snapshots. The later 15-cycle and
50-cycle codec isolation runs completed. A separate early signaling probe setup
collided with another test server on port 8443 and correctly rejected its pin;
the isolation harness now provisions a random local port. Neither failed setup
is counted as a successful media test.

WinHTTP now also completes the documented WebSocket close handshake with a
bounded 500 ms timeout, after shutdown and reader join, before closing owned
handles. It did **not** remove the retained Event pattern. TLS chain/hostname and
configured pin verification before credential registration, host approval,
session nonce/fingerprint binding, encryption and revocation remain required.
The signaling service remains trusted to bind the approved peer identities.

References: [WebSocket shutdown](https://learn.microsoft.com/en-us/windows/win32/api/winhttp/nf-winhttp-winhttpwebsocketshutdown),
[WebSocket close](https://learn.microsoft.com/en-us/windows/win32/api/winhttp/nf-winhttp-winhttpwebsocketclose),
[NT diagnostic ABI reference](https://github.com/winsiderss/phnt/blob/master/ntpsapi.h).
The latter is an undocumented diagnostic contract, not a supported product dependency.

Physical two-computer LAN, regional Internet, real TURN path changes, long soak
tests, modern Intel/NVIDIA/AMD hardware encode/decode and optical visible-display
latency remain **UNVERIFIED**. No 60-FPS or commercial-readiness claim is made.

## Reproduction

See [STABILIZATION_WINDOWS.md](../STABILIZATION_WINDOWS.md) for exact sequential
commands, raw file definitions and prerequisites. Raw CSV/log/derived JSON files
remain ignored under `artifacts/network/stabilization/`; credentials, certificates,
dependency checkouts and captured desktop images are not committed. Historical
reports/raw reliability data were preserved using distinct output directories.

## Final-source stability and regression results

Environment: Windows 10 Pro Education **19045**, Intel **Core i7-2600, 4 cores /
8 logical processors**, approximately **15.89 GiB** visible RAM, Intel HD Graphics,
1920×1080 real DXGI source, D3D feature level **10.1**, legacy driver
**9.17.10.4459**, MSVC **14.29**, Windows SDK **10.0.19041**, CMake **3.31.6**,
.NET SDK **10.0.403**. Software fallback was explicitly authorized and printed.
Preserved baseline executable SHA-256:
`7E2A9A1417F5D0F32B21DE5469F116024BE319DF66A0199032840673D8564B35`.

After the runtime-owner fix, separate fresh-process runs measured:

| Configuration | Frames / seconds | FPS | Steady gap mean / p50 / p95 / p99 ms | Queue peak |
| --- | ---: | ---: | ---: | ---: |
| 720p Balanced, window movement | 1796 / 60.0293 | **29.9187** | 33.352 / 33.127 / 40.504 / 52.962 | 2 / 3 |
| 1080p Balanced, window movement | 5074 / 180.025 | **28.1850** | 35.453 / 33.207 / 55.682 / 77.130 | 2 / 3 |

Both had **zero decoder errors, zero queue drops, zero steady or startup gaps
above 250 ms**, all output decoded into real DXGI buffers and presented. The
longer 1080p run confirms continued operation, not stable 30 FPS or long-duration
leak freedom. Historical 60-second results were 28.94/27.94 FPS; these final runs
use Balanced with its initial 8-Mbit target (then receiver ceiling 6 Mbit), versus
the historical low-latency 6-Mbit configuration, and the 1080p duration differs.
Use the matched short table above for the controlled before/after comparison.

Linear-interpolated estimated capture-to-Present-return p50/p95/p99:
720p **25.407 / 51.299 / 65.264 ms**; 1080p **55.540 / 85.719 / 111.740 ms**.
Per-sample clock uncertainty p50/p95/max was **1.989 / 9.599 / 19.571 ms** at
720p and **14.185 / 21.827 / 36.530 ms** at 1080p. These are separate
distributions, not a combined confidence bound. Native stdout uses nearest-rank
percentiles (720p p95 51.4145 ms, 1080p 85.801 ms); the small difference is the
documented summary convention. Neither is capture-to-visible-display latency or
proof of a LAN latency target.

In the final 1080p run, Map wait averaged **15.287 ms** (p95 **19.638**, p99
**22.956**) and MF encoding averaged **9.726 ms** (p95 **19.360**, p99 **38.012**).
sendFrame averaged **1.538 ms** (p99 **19.430**), decode **0.876 ms**, render
**0.554 ms**. This corroborates the earlier bottleneck diagnosis. Thread census
still cost **102.714 ms mean** on the host, but ran off the media worker.

Final 1080p resource observations:

| Resource | Host | Viewer |
| --- | ---: | ---: |
| Machine-normalized process CPU mean / p95 | 19.409% / 26.050% | 2.372% / 3.704% |
| Private bytes at first sample after 10 s → final sample | 170,876,928 → 171,945,984 | 108,163,072 → 109,924,352 |
| Peak private bytes | 173,088,768 | 110,981,120 |
| Handles at first sample after 10 s → final sample | 774 → 765 | 725 → 716 |
| Peak live thread census | 35 | 27 |
| After full MF/attempt cleanup: handles / private bytes | 640 / 13,062,144 | 604 / 11,300,864 |

The final GUI window still exists at that worker-cleanup snapshot: GDI/USER **9/16**
on each process are not asserted to be leaks or already-destroyed UI objects.
The main thread subsequently destroys its window and exits. Private memory
drift of about 1–2 MiB during three minutes is retained as an observation; no heap
allocation attribution or leak-free claim follows from it.

The 40-second five-cut lifecycle run established **six authenticated connections
per peer**, with host/viewer aggregate media counts **911/909**. Host per-attempt
TpWorkerFactory/IoCompletion/IRTimer counts stayed **5/7/11** across all six
attempts, then fell to **4/6/8** after final MF shutdown. Full-cleanup snapshots
were **647 handles host / 607 viewer**; both closed **24/24** tracked WinHTTP
handles. The remaining gradual Event increase matches the separate signaling
retention finding. This is not a claim that reconnecting forever is leak-free.

Executed builds and tests:

- `scripts/build-network.ps1 -Test`: Release native executables, static dependencies
  and ASP.NET Core server built successfully; **11/11 CTest** passed. This includes
  **43 native contracts**, **38 network contracts**, real-desktop GPU ownership/pixel
  checks and upstream SRTP tests. The initial managed run passed 25 tests; the
  final additional live TLS regression was then compiled and the complete managed
  suite passed **26/26**, zero skipped.
- `scripts/validate-video-engine.ps1 -StabilitySeconds 120 -ProfileSeconds 3`:
  direct MSVC build and CMake Release build passed; **2/2 Phase 1 CTest** passed;
  real H.264 content, GPU-backed and CPU-backed decode output, NV12 padding,
  native CLI negative tests, visible cancellation and cursor smoke passed.
  Local cancellation took **302.22 ms** at 30-FPS target / **286.72 ms** at 1-FPS
  target. The **120-second local engine** presented **3581 frames / 120.023 s =
  29.836 FPS**; private bytes after ten seconds ranged **258,105,344–265,478,144**.
  This is local-engine evidence, not Internet performance. Hardware-required
  rejection passed; the positive hardware encoder check remains **BLOCKED**.
- `scripts/network-reliability.ps1 -Seconds 8 -SkipBaseline`: **13/13** local
  synthetic/lifecycle scenarios passed: 0/1/3/5% loss; burst-three at 1/3/5%;
  20 ms delay ±10 ms alternating jitter; 1-second blackout; three signaling cuts;
  authorization expiry; cancellation; signaling server loss. Three further
  signaling resumptions succeeded. Server loss terminated safely when the
  authorization service was unavailable; it was not treated as successful resume.
- `scripts/network-security-smoke.ps1`: **5/5** native-client negative checks
  passed (wrong pin, untrusted chain, wrong hostname, wrong private root,
  invalid token), without authentication/capture on rejected TLS configurations.
- The deterministic hub and actual TLS tests reject revocation while one peer is
  waiting to resume / while reconnection is in flight. Reuse of the old nonce
  after explicit termination remains rejected. These are authorization tests,
  not a claim of adversarial certification of all WebRTC inputs.
- Seven component-mode isolation runs, the additional 50+50 encoder comparison,
  the 13-run paired/profile matrix and the final 60-/180-second real network runs
  completed. Limitations/failures of experimental NT tracing and WPR are above.

Synthetic repair regression observations (approximately eight seconds per case;
the max gap here includes startup):

| Impairment | Presented frames | Repaired RTP packets | Decoder errors | Max gap ms |
| --- | ---: | ---: | ---: | ---: |
| 0% | 237 | 0 | 0 | 92.324 |
| 1% | 234 | 31 | 0 | 161.484 |
| 3% | 236 | 97 | 0 | 125.154 |
| 5% | 237 | 162 | 0 | 121.908 |
| 1%, burst three | 237 | 33 | 0 | 170.995 |
| 3%, burst three | 235 | 102 | 0 | 183.378 |
| 5%, burst three | 233 | 167 | 0 | 177.386 |
| 1% + delay/jitter | 234 | 602 | 0 | 126.861 |
| 1-second blackout | 193 | 309 | 0 | 1195.200 |

The blackout produced two gaps over 250 ms and recovered through the final
presentation at 7999.62 ms. Other listed cases had no gap above 250 ms. Queue
depth never exceeded three. Delay/jitter still induces many extra NACK repairs;
synthetic loopback performance cannot establish regional Internet recovery.

Actual commands used for the new major runs (execute sequentially):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -Test
.\.tools\dotnet10\dotnet.exe test server/NovaRemote.Signaling.Tests -c Release --nologo
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/resource-isolation.ps1 -Cycles 15 -OutputDirectory artifacts/network/stabilization/final-isolation
.\build\network\bin\Release\NovaRemote.ResourceProbe.exe encoder 50 artifacts/network/stabilization/encoder-50.csv
.\build\network\bin\Release\NovaRemote.ResourceProbe.exe encoder-shared 50 artifacts/network/stabilization/encoder-shared-50.csv
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/benchmark-network.ps1 -Seconds 20 -IncludeBaseline
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 40 -ReconnectCuts 5 -ResourceDiagnostics -Workload WindowDrag -OutputDirectory artifacts/network/stabilization/lifecycle-after
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1 -OutputDirectory artifacts/network/stabilization/security
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-reliability.ps1 -Seconds 8 -SkipBaseline -OutputDirectory artifacts/network/stabilization/regression
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -StabilitySeconds 120 -ProfileSeconds 3 -OutputDirectory artifacts/engine/stabilization
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 180 -Width 1920 -Height 1080 -Profile balanced -Workload WindowDrag -ResourceDiagnostics -OutputDirectory artifacts/network/stabilization/extended-final
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 60 -Width 1280 -Height 720 -Profile balanced -Workload WindowDrag -ResourceDiagnostics -OutputDirectory artifacts/network/stabilization/720-final-60
python scripts/profile-network.py artifacts/network/stabilization/extended-final artifacts/network/stabilization/720-final-60
```

Use a fresh output directory to preserve these historical raw runs. The source
checkpoint does not embed private test credentials or the preserved executable;
rebuild source at the recovery tag if the original binary is unavailable, and
record the newly built baseline's hash/toolchain.

## Exact changed files

- Native media/adapter: `native/graphics.cpp`, `native/graphics.h`,
  `native/network/impairment.h`, `native/network/main.cpp`,
  `native/network/media.cpp`, `native/network/media.h`,
  `native/network/scheduler.h`, `native/network/signaling.cpp`,
  `native/network/signaling.h`, `native/network/transport.cpp`.
- New optional ownership diagnostics: `native/network/ownership.h`,
  `tests/handle_trace.h`, `tests/resource_probe.cpp`; target/link configuration:
  `cmake/Network.cmake` (system DbgHelp for the diagnostic executable only).
- Tests: `tests/network_tests.cpp`,
  `server/NovaRemote.Signaling.Tests/AuthorizationTests.cs`,
  `server/NovaRemote.Signaling.Tests/LiveSignalingTests.cs`.
- Tools: `scripts/network-smoke.ps1`, `scripts/network-reliability.ps1`,
  `scripts/network-security-smoke.ps1`; new `scripts/resource-isolation.ps1`,
  `scripts/benchmark-network.ps1`, `scripts/profile-network.py`.
- Documentation: `AGENTS.md`, `ARCHITECTURE.md`, `NETWORK_WINDOWS.md`,
  `PERFORMANCE.md`, `PLANS.md`, `README.md`, `SECURITY.md`,
  `STABILIZATION_WINDOWS.md`, `artifacts/stabilization-report.md`.

## Recommendation

**Ready for controlled, explicitly approved view-only two-computer LAN engineering
tests**, with the limits above and a correctly trusted signaling certificate
covering its actual LAN hostname/IP. The localhost-only certificate provisioner
is not an excuse to disable hostname/chain checks on a LAN. Those physical tests
are still **UNVERIFIED**; this is permission to qualify the existing Phase 2A
pipeline, not to start Phase 3 or declare commercial readiness.

Stop changing the software media core for now. The next highest-value step is
to profile host and viewer on separate computers, ideally with a supported modern
driver/encoder, and repeat ownership traces on a maintained Windows image with
WPR/debug tools permitted. Check the WinHTTP/WebIO Event pattern there before
inventing cleanup of internal OS objects. Then qualify an actual hardware encoder
path and measure whether eliminating readback removes the dominant observed cost.
Stable 1080p/30 FPS, the separate Event/heap-retention questions, longer soak tests,
real Internet/TURN behavior and hardware/visible-display measurements remain open.
