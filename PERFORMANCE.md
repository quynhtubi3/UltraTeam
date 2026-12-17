# Performance evidence

Latest stabilization measurements and ownership findings are in
[artifacts/stabilization-report.md](artifacts/stabilization-report.md), with
[reproduction commands and precise timing scopes](STABILIZATION_WINDOWS.md).
Historical sections below retain their original measured scope. The current
software path is still limited by synchronous GPU completion/readback and MF
encoding outliers. Stable 1080p/30 FPS, hardware codec execution and actual visible
display latency remain unverified. GPU-query passes on the legacy driver perturb
throughput and must be kept separate from normal FPS baselines.

Current reliability profiling and before/after evidence: [reliability report](artifacts/reliability-report.md). The original ~21.6 FPS network result was reproduced with instrumentation: ~47 ms capture intervals despite ~12.7 ms processing, ~15.3 ms polling sleeps and ~14.6 ms per-frame lateness. Network-only absolute deadlines/high-resolution waits address this measured bottleneck. All numbers below remain historical; current benchmarks are separate, and no 30/60 FPS or Internet/visible-display target is inferred from them.

## Phase 2A local network evidence

The completed local two-process desktop-video slice and current benchmark values are in [artifacts/phase2a-report.md](artifacts/phase2a-report.md). Reproduce with [NETWORK_WINDOWS.md](NETWORK_WINDOWS.md). Native Release builds, Phase 1 regressions, libSRTP tests, managed contracts/live TLS authorization tests and actual host-approved WebRTC desktop runs execute on this Windows machine. The .NET 10.0.403 SDK is now local under `.tools/dotnet10`; historical Phase 1 environment notes below predate that installation.

This network test uses the actual Microsoft software H.264 encoder, 1280x720/30 targets and direct host ICE candidates on one computer. Hardware encode remains unavailable, silicon decode and process GPU utilization remain unverified. Estimated capture-to-Present-return includes synchronization uncertainty and is not capture-to-visible delay. Diagnostic RTT includes application scheduling. Receive-side deterministic packet discard is simulated impairment, not physical network loss. Queue/memory observations over 60 seconds do not prove long-duration leak freedom or Internet performance.

Preserved Phase 1 measurements follow; none are being relabeled as network benchmarks.

## Current status — 2026-10-27 (Asia/Bangkok)

Latest extension: [Video Engine report](artifacts/video-engine-report.md) and [Windows instructions](VIDEO_ENGINE_WINDOWS.md). GPU cursor/rotation, profile selection, continuous resource/handle telemetry and a 120-second run are now implemented/executed. New raw artifacts are in `artifacts/engine`; original checkpoint/review data below remains historical. The 10-second Low Latency profile benchmark is 44.189 FPS at 720p on this software-encoder machine, not an achieved 60 FPS claim. Missing process GPU counters remain n/a.

Review update: actual errors were reproduced and corrected after the initial checkpoint. Current results, build commands, test exclusions and remaining Phase 1 requirements are in [the review report](artifacts/review-report.md). Review artifacts are under `artifacts/review/`; the original measurements below are preserved as historical evidence, not substituted for tests of the reviewed build. The current software decoder upload uses mapped staging/copy, the preview resizes with letterboxing, and canceled runs retain completed-frame telemetry. CMake/CTest were provisioned locally and executed during review.

The real local desktop → GPU NV12 → H.264 → decoded DXGI surface → Direct3D Present path executes on this machine. Hardware encoding is **blocked**: Media Foundation enumerates zero NV12-input H.264 hardware encoders. The software encoder is enabled only with `--allow-software`; it is never reported as hardware. The decoder accepts the D3D11 manager and produces DXGI surfaces during actual runs, but silicon decode execution is not independently verified by an engine trace.

Environment: Windows 10 Pro Education 10.0.19045, Intel Core i7-2600 (4 cores/8 logical processors), about 16 GiB RAM, Intel HD Graphics vendor 0x8086, driver 9.17.10.4459, D3D feature level 10.1. Primary monitor 1920×1080. Build: MSVC 14.29.30133 x64 from VS 2019, Windows SDK 10.0.19041.0. VS 2022 and .NET SDK 9.0.203 are also installed; .NET 10 runtime 10.0.2 is installed but the .NET 10 SDK is absent. CMake was absent at the initial checkpoint; version 3.31.6 was subsequently installed only under `.tools/cmake` and its build and CTest route were exercised.

## Reproduction and artifacts

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke.ps1 -Benchmark
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/cancellation-smoke.ps1
```

`artifacts/baseline-1.csv` through `baseline-3.csv` retain individual frame records; corresponding `.log` files record actual codecs, settings and summaries. `.gpu.csv` files contain raw GPU timestamp intervals. The content run writes `content.csv`, `content.log` and `content.decoded.bmp`. The BMP is a readback of the actual decoded render target, never a replacement video source. Re-running scripts replaces like-named artifacts. Benchmark artifacts are excluded from source control because decoded desktop images can contain private content.

Workload: three consecutive ten-second runs on an ordinary interactive 1080p desktop with the editor/diagnostic preview, 30 FPS target, 8 Mb/s target. Background activity is uncontrolled. These are exploratory local measurements, not standardized static/motion scenarios or LAN/Internet acceptance tests. No forced constant frame duplication for static content is used. No-update acquisitions and coalesced desktop updates are recorded separately from skipped capture slots. One expensive first-frame content check runs separately from baseline trials.

Initial checkpoint build, three ten-second trials (software H.264 encoding, every decoded frame a DXGI surface):

| Trial | Presented frames | Actual FPS | Desktop-update → Present-return p50 / p95 (ms) | Actual Mb/s | CPU % of machine |
|---|---:|---:|---:|---:|---:|
| 1 | 296 | 29.587 | 29.973 / 38.566 | 1.123 | 11.206 |
| 2 | 297 | 29.602 | 29.236 / 38.566 | 1.166 | 13.704 |
| 3 | 292 | 29.087 | 29.600 / 53.773 | 1.217 | 13.288 |

Across all 885 measured frames, nearest-rank p50 / p95 in milliseconds:

| Stage | p50 | p95 |
|---|---:|---:|
| Acquire wait | 0.0507 | 7.6049 |
| Conversion/metadata/allocation CPU submission | 1.0992 | 2.3103 |
| Prepare encoder input, including GPU readback | 11.3192 | 15.1299 |
| Encoded output availability | 5.2490 | 9.1948 |
| Decoded output availability | 0.5915 | 0.9202 |
| Render/Present return | 0.4475 | 0.5988 |
| Desktop update → Present return | 29.8289 | 45.3175 |

The largest measured stage is preparing the software encoder input, which includes GPU completion/readback and CPU copy. This is stronger evidence for first validating a working hardware surface-input encoder than for attempting speculative renderer changes. Individual run p95 values must not be averaged into a pooled p95. Private bytes stayed about 244 MB at run end; this is not a duration/leak test. Final content validation: 43.7869 dB PSNR and reference standard deviation 18.276. Local close-to-process-exit test observed 246.7607 ms on this run.

## Measurement definitions

- `acquire_wait_ms`: CPU elapsed time inside DXGI acquisition, including waiting for an update; not GPU capture engine time.
- `gpu_convert_submit_ms`: CPU time from acquisition return through metadata work, surface allocation and video-processor submission; not GPU execution time.
- `prepare_input_ms`: sample preparation; includes GPU readback/map/copy for CPU encoders.
- `encode_output_ms`: input submission through first encoded sample availability, including asynchronous polling and codec/device waits. It is not isolated silicon encode time.
- `decode_output_ms`: encoded output availability through decoded sample availability, including submission/wait overhead.
- `render_present_ms`: CPU elapsed time for decoded-surface processing, render submission and Present return. Does not establish scanout completion.
- `desktop_to_present_return_ms`: DXGI desktop-update QPC timestamp through local Present return, same QPC clock. No cross-machine clock skew. This is **not capture-to-photon or capture-to-visible-display latency**.
- GPU timestamps: fixed eight-slot disjoint/timestamp queries bracket video-processor command submission; nonblocking polling avoids queue stalls. The legacy driver reports about 0.001 ms. Coverage of video-engine completion is unverified, so these intervals must not be treated as validated full GPU conversion durations or evidence of a negligible GPU cost.
- FPS: decoded/presented samples divided by steady-clock run time, excluding device/codec setup. Bitrate: actual H.264 bytes × 8 / elapsed seconds, excluding network overhead. An 8 Mb/s configuration is a target, not a guarantee of exactly 8 Mb/s output.
- CPU: process kernel+user time divided by wall time and active logical processors. Memory: end-of-run private bytes and working set. These snapshots do not establish leak freedom.
- Percentiles: nearest rank of actual successful frame observations; missing observations remain NaN. CSV retains QPC anchors and monotonic source sample timestamps; unexpected codec timestamp reordering fails the run.

## Executed validation

- Direct MSVC x64 optimized build succeeded; native contract runner: 12 checks, zero failures.
- Real DXGI monitor capture and actual GPU NV12 blit submission succeeded.
- Explicit software encoder → actual H.264 samples → Microsoft decoder → DXGI buffers → Direct3D presentation succeeded repeatedly.
- Content check: nonblank same-frame RGB reference, PSNR above 43 dB; the actual decoded BMP was visually inspected and contains readable desktop content. Comparison is after the NV12 color conversion, so it does not independently validate RGB→YUV color fidelity or display scanout.
- Invalid odd NV12 width rejected with exit 2. Hardware-required mode rejected absent hardware encoder with exit 2. That negative test passed; the hardware-encode test remains blocked.
- Hidden-launcher visibility and local WM_CLOSE cancellation check passed; resources were released and the process exited 0. Observed cancellation is recorded in `artifacts/cancellation-result.log`, not guaranteed for a stuck third-party driver call.
- Software encoder rejected the keyframe interval CodecAPI setting with E_NOTIMPL (0x80004001); other logged low-latency/CBR/zero-B-frame requests succeeded. No network/keyframe recovery guarantee is claimed.

## Remaining measurements and known limits

No measured network transport, RTT, jitter, loss, connection time, bandwidth adaptation, peer rendering or cross-device end-to-end delay exists. No GPU utilization/engine trace or verified GPU processing duration exists. No LAN ≤100 ms or regional Internet ≤200 ms claim is justified. No real-Internet or simulated-impairment tests have been run.

Hardware matrix Intel/NVIDIA/AMD, true hardware decode verification, standardized static desktop, window dragging, document scrolling, 1080p video, high DPI, multi-monitor/physical rotation, hotplug/resolution changes, device removal, secure desktop transitions and extended-duration stability remain open. The latest 120-second run is short evidence, not long-duration certification. Separate cursor composition is implemented and actual DXGI color/mono cursor pixels were tested. The current scalar diagnostics title includes FPS/CPU/GPU/RAM/p95; it is not a full product overlay. No 60 FPS result is claimed.

The strict one-frame codec policy can time out hardware MFTs requiring more inflight buffers; compatibility must be measured on suitable devices. Input surfaces are allocated per captured frame to preserve safe asynchronous sample ownership. A tracked-sample pool needs measurement before introduction. Software encoding requires a GPU readback and CPU copy; per-stage CPU timings and a GPU trace should determine optimization order. Resolution/device-loss recovery exists in code but has no actual hardware smoke evidence yet.

## Acceptance gates

Before Phase 2: exercise a real supported hardware encoder, verify pixel content and codec/device lifetimes, validate recovery and cursor handling, and record repeatable workloads. For LAN/Internet acceptance later: define hardware/drivers, resolution/FPS/profile, workload, network path and impairment conditions, warmup, sample count, loss/drop policy and confidence/uncertainty. Preserve real Internet results separately from artificial RTT/jitter/loss.

Cross-device timing requires a measured clock offset and drift model with uncertainty (or a single optical/physical reference). RTT/2 alone is not one-way latency under asymmetric paths. Capture-to-visible-display acceptance should use an external high-speed camera/optical method or a validated presentation trace with its remaining scanout uncertainty documented. Metrics with incompatible endpoints must never be compared as if identical.
