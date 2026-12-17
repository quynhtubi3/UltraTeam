# Phase 2A stabilization diagnostics

Keep `phase2a-verified-74e5985` as the recovery source. Preserve its executable
separately before rebuilding if running the paired binary benchmark. Never label
a rebuilt current executable as the old baseline.

Run from an unlocked interactive Windows x64 desktop. Close unrelated applications
and run builds, component probes and benchmarks **sequentially**. The local smoke
harness provisions a private CA, validates its chain/hostname and the leaf pin,
registers device credentials only after verification, then exercises the visible
host approval button. It requires free localhost port 8443. No OS trust-store change
is needed. Component isolation chooses another local port.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/resource-isolation.ps1 -Cycles 15
.\build\network\bin\Release\3TView.ResourceProbe.exe encoder 50 artifacts/network/stabilization/encoder-50.csv
.\build\network\bin\Release\3TView.ResourceProbe.exe encoder-shared 50 artifacts/network/stabilization/encoder-shared-50.csv
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 40 -ReconnectCuts 5 -ResourceDiagnostics -Workload WindowDrag -OutputDirectory artifacts/network/stabilization/lifecycle
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-reliability.ps1 -SkipBaseline -OutputDirectory artifacts/network/stabilization/regression
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1 -OutputDirectory artifacts/network/stabilization/security
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -StabilitySeconds 120 -ProfileSeconds 3 -OutputDirectory artifacts/engine/stabilization
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/benchmark-network.ps1 -Seconds 30 -IncludeBaseline
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 180 -Width 1920 -Height 1080 -Profile balanced -Workload WindowDrag -ResourceDiagnostics -OutputDirectory artifacts/network/stabilization/extended
```

The optional paired baseline needs `.tools/checkpoints/74e5985.exe` (or
`-BaselineBinary <path>`). That binary supports low-latency only; its paired current
comparison explicitly uses the same profile, 30-FPS target and 6-Mbit target.
It is not a historical Balanced/High Quality measurement. The nine current matrix
runs cover 720p Balanced, 1080p Balanced, 1080p High Quality against static desktop,
local window movement and a local document-scrolling window. All pixels still
come from DXGI. The scrolling fixture is not a video source or remote input.
The existing receiver currently requests a 6-Mbit ceiling in all profiles; record
the effective encoder target, not just the requested profile name.

`-ResourceDiagnostics` adds snapshots before setup, after component creation,
during streaming and after full cleanup. The CSVs include handle types, handle
value observations, GDI/USER, private bytes, working set and tracked WinHTTP API
ownership. NT snapshots/tracing use **undocumented, optional diagnostic interfaces**
against the current process only. Handle values can be reused; observations are
not object identity or COM reference counts. Observed handles are never closed.
`ThreeTView.ResourceProbe` activates no capture or generated media. The
`encoder-shared` mode compares repeated codec construction with one owned COM/MF
runtime and records counts again after its final shutdown. Signaling mode
uses real TLS registration, traces final Event creation stacks using local symbols,
then records 3-second and 30-second idle snapshots. Raw module offsets are valid
only for the recorded OS DLL version; nearest exported names are not full private
function symbols. No automatic symbol-server downloads occur.

`-GpuTimings` is a separate diagnostic pass. It uses bounded D3D timestamp/disjoint
query rings. On the tested legacy Intel driver this measurably perturbs throughput;
do not enable it for FPS acceptance or compare it against a query-free baseline.
Missing GPU counters/timestamps remain unavailable. These query intervals neither
prove complete video-engine execution coverage nor hardware H.264 acceleration.

```powershell
python scripts/profile-network.py artifacts/network/stabilization/extended
```

Python 3 uses only its standard library. The generated `profile-summary.json`
contains count, mean, linearly interpolated p50/p95/p99, minimum and maximum of
finite samples. It excludes the first zero capture interval and reports the first
connected-to-Present gap separately from steady-state gaps. Historical summaries
may use a different percentile convention; raw samples are retained for comparison.

Timing definitions:

| Field | Measured scope |
| --- | --- |
| `capture_ms` | DXGI acquisition CPU elapsed, including any wait |
| `cursor_submit_ms` | Cursor compositor CPU submission |
| `color_submit_ms` | VideoProcessorBlt CPU submission |
| `readback_submit_ms` | CopyResource CPU submission |
| `map_wait_ms` | Blocking Map, including pending GPU work and scheduling; not isolated bus transfer |
| `buffer_allocation_ms` | MF memory-buffer allocation and Lock |
| `nv12_copy_ms` | Pitched Y/UV row copies into the encoder buffer |
| `encode_ms` | MF input submission through output sample/Annex-B normalization, including polling |
| `packetization_ms` | sendFrame entry to handler immediately after library H.264 packetization |
| `encrypted_dispatch_ms` | Sum of library send-callback wall durations; includes synchronous downstream work, not wire latency |
| `send_frame_ms` | Entire synchronous sendFrame call; overlaps the preceding transport metrics |
| `decode_ms` | MF decode CPU elapsed through output sample |
| `render_ms` | Direct3D submission through Present return |
| `collection_ms` | Thread census duration on its owned collector thread |

GPU command intervals and CPU submission/wait intervals overlap and must not be
summed. No measured wire one-way transit or capture-to-visible-display latency is
implied. Cross-peer capture-to-Present-return estimates retain their clock uncertainty.

The final findings, actual executed commands, failures and unverified gates belong
in [the stabilization report](artifacts/stabilization-report.md). Manual authorized
host/viewer and LAN setup remain in [NETWORK_WINDOWS.md](NETWORK_WINDOWS.md).
