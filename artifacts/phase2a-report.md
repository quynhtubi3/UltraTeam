# Phase 2A recovery and verification — 2026-10-27

## Outcome and scope

**Real, authenticated, host-approved H.264 desktop video works between two separate Windows processes on this computer.** DXGI capture, existing GPU compositor/NV12 processing, the actual Microsoft software encoder, libdatachannel DTLS-SRTP transport, the existing MF decoder and Direct3D Present all execute. There is no JPEG, generated stream, decode/re-encode bridge or managed bitmap path. No remote input/product UI work was added.

This verifies the smallest local network-video vertical slice. **Phase 2A's broader network/performance qualification remains open**, especially loss recovery quality, automatic reconnection, physical-computer LAN, STUN/TURN and Internet paths. The lossy run recovers some video but performs poorly; it is not a performance pass. No hardware encode, silicon decode, 30/60 FPS, physical display latency or commercial-readiness claim is made.

## Recovery and actual faults fixed

The supplied directory was not a Git repository (`git status`/`git diff` failed for that reason). Existing source, documentation and unfinished network code were inspected and preserved. Git was initialized and source-only checkpoint **`9b62854`** created before fixes; `.tools`, builds, PFX/keys, runtime credentials and raw diagnostics were excluded. The three historical Phase 1 Markdown reports are preserved unchanged.

Implementation had stopped after adding `cmake/mbedtls-user.h`, while rebuilding Mbed TLS with DTLS-SRTP. Consumer-only configuration could not compile/link against the earlier binary. The completed build compiles and installs Mbed TLS 3.6.7 with the same `MBEDTLS_USER_CONFIG_FILE` as libdatachannel; the real DTLS/SRTP session and media subsequently initialize and run. No encryption or DTLS fingerprint check was disabled.

Additional reproduced/corrected faults:

- `rtc::Candidate::typeString()` does not exist in this pinned version; use its actual `type()` API.
- Incoming media handlers execute tail-to-head. The old order filtered H.264 access units as though they were RTP headers, resulting in authenticated connections with **zero decoded frames**. Correcting the chain produced real remote presentation.
- Validate RTP CSRC/extension-header bounds before dereferencing extension metadata. RTCP arriving before the first RTP packet must not create a false loss count. A gap crossing a frame boundary invalidates both potentially corrupt neighboring access units.
- Packetizer defaults did not match the configured 1200-byte MTU. H.264 payload fragments now reserve RTP, a 16-byte SRTP tag, UDP and IPv6 headers; actual library FU-A/reassembly/MTU contracts pass.
- Pin-only trust was insufficient. WinHTTP now requires normal OS TLS validation plus pin, or the complete equivalent CryptoAPI SSL chain/hostname policy against a scoped provisioned private CA plus pin, before registration. Local provisioning creates an actual CA-signed localhost leaf, restricts credential ACLs before writes and does not modify OS trust stores.
- Validate signaled H.264 profile fields and contain malformed protocol fields. A full outgoing queue during revocation can no longer kill the expiration timer or prevent the other participant receiving session termination.
- Viewer resource telemetry finished with byte count zero after earlier positive receive counts, causing unsigned underflow in the last bitrate sample. Finish now uses the actual receive counter; smoke tests reject negative/impossibly large recorded rates.
- Win32 child-process exit-code collection in the PowerShell harness needed a retained process handle. The tests now check actual native exit codes and bounded cleanup deadlines.
- libSRTP registered eight CTest cases under an excluded dependency directory without building their executables. The build now builds them, puts them where its legacy CTest commands search, and supplies their Mbed Crypto link dependency. Old MSVC vendor-test warnings remain visible but are not fatal (`/WX-` on vendor test targets only); upstream sources are unmodified.

The old interrupted installation also left Mbed TLS files under `C:\include`/`C:\lib`. These preexisting files were preserved, not deleted. Current compilation/linking/install paths explicitly use `.tools/deps/mbedtls-install`; the reproducible script passes an absolute local install prefix.

## Build and tests actually executed

Environment: Windows 10 x64 10.0.19045, i7-2600/8 logical processors, Intel HD Graphics driver 9.17.10.4459, D3D feature level 10.1, 1920x1080 display, MSVC 14.29/VS 2019, SDK 10.0.19041, CMake 3.31.6, .NET SDK **10.0.403**. Native sources use C++20; signaling/tests target .NET 10.

| Check | Actual result |
|---|---|
| `scripts/build-network.ps1 -Test` | Native/Mbed TLS/libdatachannel Release builds and managed Release build succeeded; managed build 0 warnings/errors |
| CTest network build | **11/11 passed**: Phase 1 contracts, actual desktop GPU resources, network contracts, eight upstream libSRTP cases |
| Native contract coverage | Existing **43** checks preserved; network **17** checks include actual library FU-A round trip and MTU bounds |
| xUnit | **18/18 passed**: 15 managed contracts and 3 real TLS Kestrel/process authorization tests |
| Phase 1 full available regression runner | Passed real codec/content/CPU-decoder/padded-frame/CLI smoke, cancellation at 30 and 1 FPS targets, cursor smoke, all three profiles, 15-second stability and CMake/CTest |
| Real local video, final MTU build | Passed 60-second `WindowDrag` run, explicit visible host approval, independent host/viewer processes, real decode and successful Direct3D presentations |
| Pre-approval rejection | Native harness verifies no capture/codec/peer startup before approval; real TLS service rejects an injected pre-approval format message |
| Invalid session credentials | Real TLS service rejects wrong nonce and replay after expiry; native WinHTTP rejects an invalid device token; managed contracts reject unrelated membership/stale sessions |
| TLS negatives | Actual native client rejects wrong pin, untrusted chain, wrong hostname and wrong private root before device authentication/capture |
| Disconnect | Viewer duration ends the session; host receives `peer-disconnected`; both native processes exit 0 within cleanup deadline |
| Expiration | Real video session with a three-second server grant ends with `expired`; both peers stop; expired credentials are also rejected over real TLS |
| Interruption | Terminating the signaling process stops both media processes cleanly; a later fresh, approved session succeeds. Automatic resume is not implemented |
| Packet loss recovery | Deterministic post-SRTP receive discard exercised; fresh IDR video is presented after loss. Functional recovery passes, **quality/performance is poor** |

The Phase 1 stability rerun recorded process handles 533–533, GDI 9–9, User 16–16, and private bytes 258,179,072–265,449,472 after ten seconds. These are bounded observations, not proof of leak freedom. Hardware-mode rejection passes; the actual hardware encoder test is blocked by zero available hardware encoder MFTs.

Build logs: `build/network-full-build.log`, `build/network-build.log`, `build/network-ctest.log`, `build/managed-tests.log`, `build/phase1-regression.log`. Raw network artifacts remain under ignored `artifacts/network/`. Reports contain no actual tokens, SDP credentials or private keys.

## Actual final local measurements

Workload: `scripts/network-smoke.ps1 -Mode Basic -Seconds 60 -Workload WindowDrag`. The harness moves its actual local host window about every 33 ms; the host still captures the **real display** exclusively through DXGI. Viewer is separately visible. Windows desktop/UI work is uncontrolled outside that motion; this is not a standardized hardware benchmark. Codec: real Microsoft H.264 Encoder MFT, **software**, `profile-level-id=42c01f`, packetization-mode 1, 1280x720/30 FPS target. ICE selected host/host candidates, no STUN/TURN. Both peers run on the same computer.

| Measurement | Observed value |
|---|---:|
| Host encoded / transmitted frames | 1300 / 1299 (one encoder primer is not sent) |
| Viewer decoded / presented frames | 1298 / 1298 |
| Active viewer duration / actual presented FPS | 60.027 s / **21.6236 FPS** |
| Host actual sent FPS | 21.6312 FPS |
| Actual DXGI decoder outputs / CPU decoder outputs | 1298 / 0; silicon decode execution still unverified |
| Decoder errors / queue drops / recorded RTP loss | 0 / 0 / 0 |
| Estimated desktop update → Present-return p50 / p95 | **36.684 / 60.817 ms**, 1298 paired samples |
| Clock uncertainty in once-per-second observations | approximately ±15.00 to ±24.03 ms; final ±23.16 ms |
| Diagnostics RTT p50 / p95 | 31.506 / 47.624 ms; includes application scheduling/reliable-channel delay |
| Observed interarrival jitter p95 / final | 0.103 / 0.123 ms (sampled statistics) |
| Mean host encoded H.264 payload rate | approximately 1.373 Mb/s; not total IP/SRTP wire bitrate |
| Approval → authenticated connection, host / viewer | 156.201 / 155.628 ms |
| Mean sampled CPU, percent of machine, host / viewer | 5.42% / 0.74% (arithmetic mean of resource samples) |
| Host private bytes after 10 seconds | 103,645,184–104,857,600 |
| Viewer private bytes after 10 seconds | 62,533,632–63,442,944 |
| Host / viewer handle ranges after 10 seconds | 758–762 / 714–718 |
| Host / viewer GDI object ranges | 9–9 / 9–9 |
| Host / viewer User object ranges | 16–16 / 18–19 |
| GPU utilization | **Unavailable**: no valid process-engine samples on this driver |

The last sent frame may be in flight when the viewer disconnects; sent-minus-presented is not a packet-loss measurement. Source/receiver queues do not grow without bounds. Resource ranges over one minute do not establish long-duration leak freedom.

Delay is an estimate using four-timestamp clock synchronization over the encrypted diagnostic channel. It ends at `Present` **return**, not visible scan-out. It includes desktop update age, codec processing and software scheduling. Asymmetric path/scheduling bias remains; do not subtract uncertainty or relabel this as precise network latency. RTT includes application processing and is not an isolated ICE/media RTT. Cross-computer clock accuracy, physical display latency and LAN/Internet targets remain unverified.

Earlier same-day exploratory static runs ranged from approximately 5.8 to 21.6 presented FPS depending on desktop updates; DXGI does not invent frames for an unchanged desktop. Those runs are not proof of an MTU/performance regression. The defined window movement workload above is the current repeatable local baseline. No 30/60 FPS target is claimed achieved.

Loss workload: same actual window movement, 12 seconds, every 100th post-SRTP receive RTP packet discarded. Host sent 250 frames; viewer decoded/presented **8** frames, with **45 injected packet discards**, **195 dependency/queue drops**, 24 viewer PLI requests, and 0 decoder errors. Presentation resumed after loss, but only **0.666 FPS** was presented. Latency p95 among the eight survivors was 70.765 ms; this excludes freezes/discarded frames and **must not be used as a loss-resilience performance claim**. This is simulated receive impairment, not measured real wire loss or an Internet test.

## Remaining issues and next priority

1. Loss recovery is too disruptive: the receiver currently uses conservative IDR gating/PLI; libdatachannel's configured receiving session does not generate NACKs. The sender's NACK responder alone does not give complete retransmission recovery. Evaluate a proven compatible receiver/reassembly path with bounded loss recovery; do not add a custom RTP protocol or unbounded pacer.
2. Under the defined moving-window workload the 30 FPS target was not reached. Trace software readback/encoding and Windows pacing/scheduling before changing those components. Current network measurements do not isolate stage costs sufficiently to name one definitive bottleneck.
3. Reconnection is a fresh, approved session/process restart. Automatic ICE restart/path migration/resume is unfinished. The network wrapper stops on capture/device loss instead of rebuilding the Phase 1 pipeline. Session lifetime bounds and cleanup remain enforced.
4. REMB can update the actual MF bitrate, but congestion response is conservative and based on cumulative loss/backlog. It is not GCC/TWCC. Dynamic FPS/resolution and proven relay congestion behavior are unfinished.
5. Some clean shutdowns log an upstream SCTP reset-stream warning (`errno=2`) after the peer has closed. Processes exit successfully; no crash was observed. This warning is not treated as a resource-leak proof or suppressed.
6. Commercial hardening is open: deployment enrollment/rotation, production CA/revocation/pin rollout, hostile-media/fuzz tests, prolonged stability, crash recovery, source/license distribution review, signing and updates. Signaling is trusted for identity/fingerprint binding; no malicious-signaling-resistant end-to-end claim is made.

Do not start Phase 3 or advanced UI. Highest priority is measured packet-loss recovery quality, followed by pacing diagnosis and actual two-computer direct/STUN/TURN qualification.

## Tests not executed / unverified

- **Two physical Windows computers, LAN, regional Internet, real STUN/TURN relay:** only one Windows computer was available and no deployed relay was configured.
- **Hardware H.264 encode across Intel/NVIDIA/AMD:** this adapter exposes zero hardware encoder MFTs. Software fallback was explicitly enabled and logged; network work was not blocked.
- **Independent silicon decoder/GPU utilization verification:** DXGI output is observed, but GPU engine counters are unavailable and no hardware trace established codec-engine execution.
- **True capture-to-visible delay and cross-computer clocks:** no independent display instrumentation or second clock/hardware endpoint. Present-return estimates are not substitutes.
- **Actual network adapter outage/path migration, automatic ICE restart:** signaling interruption and receive discard were tested; they do not verify those features, which are unfinished.
- **Windows 11, rotated/high-DPI/multiple physical displays, device removal/secure-desktop transitions, multi-hour leak/abuse/fuzz:** unavailable hardware/scenarios or not performed in this milestone. Existing Phase 1 hardware gates remain open.
- **Complete upstream Mbed TLS/libdatachannel test suites:** disabled in this minimal dependency build; application regressions, all registered libSRTP tests and actual DTLS-SRTP video were run instead. These results do not imply exhaustive upstream-suite validation.

## Exact changed files and run commands

Changes relative to checkpoint `9b62854`:

- Native/build: `cmake/Network.cmake`; `native/network/media.cpp`, `media.h`, `signaling.cpp`, `transport.cpp`, `transport.h`; `tests/network_tests.cpp`.
- Signaling/tests: `server/NovaRemote.Signaling/Program.cs`, `Protocol.cs`, `Provision.cs`; `server/NovaRemote.Signaling.Tests/AuthorizationTests.cs`, new `LiveSignalingTests.cs`.
- New runners: `scripts/build-network.ps1`, `scripts/network-smoke.ps1`, `scripts/network-security-smoke.ps1`.
- Documentation: `AGENTS.md`, `README.md`, `PLANS.md`, `ARCHITECTURE.md`, `PERFORMANCE.md`, `SECURITY.md`; new `NETWORK_WINDOWS.md`, `THIRD_PARTY_NOTICES.md`, this report.
- License copies: `licenses/json.txt`, `libdatachannel.txt`, `libjuice.txt`, `libsrtp.txt`, `mbedtls.txt`, `plog.txt`, `usrsctp.txt`.
- The preexisting `artifacts/phase1-report.md`, `review-report.md`, `video-engine-report.md` are first tracked, with content preserved. `.gitignore` secret/build exclusions were added before the recovery checkpoint.

The original `native/capture.*`, compositor, graphics, pipeline, Codec and local UI source were not changed in this continuation. The existing Mbed TLS configuration header was retained, now built consistently.

Full secure provisioning/server and LAN/Internet instructions are in [NETWORK_WINDOWS.md](../NETWORK_WINDOWS.md). After provisioning and starting the signaling server:

```powershell
build/network/bin/Release/NovaRemote.Network.exe --config .tools/network-local/host.json --allow-software --seconds 60 --csv artifacts/network/manual-host.csv
build/network/bin/Release/NovaRemote.Network.exe --config .tools/network-local/viewer.json --allow-software --seconds 60 --csv artifacts/network/manual-viewer.csv
```

Run in separate terminals and press **Approve view-only** on the host. Esc/close disconnects. `--allow-software` is explicit authorization for this machine's actual software encoder, not a hardware acceleration flag.
