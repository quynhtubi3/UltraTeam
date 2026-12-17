# Phase 2A reliability and performance — 2026-10-27

## Result

The existing real DXGI → MF H.264 → libdatachannel DTLS-SRTP → MF decode → Direct3D pipeline is preserved and working. Bounded NACK repair, approved-session reconnection, measured pacing changes and reproducible impairment tools are implemented and exercised on this Windows computer. No remote input, advanced UI, fake video or substitute transport was added.

**720p improved from the verified 21.62 FPS to 28.94 FPS. The final 1080p run achieved 27.94 FPS. Stable 1080p/30 is NOT established.** Controlled isolated losses through 5% recovered without a presentation gap over 250 ms in the final runs. Three-packet bursts still produced a recoverable startup decode error and roughly 0.42–0.47 second gaps. Physical computers/Internet/relay and hardware encoding remain unverified.

Checkpoint `dfff8bd` remains intact. A copy of its executable was retained under ignored `.tools/checkpoints/dfff8bd.exe`. The original capture, compositor, graphics, Codec and Phase 1 pipeline sources were not rewritten.

## Diagnosed faults and changes

1. **No receiver NACK feedback.** The sender had a library NACK responder, but the receiver only invalidated dependencies and requested IDR. `RtpRepair` now holds at most 512 packets / 2 MiB, uses public library RTP metadata and RTCP NACK serialization, and releases packets in sequence to the existing library H.264 reassembler. A 100 ms no-progress deadline invalidates damaged dependencies and requests IDR instead of waiting indefinitely. Sequence wrap, duplicate/late packets, missing frame boundaries and cache eviction have contracts. The sender uses the actual library responder with 2048 cached packets; original and retransmitted RTP pass the same authorization/impairment gate.
2. **The old synthetic loss hook could not validate NACK.** It discarded packets after SRTP authentication had recorded their sequence numbers. A retransmission of an already authenticated packet may correctly be rejected as a replay. The new hook discards/delays RTP before SRTP, including retransmissions; encryption and replay protection stay enabled. RTCP and diagnostics are not impaired. This is a synthetic forward-media test, not bidirectional Internet emulation. Old “8 frames under 1% loss” and new results therefore are not a controlled wire-loss A/B comparison.
3. **Pacing drift, not an assumed WebRTC bottleneck.** Instrumentation reproduced about 47 ms capture intervals despite only about 12.5 ms capture/processing/encode work. `sleep_for(1 ms)` actually took about 15.3 ms; resetting each next deadline to the late wake time accumulated about 14 ms into every frame period. The network wrapper now advances absolute deadlines and uses a scoped high-resolution Windows waitable timer, with a normal-timer fallback. No global timer-resolution change or Phase 1 rewrite was made.
4. **Reconnection required fresh processes.** A native state machine now pauses and retires the current peer/media generation, revalidates TLS/device authentication, and requests server-authorized resumption. The server keeps an already approved, unexpired grant for up to 20 seconds, requires both current authenticated participants, rotates its nonce, resets the previous SDP bindings, and authorizes fresh peers/fingerprints. Original permission and expiration are retained. Six retries use 250/500/1000/2000/4000/4000 ms backoff, sharing the original run deadline. Explicit revocation, expired grants and protocol violations cannot resume. Lost server state cannot be reconstructed into authorization.
5. **Shutdown versus transient failure raced.** Under delayed media, the peer-close callback could precede the signaling `ended` event and accidentally initiate an unauthorized resume loop. Media now pauses immediately and gives authoritative signaling 250 ms to report revocation before retrying; send failures during a known peer closure do not become unrelated codec failures. The failing delayed-delivery case was reproduced, fixed and rerun, followed by a complete successful impairment runner.
6. **Leases and retirement.** Server heartbeats bound unobserved signaling loss to three seconds. Client grant lifetimes are conservatively anchored before authorization requests, so signaling delay or differing UTC clocks cannot extend the grant; delayed RTP/NACK responses also check this deadline. Callback retirement and library cleanup finish before another generation is created. Cancellation is latched. Successful/terminal sessions cannot continue into another retry.

SPS/PPS repeat with real IDR frames; actual encoder output is checked after PLI/keyframe requests. Unsupported settings are not invented, dependent frames are not treated as independently decodable, the complete-frame queue remains three, and an actively encoding source with no successful viewer progress for five seconds terminates with a clear recovery error. Static desktops are not falsely classified solely because they have no updates.

## Before and after measurements

Windows 10 x64 10.0.19045, i7-2600/8 logical processors, Intel HD Graphics 9.17.10.4459, D3D feature level 10.1, 1920x1080 display; MSVC 14.29/VS 2019, SDK 10.0.19041, .NET SDK 10.0.403. Software H.264 encoding was explicitly enabled and logged. DXGI decoder output is observed; independent silicon decode execution/GPU utilization is not verified.

Workload: two visible local Windows processes, actual desktop capture, actual local test-window movement requested approximately every 33 ms. The capture also sees the local viewer, creating display feedback and GPU contention that a two-computer setup would not share. Background desktop activity is not controlled. Builds/GPU regressions were excluded from the final `steady-*` runs; initial overlapping exploratory runs are not used as the final baseline. This is an engineering workload, not a standardized hardware benchmark.

| Measurement | Verified checkpoint 720p | Final 720p | Final 1080p |
|---|---:|---:|---:|
| Presented frames | 1298 | 1737 | 1677 |
| Active seconds | 60.027 | 60.0121 | 60.0163 |
| Actual presented FPS | 21.6236 | **28.9442** | **27.9424** |
| Estimated update→Present-return p50 / p95, ms | 36.684 / 60.817 | 26.1905 / 54.220 | 54.5885 / 78.5845 |
| Final clock uncertainty, ms | ±23.16 | ±1.53 | ±12.21 |
| Observed clock uncertainty range, ms | approximately ±15–24 | ±0.70–15.75 | ±0.69–31.46 |
| Presentation-gap p95 / maximum, ms | not recorded | 59.765 / 98.861 | 69.749 / 128.977 |
| Presentation gaps >250 ms | not recorded | 0 | 0 |
| Decoder errors / queue drops / residual RTP loss | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 |
| Mean sampled host / viewer CPU, % of machine | 5.42 / 0.74 | 8.23 / 1.66 | 12.84 / 1.48 |
| Host / viewer private bytes after 10 s | see historical report | 114.1–115.1 / 62.8–64.9 million | 178.7–180.6 / 108.0–111.2 million |
| Host / viewer handles after 10 s | 758–762 / 714–718 | 762–765 / 719–723 | 768–772 / 719–723 |
| Actual DXGI decoder frames | 1298 | 1737 | 1677 |

The higher frame rate has CPU/RAM costs; resource use was not universally reduced. Presentation-gap p95 shows remaining unevenness despite improved average FPS. No 30/60 FPS or capture-to-visible latency target is claimed. Estimated Present-return values include clock uncertainty, source-update age and scheduling; changing uncertainty also affects comparisons. Diagnostic RTT includes reliable-channel and application processing, not pure media-path latency. Capture-to-visible photons and cross-computer clock accuracy were not measured.

The instrumented pre-optimization 12-second run (`before-720`) reproduced 21.45 FPS. Host stages below exclude the encoder primer:

| Host stage | Before 720p mean / p95 ms | Final 720p mean / p95 ms | Final 1080p mean / p95 ms |
|---|---:|---:|---:|
| Capture interval | 47.340 / 48.021 | 34.643 / 36.520 | 35.872 / 44.211 |
| Capture call | 0.078 / 0.118 | 0.300 / 0.300 | 0.280 / 0.097 |
| GPU conversion CPU submission | 0.804 / 1.109 | 0.661 / 0.885 | 0.595 / 0.918 |
| Encoder input preparation/readback | 7.706 / 9.713 | 11.513 / 15.891 | **19.081 / 23.802** |
| Encode output availability | 3.943 / 5.584 | 3.729 / 5.535 | 6.530 / 10.561 |
| Capture-to-encoded-output work | 12.532 / 15.156 | 16.204 / 21.833 | **26.487 / 32.839** |
| Start lateness relative to pacing deadline | 14.007 / 14.688 | 2.425 / 4.841 | 5.011 / 23.686 |

Means can exceed p95 when rare large outliers occur. Different activity/frame cadence changes processing cost; these are actual samples, not proof that conversion became faster/slower in isolation. The original 21.62 FPS bottleneck is supported by measured timer/drift behavior. At 1080p the software-input readback/preparation is the dominant measured stage and p95 work nearly consumes the 33.33 ms frame budget before transport/telemetry overhead. Remaining misses need tracing rather than blaming WebRTC. Thread telemetry observed up to 33/26 host/viewer threads at 720p and 34/26 at 1080p; busiest measured thread reached about 21.6%/12.5% and 27.5%/15.6% of one core respectively. Missing first thread/GPU observations remain NaN/empty.

## Synthetic impairment results

Each loss/burst/delay/blackout case ran 12 seconds at 720p/30 target with actual window movement. Percentages are deterministic forward RTP discard schedules, applied to originals and retransmissions before SRTP. They do not impair RTCP/diagnostics or emulate all network behavior. “Repaired” means a requested sequence gap was filled; delayed originals may fill gaps too. Tail packets can be lost/in flight when a test ends without a subsequent sequence gap. Counts are not a claim that every dispatched packet reached the NIC.

| Case | Presented / actual FPS | Gaps >250 ms / max gap ms | Synthetic drops / retransmissions / repaired gaps | Decode errors / queue drops |
|---|---:|---:|---:|---:|
| 0% | 346 / 28.77 | 0 / 96.41 | 0 / 0 / 0 | 0 / 0 |
| 1% isolated | 353 / 29.36 | 0 / 84.71 | 45 / 45 / 45 | 0 / 0 |
| 3% isolated | 348 / 28.94 | 0 / 115.59 | 137 / 137 / 136 | 0 / 0 |
| 5% isolated | 341 / 28.38 | 0 / 117.67 | 231 / 231 / 229 | 0 / 0 |
| 1%, three-packet bursts | 341 / 28.38 | 1 / 418.37 | 47 / 45 / 45 | 1 / 8 |
| 3%, three-packet bursts | 334 / 27.80 | 1 / 445.29 | 140 / 138 / 138 | 1 / 10 |
| 5%, three-packet bursts | 329 / 27.36 | 1 / 465.11 | 236 / 234 / 233 | 1 / 9 |
| 1% + 20 ms delay, alternating ±10 ms jitter | 344 / 28.61 | 0 / 109.04 | 52 / 824 / 804 | 0 / 0 |
| 1000 ms RTP blackout starting near 3 s | 307 / 25.55 | 2 / 1054.29 | 374 / 374 / 374 | 0 / 27 |

All cases recovered through the end of their tests; none remained frozen indefinitely. Isolated loss and delayed/jittered delivery needed one initial viewer PLI; burst cases needed two and the blackout four. Burst startup still requires decoder/IDR recovery. Maximum measured first-NACK-to-gap-fill time was 4.33/35.60/33.15 ms for isolated 1/3/5%; these are local recovery observations, not Internet RTT. Delayed/jittered traffic caused many redundant NACKs and expected SRTP replay rejections; reorder-aware feedback timing remains an optimization opportunity. A >250 ms gap is a workload-specific presentation freeze proxy, not direct visible-display instrumentation.

The final matrix's maximum repair queue was 158 packets, below 512; the delayed-send queue peaked at 117, below 1024. Both byte bounds are 2 MiB. Complete-frame queue depth is hard-capped at three. Sender retransmission history is hard-capped at 2048. Buffer overflow or no-progress timeout fails dependent frames safely and requests IDR.

## Reconnection, cleanup and security

Three induced signaling cuts in an 18-second session yielded **3/3 successful reauthorizations**, four distinct peer generations, 438 presented frames and three presentation gaps (maximum about 1.460 s). A second cleanup-focused run also recovered **3/3**, with four generations and 440 viewer frames. These are six synthetic signaling reconnections across two sessions, not six physical network outages. Media pauses and fresh authentication, nonce rotation, negotiation, DTLS fingerprint verification and IDR synchronization precede resumption. Run time/authorization are not reset by retries.

Explicit termination, stale connection objects, stale rotated credentials, unrelated participants and expiration are rejected by managed/native regressions. Real TLS tests reject resumption after termination and expired credentials. Native wrong-pin/untrusted-chain/wrong-hostname/wrong-root/invalid-token tests all reject before capture/authentication as applicable. Signaling chain/hostname/pin and WebRTC fingerprint verification remain enabled. Signaling remains a trusted identity authority; no malicious-signaling-resistant end-to-end claim is made.

Complete server loss safely exhausts the run deadline with a clear error because its authorization state is unavailable; it does not invent a replacement grant. Expiration and cancellation stop cleanly. Device/codec errors still terminate; device-lost recovery in the network wrapper and independent same-peer ICE restart/path migration are not qualified.

Cleanup-focused post-retirement samples, **after media/peer/library/signaling/COM owners were destroyed**:

| Role | Attempt 0 | Attempt 1 | Attempt 2 | Attempt 3 |
|---|---:|---:|---:|---:|
| Host private bytes | 11,071,488 | 11,444,224 | 11,616,256 | 11,169,792 |
| Viewer private bytes | 10,510,336 | 10,534,912 | 10,792,960 | 11,104,256 |
| Host handles | 645 | 650 | 647 | 664 |
| Viewer handles | 605 | 610 | 611 | 612 |

Media memory drops back from roughly 110 MB host / 63 MB viewer to about 11 MB after each retirement. GDI/User counts remained 9/16 host and 9/19 viewer in streaming samples. Processes exit within harness deadlines and no duplicate active peers or growing frame queues were observed. **Retained handle counts and small framework/private-memory growth are not fully attributed; long-duration leak freedom is not established.** Do not label these four-generation observations a leak-free or commercial stability pass.

## Build and executed tests

- Native/Mbed TLS/libdatachannel Release build: succeeded. Managed Release build: succeeded, zero warnings/errors in the final clean build. A development build attempted while a test server held its DLL required a file-copy retry; final builds/tests and performance baselines were serialized.
- CTest: **11/11 passed**, including actual desktop GPU resources and eight upstream libSRTP cases. Existing Phase 1 contracts remain 43 checks; network contracts now **36** checks, including actual library NACK/cache/FU-A behavior, sequence wrap, bounded reordering, timeout fallback, retry limits and expiration send gates. Fixtures are unit coverage, not media acceptance.
- xUnit: **24/24 passed**, comprising domain authorization and four real HTTPS/WSS service tests. Heartbeat-aware test reads preserve terminal-message assertions.
- Full available Phase 1 runner: passed codec/content/CPU-decoder/padded/CLI smoke, GPU/cursor checks, cancellation, all three profiles and 15-second stability. Hardware-required mode correctly rejected missing hardware encoding. Exploratory runs overlapped regression activity; final `steady-*` measurements were rerun separately.
- Final synthetic runner: all **13** impairment/lifecycle cases passed after the delayed-close race fix; two separate 60-second steady baselines and a cleanup-focused reconnect run also passed.
- Native TLS/device negative tests: **5/5 passed**.

Raw logs/CSVs remain ignored under `artifacts/network/reliability`; build/test logs are under `build/reliability-*`. Earlier failed delayed-close runs were retained in the investigation history but corresponding raw case outputs were replaced on rerun; the failure and fix are documented above. `summary.csv` can be regenerated; it also includes earlier exploratory folders, so select `steady-*` and the named final matrix cases when reproducing these tables.

## Remaining gates / tests not executed

- **Stable 1080p/30 and 60 FPS:** not achieved/proven in these runs. Trace remaining scheduling/driver/input-copy costs, including profiler overhead, before modifying the validated engine. Readback/input preparation is the largest measured stage; suitable hardware encoding remains a separate qualification priority.
- **Physical two-computer LAN, real Internet, STUN/TURN, adapter outages/path migration:** UNVERIFIED; only one physical Windows computer and no configured relay were available. Synthetic signaling/media interruptions are not substitutes.
- **Hardware H.264 encode on Intel/NVIDIA/AMD and independent silicon decode/GPU utilization:** unavailable/unverified on this installed adapter/driver. Software fallback is explicit; DXGI output alone is not silicon verification.
- **Windows 11, device/display loss, rotation/high DPI, multi-hour reconnect/resource/fuzz tests:** not executed in this milestone. Modest retained handle growth needs attribution; no long-duration leak-free claim.
- **Congestion control:** the existing conservative REMB bitrate updates remain; no GCC/TWCC, dynamic resolution or full network quality estimator is claimed. Reordering currently solicits excessive retransmissions, startup bursts still cause a short decode reset, and the same-peer ICE restart path is not implemented.
- **Signaling persistence:** a server restart loses grants and intentionally prevents resumption. New sessions require fresh host approval. Production enrollment/revocation/rotation, certificate/pin rollout, dependency/license packaging and secure commercial updates remain release gates.

## Reproduce and exact files

Run builds/regressions before media performance tests, not concurrently:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -StabilitySeconds 15 -ProfileSeconds 3
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-reliability.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/summarize-network.ps1
```

Server and clients must both use protocol v2. See [NETWORK_WINDOWS.md](../NETWORK_WINDOWS.md) for protected provisioning, manual host/viewer commands and physical-network prerequisites. Individual `network-smoke.ps1` options include `-Width 1920 -Height 1080`, `-LossPercent`, `-BurstLength`, `-DelayMs`, `-JitterMs`, `-BlackoutMs`, `-ReconnectCuts`, `-CancelViewer` and a distinct `-OutputDirectory`.

Changed source: `native/network/main.cpp`, `media.cpp`, `media.h`, `signaling.h`, `transport.cpp`; new `native/network/recovery.h`, `impairment.h`, `scheduler.h`, `session.h`; `server/NovaRemote.Signaling/Program.cs`, `Protocol.cs`; `server/NovaRemote.Signaling.Tests/AuthorizationTests.cs`, `LiveSignalingTests.cs`; `tests/network_tests.cpp`.

Changed tools: `scripts/network-smoke.ps1`; new `scripts/network-reliability.ps1`, `scripts/summarize-network.ps1`. Updated documentation: `AGENTS.md`, `README.md`, `NETWORK_WINDOWS.md`, `ARCHITECTURE.md`, `PLANS.md`, `PERFORMANCE.md`, `SECURITY.md`, and this report. Dependencies, licenses and the Phase 1 media core are preserved. No secrets, dependency binaries or raw desktop artifacts belong in the Git checkpoint.
