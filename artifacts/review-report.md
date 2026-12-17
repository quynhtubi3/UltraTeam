# Phase 1 review — 2026-10-27 (Asia/Bangkok)

Historical review before the subsequent Video Engine extension. GPU cursor/rotation, profiles and continuous telemetry are now implemented; current results and remaining gates are in [video-engine-report.md](video-engine-report.md).

**Status: implemented fixes pass the available tests; Phase 1 as a whole is not verified. No Phase 2 code was added.** Hardware encoding, cursor composition, rotated outputs and several hardware/lifecycle acceptance cases remain open. No network, visible-display latency or commercial-readiness claim is made.

## Actual errors found and corrected

| Finding | Evidence | Fix / validation |
|---|---|---|
| GPU NV12 samples advertised zero current bytes | New real-desktop GPU test printed `NV12 surface sample length=0 CPU sample length=6144 expected=6144` and failed | Set DXGI buffer current length using IMF2DBuffer contiguous length. The resource test now passes, including timestamp and retained-surface ownership. Actual hardware encoder processing is still untested. |
| CPU decoder fallback crashed inside the installed Intel driver | Explicit CPU-output runs reached NV12 UpdateSubresource and never completed normally. Windows Application event 1000 identifies `igd10umd64.dll` 9.17.10.4459, access violation `0xc0000005`, offset `0x2a61`. Crash-report dialogs kept failed instances around. | Removed NV12 UpdateSubresource; copy CPU rows into mapped write-staging NV12, honoring both pitches, then CopyResource to the default surface. Real 1080p and padded-size CPU decoding/content tests now pass. Original crash event evidence is in `review/legacy-upload-crashes.log`; timeout evidence is in `review/cpu-upload-hang-before.log`. Only NovaRemote crash dialogs were closed; no reboot/GPU reset was needed, and their failed processes exited. |
| Async NeedInput events collapsed into one boolean | Code review: two events followed by one ProcessInput lost the remaining credit | Count individual credits, consume only after successful input, detect underflow/overflow and reset on encoder retry. Component regression checks pass. Real async hardware MFT execution remains blocked. |
| Encoder retry could retain another MFT's stream IDs | GetStreamIDs returning E_NOTIMPL did not clear IDs from the previous candidate | Reset IDs to zero before every query. Hardware retry interoperability still needs hardware tests. |
| Output allocation ignored CAN_PROVIDE_SAMPLES; NO_SAMPLE output could be consumed as video | Code review against the MF allocation/output contract | Prefer MFT allocation when supported, preserve DXGI output, reject invalid sample/status combinations and return no frame for event-only output. Decision checks and real decoder paths pass. |
| Closing could hide unrelated failures; canceled frames could erase completed-run summaries | Catch-all checked the stop flag and suppressed any error; cancellation unwound past summary generation | Distinct Cancelled exception, genuine media errors preserved, GetMessage errors checked. Mid-frame cancellation retains completed-frame CSV/summary without claiming a phase pass. |
| Low-FPS pacing could delay cancellation by nearly one second | sleep_until waited for the complete capture period | Poll cancellation in ≤10 ms pacing chunks outside OS/driver calls; real 1 FPS close test passes. |
| Preview stretched on resize and counted minimized/occluded work as presented | Fixed-size swap chain, unchecked DXGI success status | ResizeBuffers on media worker, aspect-preserving letterbox/pillarbox, skip minimized/occluded presentations and count them separately. Real resize/minimize/restore test passes; 20 decoded frames were excluded while minimized. |
| CPU upload assumed tightly packed rows and cached resource size | Flat buffer ignored MF_MT_DEFAULT_STRIDE; cached textures were not rebuilt for changed coded dimensions | Honor declared/default CPU stride and current coded dimensions, bound flat buffer footprint, resize staging/readback/upload resources, release maps/locks on exceptions. 854×482 content decoded into a real 864×496 surface and passed PSNR validation. |
| Percentile inputs could index outside the vector | p=0/NaN and non-finite observations were unchecked | Bounds/finiteness validation and regression checks. Missing observations still remain NaN. |
| Telemetry could silently fail to write or report missing counters as zero | CSV flush/process-counter return values were unchecked | Check CPU/GPU CSV writes/flushes and process queries; reject inverted GPU timestamps. GPU intervals remain explicitly unverified as complete video-engine execution durations. |
| Test runner confused expected native stderr with PowerShell errors and lost timeout diagnostics | Initial script emitted NativeCommandError formatting; timeout threw before saving output | Direct process execution, concurrent stdout/stderr draining, explicit exit-code/timeout checks, raw logs, bounded termination wait, CSV count/timestamp/finite-value validation. |

API contract references: [MF ProcessOutput allocation and NO_SAMPLE](https://learn.microsoft.com/en-us/windows/win32/api/mftransform/nf-mftransform-imftransform-processoutput), [MF DXGI buffers](https://learn.microsoft.com/en-us/windows/win32/api/mfapi/nf-mfapi-mfcreatedxgisurfacebuffer).

## Build results

- Optimized MSVC x64 build: **passed**, zero compiler warnings. `scripts/build.ps1 -Test`, MSVC tools 14.29.30133 / compiler 19.29.30159, Windows SDK 10.0.19041.0.
- CMake 3.31.6 + Visual Studio 2019 x64 Release: **passed**, followed by **2/2 CTest tests passed**. CMake was installed only under `.tools/cmake`; no global installation was required. Both build routes use the static MSVC runtime.
- Current direct-build executable: `build/native/NovaRemote.MediaProbe.exe`. SHA256 `A211067A626C988D2140E2AF87FDE57578FD93A496617CA4EC1893BF514CE6F5`.
- Current CMake executable: `build/cmake/bin/Release/NovaRemote.MediaProbe.exe`. SHA256 `B9C47880EE26952535573E4D18CEABCBA7243A617C2B443B9DA446F82DFD812E`.
- Old root `build/*.exe` and `build/cmake/Release/*.exe` binaries are obsolete. Clean output directories were used while failed old-driver instances held their previous images open. Those crash dialogs/processes were subsequently cleaned up.

Commands executed for the final source build:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Test
.\.tools\cmake\cmake\data\bin\cmake.exe -S . -B build/cmake -G "Visual Studio 16 2019" -A x64 -DCMAKE_RUNTIME_OUTPUT_DIRECTORY=bin
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/cmake --config Release
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/cmake -C Release --output-on-failure
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke.ps1 -Benchmark
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/cancellation-smoke.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/stability-smoke.ps1 -Seconds 60
```

## Executed tests

| Test | Actual result |
|---|---|
| Native contracts | 30 checks, zero failures: configuration, percentiles, QPC, UTF-8, async credits, MFT allocation/status decisions, aspect rectangles, fallback authorization and cancellation separation |
| CTest native_contracts | Passed |
| CTest native_gpu_resources | Passed: real captured desktop converted to NV12, both sample lengths 6144, timestamp preserved, sample owns GPU texture after caller releases it |
| Capture probe | Passed on real 1920×1080 monitor; explicitly only capture/conversion submission, not full codec acceptance |
| CLI rejections | Odd width, unknown option, missing numeric value and CPU decoder without permission: expected exit 2, passed |
| Strict hardware policy | Zero hardware encoder MFTs found; expected rejection passed. Hardware encode itself is blocked, not passed. |
| Real 1080p H.264 / DXGI decoder output | Passed: 83 frames in content-check run, first-frame RGB PSNR 42.8125 dB |
| Real 1080p H.264 / CPU decoder output | Passed: 85 frames, zero DXGI decoder outputs, first-frame RGB PSNR 43.3533 dB |
| Padded CPU decoding | Passed: encoded 854×482, coded surface 864×496, 89 frames, first-frame RGB PSNR 42.1437 dB. Actual decoded BMP inspected; original desktop content was preserved. |
| Resize/minimize/restore + close | Passed: swap chain resized to 624×441 client area; 20 decoded frames not counted as presented while minimized; close-to-exit 323.0035 ms |
| 1 FPS cancellation | Passed: visible real-frame preview, close-to-exit 229.0979 ms, below the 750 ms regression limit |
| 60-second stability smoke | Passed: 1,781 presented frames, 29.663 FPS, Present-return p95 51.557 ms, 118 memory samples |
| CPU path after old crash-dialog cleanup | Passed again: 49 frames, PSNR 44.1657 dB, zero DXGI decoder outputs; confirms replacement works without relying on stale test instances |

PSNR compares the actual decoded image with the same frame after GPU NV12 conversion. It does not validate absolute color fidelity to the original RGB image, cursor completeness, scanout or every frame's pixels. Only the opt-in content runs perform expensive image readbacks; they are excluded from baseline latency trials. Canceled lifecycle tests intentionally do not count as full-duration acceptance runs.

## Actual performance, reviewed build

Same Windows 10 / i7-2600 / Intel HD driver environment as PERFORMANCE.md. Ordinary interactive desktop, 1920×1080, 30 FPS target, 8 Mb/s target, explicitly permitted software H.264 encoder, DXGI decoder surfaces. Three consecutive 10-second trials; uncontrolled desktop activity, diagnostic preview and old failure dialogs were present during parts of these exploratory runs. These are not standardized workload comparisons, and no before/after performance improvement is claimed.

| Trial | Frames | Actual FPS | Desktop update → Present return p50 / p95 ms | Actual Mb/s |
|---|---:|---:|---:|---:|
| 1 | 296 | 29.563 | 20.461 / 32.796 | 1.260 |
| 2 | 296 | 29.563 | 26.884 / 40.560 | 1.374 |
| 3 | 293 | 29.265 | 24.936 / 47.051 | 1.388 |

Pooled 885 successful presentations: nearest-rank p50 **23.6866 ms**, p95 **42.4735 ms** for desktop-update QPC through Present return. This is not capture-to-visible-display latency. CPU percent per trial: 10.007%, 12.075%, 11.315% of the machine.

Largest measured stage remains software encoder input preparation (GPU completion/readback + CPU copy): p50 **10.4955 ms**, p95 **14.5401 ms**. Encode output availability p95 **8.9940 ms**, decode output availability p95 **0.8715 ms**, render/Present CPU duration p95 **0.5599 ms**. Full GPU processing duration/utilization remains unverified; legacy timestamp intervals around 0.001 ms are not accepted as proof of complete video-engine execution time.

60-second smoke: after the first 10 seconds, private bytes ranged **240,816,128–251,338,752**; first post-warmup observation **243,953,664**, final observation **244,002,816**. This is short-run evidence, not a leak-free or long-duration claim. Raw memory samples are in `review/stability-memory.csv`.

## Tests not executed / features not verified

| Test or requirement | Why it is not verified |
|---|---|
| Real hardware H.264 encode, async hardware-event ordering, retry across real hardware MFTs | This driver enumerates zero hardware NV12→H.264 encoder MFTs. Resource and credit component tests do not substitute for real hardware execution. |
| Intel modern hardware / NVIDIA / AMD matrix | Only one legacy Intel HD GPU is available; no modern Intel, NVIDIA or AMD test devices are attached. |
| Verified silicon H.264 decode and full GPU stage duration/utilization | DXGI output and device-manager acceptance were measured, but no validated video-engine trace/instrumentation was captured. Not claimed as passed. |
| Rotated output and independently composed cursor | Rotation is still explicitly rejected. Pointer metadata is collected but not composited; pointer-only frames are skipped. These are incomplete features, not successful tests. |
| High-DPI/multi-monitor, physical display resolution/topology changes, real device loss/recovery | No dedicated controlled display/GPU-loss fixture or additional monitor was available. The live workstation's display/driver was not reset or reconfigured; recovery code remains untested on actual loss. Window resizing is tested separately and does not substitute for these cases. |
| Windows 11 compatibility | The available host is Windows 10 19045. |
| Secure/protected desktop transitions | Not exercised in a dedicated interactive/manual fixture. No bypass was attempted. |
| Standardized static desktop, window dragging, scrolling, 1080p video, 60 FPS and extended-duration matrix | No controlled workload suite exists yet. Short exploratory desktop runs and a 60-second smoke are not substitutes. |
| Capture-to-visible-display latency | No external optical/high-speed-camera fixture or validated scanout timing instrumentation is available. Present return is a different endpoint. |
| xUnit / managed .NET 10 build | There are no managed components or xUnit projects in Phase 1; .NET 10 SDK is also absent. No managed test was fabricated or marked passed. |
| WebRTC, LAN/Internet, ICE/TURN, input/authorization/security integration | These components belong to later phases and do not exist yet. No next-phase implementation or acceptance test was started. |

Other incomplete Phase 1 items: full diagnostics overlay, adaptive/fallback capability coverage beyond the available driver, tracked-sample surface pooling if measurements justify it, and overlap of capture/encode work. The current one-frame policy remains deliberately bounded and can reject hardware MFTs requiring additional inflight frames.

## Source files changed

- Native: `common.h`, `capture.h`, `codec.h/.cpp`, `graphics.h/.cpp`, `gpu_timer.h`, `main.cpp`, `pipeline.cpp`.
- Tests: expanded `tests/native_tests.cpp`; added `tests/gpu_tests.cpp`.
- Build/test tooling: `CMakeLists.txt`, `.gitignore`, `scripts/build.ps1`, `smoke.ps1`, `cancellation-smoke.ps1`; added `test-support.ps1`, `stability-smoke.ps1`.
- Documentation: `README.md`, `ARCHITECTURE.md`, `PERFORMANCE.md`, `PLANS.md`, `SECURITY.md`, archival checkpoint link and this report. AGENTS.md was read and followed.

Highest-priority gate remains a strict, real hardware-encoder run on supported Windows hardware, followed by cursor/rotation and actual display/device-loss acceptance work. Do not advance to Phase 2 on the basis of software loopback or these short benchmark numbers.
