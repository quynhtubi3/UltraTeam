# Phase 2B: first physical LAN observation and focused host optimization

Date: 2026-10-28 (Asia/Bangkok). Source baseline: `627e53f20374522a68b780aceca8bbba61c8cfa0`.
The baseline commit and original raw evidence are preserved. This report does not
close the Phase 2B gate or establish equivalence to another remote desktop product.

## Physical LAN evidence available

Host A: ABC-PC, 172.16.5.116/24, Private Ethernet, nominal 100 Mbps link;
Intel i7-2600, Intel HD Graphics driver 9.17.10.4459, Windows build 19045.
Viewer B: operator-reported DESKTOP-1SB5KJD, 172.16.5.185/24, Private Ethernet.
B's CPU/GPU/driver inventory and full raw logs have not yet been supplied.

The host log was read directly from `artifacts/network/physical-720-01-host`.
The viewer console result was supplied by the operator. Original viewer CSVs,
display witness details and independently recorded manual approval are still
needed for the complete paired acceptance record.

- Host log: `HOST_APPROVAL_REQUIRED ... capture_frames=0`, followed by
  `SESSION_APPROVED permission=view-only` and authenticated SDP/DTLS fingerprint.
- Viewer selected host/host ICE: B 172.16.5.185:50008 to A 172.16.5.116:50003.
  Host observed its remote candidate as peer-reflexive at the same B address/port.
- Viewer: 953 presented/decoded frames in 60.002 s, 15.8828 FPS, zero decode
  errors, reported lost packets or queue drops, queue peak 1 (limit 3).
- Viewer connection: 215.836 ms; first presentation after approval: 324.158 ms.
- Diagnostic RTT: 23.89 ms, jitter: 0.582759 ms. These are not ICMP measurements.
- Estimated capture-to-Present-return p95: 43.7365 ms, clock uncertainty 11.945 ms.
  This is not capture-to-visible-display latency.
- Viewer reported 46 presentation intervals above 250 ms, maximum 573.693 ms.
  These intervals alone do not prove a decoder/network freeze on a static source.
- Host termination reason: peer-disconnected; viewer run duration was configured
  as 60 seconds. This termination does not establish manual revocation correctness.

## Profiling the available host CSVs

Host made 1,802 capture attempts, acquired 954 frames, encoded 954, and sent 953.
Thus 848 attempts returned without a usable new frame. This is not a measured
848-frame encoder drop. Static desktop activity was not independently controlled.
The local preview also captures its own changing preview, so it is not a matched
workload for a physical viewer on another machine.

954 successfully acquired frames, times in ms (linear-interpolated percentiles):

| Stage | Mean | p50 | p95 | p99 |
| --- | ---: | ---: | ---: | ---: |
| Capture call | 1.014 | 0.053 | 8.530 | 17.064 |
| Cursor CPU submission | 0.140 | 0.133 | 0.218 | 0.580 |
| Color conversion CPU submission | 0.406 | 0.357 | 0.601 | 0.693 |
| Readback Map wait | 5.679 | 4.937 | 9.833 | 13.526 |
| NV12 copy | 0.585 | 0.561 | 0.874 | 1.041 |
| Encode stage | 3.652 | 3.558 | 6.224 | 10.956 |
| Successful capture-to-encoded stage total | 11.801 | 10.430 | 21.294 | 29.035 |

The 953 positive successful-capture intervals had mean 62.970 ms, p50 33.566 ms,
p95 231.784 ms and p99 532.765 ms. Missing-source-update intervals dominate the
observed separation between frames; a continuous-motion run is needed to identify
whether the same gaps occur while Windows is producing continuously changing pixels.
Map wait is the largest measured mean processing substage; CPU submission is not
a GPU execution measurement. No new GPU utilization or hardware codec claim is made.

## Focused change

Host logged 119 successful bitrate property writes during the approximately
60-second run. All 60 host telemetry samples had the same 6,000,000-bit/s target.
Repeated REMB notifications were being applied to the MFT even when unchanged.

`HostMedia::bitrate` now skips writes for the current configured target. Changed
targets still reach the encoder. Failed changes do not update the cached target,
so a later retry is retained. Encoder restart still uses the current options.
Added host result counters: `bitrate_requests`, `bitrate_unchanged`,
`bitrate_applied`, `bitrate_failures`.

This removes identifiable redundant work. The time cost of the old writes and
the resulting FPS/latency effect have NOT been measured. It is not asserted to be
the cause of the 15.88 FPS result. No capture, codec dependency, authorization,
TLS, SRTP, frame queue or signaling protocol behavior was changed.

Changed code: `native/network/media.h`, `native/network/media.cpp`,
`native/network/transport.cpp`. This report is the only documentation addition.
No new source archive or deployment to B has been performed.

## Executed checks after the edit on A

| Check | Result |
| --- | --- |
| Native Release build, existing VS 2019 x64 cache | PASS |
| CTest including native/GPU/network/SRTP contracts | 11/11 PASS |
| Managed build/test via dotnet test | 33/33 PASS, zero skipped |
| git diff --check | PASS; Git reported only LF/CRLF normalization notices |
| Actual local DXGI-H.264-decode-Present diagnostic, 720p, 15 s | 426 frames / 15.002 s = 28.395 FPS, exit 0 |
| New bitrate skip counters in an actual approved network session | UNVERIFIED |
| After-change physical LAN FPS and pacing comparison | UNVERIFIED |
| Full loss/reconnect/security-script and extended stability suites this edit | NOT EXECUTED |

Local diagnostic: software encoder (`hardware_encoder=0`), 426 DXGI decoded
outputs, no unpresented frames, 24 no-update acquisitions, zero skipped pacing
slots. Source-event-to-Present-return p50/p95 19.440/40.386 ms; process CPU 4.465%
of whole machine; private bytes 157,519,872. GPU utilization unavailable.
This preview does not exercise the network bitrate skip branch or demonstrate
improved LAN FPS. It is a short local media regression, not a sustained benchmark.

The waiting host from `physical-720-02-host` ended without an approved session:
connections=0, media_frames=0, revoked=1. It is not a second physical LAN pass.

## Reproduction and next gate

From A repository, commands executed directly without changing execution policy:

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 4
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test server/NovaRemote.Signaling.Tests -c Release --nologo
.\build\network\bin\Release\NovaRemote.MediaProbe.exe --profile balanced --width 1280 --height 720 --fps 30 --allow-software --seconds 15 --csv artifacts/network/optimization-bitrate-20261028/local-720.csv
```

The old native binary is retained under ignored
`artifacts/network/optimization-bitrate-20261028/NovaRemote.Network.627e53f.exe`,
SHA256 `2A14F96B74FC7FF7DF00A0A7D3FF5251D2FA3149D622AC42EE100C35CE70496B`.
Raw new local diagnostic logs/CSVs are in the same ignored directory.

Next: receive B's original CSVs; measure matched 720p continuous window movement
using fresh approved sessions with the baseline and updated host. Collect both
peer logs and inventories, verify unchanged REMBs are skipped, and check actual
manual revocation. Stop before the 1080p matrix if 720p fails. Explicit termination,
link interruption, repeated-session resource retention and long soak remain gates.
No unlimited handle-retention or commercial readiness conclusion is justified.
Do not inflate FPS with repeated stale frames or increase buffering to mask delays.
No Phase 3, remote input, advanced UI or Internet deployment was started.
