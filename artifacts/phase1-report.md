# Phase 1 checkpoint — 2026-10-27

Historical checkpoint before the subsequent review. See [review-report.md](review-report.md) for fixes, current executable paths, expanded test results and the still-open Phase 1 gate.

Status: real local media loopback implemented and executed; **hardware-encode milestone remains incomplete on this machine**. Networking and remote control have not started.

Implemented functionality: real DXGI capture; dirty/move/cursor metadata acquisition; GPU NV12 conversion; actual H.264 encoder and decoder; Direct3D decoded preview; explicit software fallback; one-frame pipeline; CPU/GPU-query/process telemetry; CSV output; content PSNR/BMP validation; bounded device/display-loss rebuild logic; visible indicator and cancellation.

Source files created:

- `native/common.h`, `capture.h/.cpp`, `graphics.h/.cpp`, `codec.h/.cpp`, `pipeline.h/.cpp`, `gpu_timer.h`, `main.cpp`.
- `tests/native_tests.cpp`.
- `scripts/build.ps1`, `smoke.ps1`, `cancellation-smoke.ps1`.
- `CMakeLists.txt`, `.gitignore`.
- `AGENTS.md`, `PLANS.md`, `ARCHITECTURE.md`, `PERFORMANCE.md`, `SECURITY.md`, `README.md`, and this report.

Build: optimized x64 native MSVC build succeeded without compiler warnings. Actual compiler MSVC 14.29.30133; Windows SDK 10.0.19041.0. The optional CMake route was not executed because CMake is absent. No managed build exists in Phase 1; .NET 10 SDK is absent.

Executed tests: 12 native contract checks passed; real capture/GPU conversion probe passed; H.264 loopback/content check passed with 43.7869 dB same-frame RGB PSNR; decoded desktop BMP inspected; invalid-width rejection passed; missing-hardware strict-mode rejection passed; visible-preview/WM_CLOSE cancellation passed, exit 0, observed 246.7607 ms. The expected negative-test stderr appears as PowerShell ErrorRecords in its logs; smoke suite exit status was 0.

Measured benchmark: three ten-second 1920×1080/30-target local trials, software encoder, Microsoft decoder producing DXGI surfaces. 885 total presented frames. Actual FPS 29.087–29.602. Per-run desktop-update-to-Present-return p95 38.566–53.773 ms; pooled p50 29.8289 ms / p95 45.3175 ms. These measurements end before confirmed visible display scanout. Raw artifacts: `baseline-{1,2,3}.csv`, matching `.log` and `.gpu.csv`; exact conditions and stage definitions in PERFORMANCE.md.

Measured bottleneck: encoder input preparation, including GPU readback/copy, p50 11.3192 / p95 15.1299 ms. Encode output availability p95 9.1948 ms. GPU timestamp interval coverage of video-engine completion is unverified; no valid full GPU processing-duration or utilization claim is made.

Remaining issues: no hardware H.264 encoder MFT exposed by this Intel HD driver; actual silicon decode not independently verified; keyframe interval setting rejected by software encoder; cursor composition, rotation, true resize handling, hardware recovery tests, long-duration stability, standardized workload tests and external visible-display latency measurement pending. Capture/encode/decode share a media worker with no pipeline overlap. GPU surface allocation per frame deliberately prioritizes safe MFT ownership over speculative pooling. No WebRTC, signaling, remote input, product WPF UI, packaging or commercial security claim.

Next highest priority: run strict hardware mode on a supported Intel/NVIDIA/AMD Windows machine, verify active encoder and decoder execution with real outputs/engine traces, and then address cursor/lifecycle acceptance before advancing to network media.
