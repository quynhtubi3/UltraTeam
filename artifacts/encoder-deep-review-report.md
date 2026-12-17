# Encoder startup deep review — preview.22

Recovery baseline: `34fea8c`, tag `3tview-before-deep-encoder-review-34fea8c`.
This follow-up preserves the C report evidence and previous .21 build results;
it does not assert that the C encoder or physical A/C session has been retested.

## Findings reproduced before correction

1. The startup output compatibility check in .21 did not validate pixel aspect
   ratio and used default-valued reads for profile/interlace. An offered changed
   aspect ratio passed instead of failing. Wrong-typed attributes could be
   mistaken for missing values. New negative fixtures reproduce the rejection gap.
2. The second CopyAllItems call REPLACED the destination attributes instead of
   merging them. When an available media type omits frame size/rate/profile,
   the configured attributes were lost and a compatible partial type failed.
   New positive fixture failed before correction and passes after correction.
   This is confirmed API behavior, not a guess about C's GPU:
   [Microsoft CopyAllItems documentation](https://learn.microsoft.com/en-us/windows/win32/api/mfobjects/nf-mfobjects-imfattributes-copyallitems).

## Corrections

- Clone configured type once, then overlay available attributes individually
  using GetItemByIndex/SetItem, clearing every PROPVARIANT. Limit each offered
  type to 256 attributes, output enumeration to 32 types and startup changes
  to two, with the existing first-output fence. Preserve absent settings.
- Require correctly typed, unchanged H264 profile, progressive video and pixel
  aspect ratio, in addition to unchanged H264 subtype/size/FPS. Invalid explicit
  values cannot silently become defaults.
- Release the old ProcessOutput samples and event collection before setting the
  refreshed output type. Both allocation models have reference-release checks.
  This is ownership hardening, not a claim of an observed C driver leak.
- No auth, TLS, Host approval, input/chat permission, transport, server or
  deadline changes. Software fallback remains startup-only, permitted-only and
  single use. The actual hardware-triggered fallback remains unverified on C.

## Expanded coverage

Synchronous/asynchronous one/two format changes; a third change and changes after
first output rejected; size/subtype/FPS/profile/interlace/aspect mismatches and
wrong-typed attributes rejected; partial available type accepted; 32 rejected
types bounded; caller-allocated, MFT-provided and optional-provided samples;
NEED_MORE_INPUT, NO_SAMPLE and in-band error output credit handling; preservation
of in-band HRESULT; no sample/event reference retained before reconfiguration;
single-use/permission/hardware/first-output fallback policy. Fixtures exercise
real Media Foundation media-type/attribute/event/sample objects and scripted MFT
control flow, not encoded video or a hardware driver.

## Execution results

Targeted expanded codec contracts passed after the two reproduced failures were
corrected. Final execution results are below. No C video success is claimed.

Reproduction commands (after building):

```powershell
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release -R codec_startup_contracts --repeat until-fail:25 --output-on-failure
& .\build\network\bin\Release\3TView.MediaProbe.exe --allow-software --software-decoder --width 1280 --height 720 --seconds 15 --csv artifacts/engine/review22/720p.csv
& .\build\network\bin\Release\3TView.MediaProbe.exe --allow-software --software-decoder --width 1920 --height 1080 --seconds 60 --csv artifacts/engine/review22/1080p.csv
```

The last two commands launch visible local diagnostics and capture real desktop
pixels. They are local media checks, not physical LAN/Internet, photon latency,
hardware acceleration or authorization acceptance. No automatic Host approval,
actual SendInput or external TURN credential issuance is performed by fixtures.

## Final executed results

Product source `cc5efed0428438b6166c7cdbc8681d08242efdbc`, clean working tree at
release start, application 1.0.0-preview.22 / file version 1.0.0.21.
Native and managed Release builds, self-contained publish and Inno compile
succeeded. **130/130 signaling (18 s), 74/74 desktop (14 s), 15/15 CTest
(19.98 s)** passed, no suite skips. Expanded codec contracts also passed
**25/25 consecutive process runs (0.54 s total)**. These repetitions are not
a measurement of per-session resource retention in one long-running process.

Controlled environment: A, Windows 10 Pro Education 10.0.19045, i7-2600
(4 cores / 8 logical CPUs), 15.9 GiB RAM, Intel HD Graphics driver 9.17.10.4459.
Both real diagnostic runs selected **H264 Encoder MFT hardware_mft=0** and
the explicitly requested software decoder, DXGI decoder output count 0.
These runs used the visible local MediaProbe, Balanced defaults, explicit output
sizes, real current desktop contents (not a standardized scrolling/motion
workload), GPU query instrumentation enabled. They cannot be compared directly
to previous network benchmarks or prove hardware codec operation.

| Measurement | 720p / 15.007 s | 1080p / 60.025 s |
|---|---:|---:|
| Encoded/decoded/presented frames | 450 / 450 / 450 | 1578 / 1578 / 1578 |
| Actual presented FPS | 29.986 | 26.289 |
| Present interval p50 / p95 / p99, ms | 32.385 / 46.974 / 51.622 | 36.577 / 48.178 / 65.587 |
| Maximum Present interval, ms | 61.685 | 100.697 |
| Present intervals over 250 ms | 0 | 0 |
| Source-event to Present-return p50 / p95 / p99, ms | 25.834 / 43.200 / 55.069 | 46.378 / 68.850 / 83.587 |
| Average process CPU, percent of machine | 11.375 | 16.735 |
| Final private bytes | 122425344 | 197898240 |
| Skipped capture slots | 0 | 186 |
| Frames decoded but not presented | 0 | 0 |

Stage CPU wall-time measurements (mean / p95, ms):

| Stage | 720p | 1080p |
|---|---:|---:|
| DXGI acquire wait | 0.193 / 0.692 | 0.031 / 0.047 |
| GPU conversion CPU submission | 0.781 / 0.982 | 0.539 / 0.764 |
| Encoder input preparation | 10.361 / 13.417 | 20.949 / 24.357 |
| Encoder output | 3.477 / 4.425 | 7.139 / 10.668 |
| Decoder output | 3.601 / 4.887 | 6.777 / 10.307 |
| Render / Present-return | 1.039 / 1.273 | 1.365 / 1.840 |

Input preparation is the largest observed stage on this software path; it
includes GPU readback/synchronization, allocation and NV12 copying. These data
do not isolate GPU execution time or attribute all 20.949 ms to CPU copying.
Do not infer WebRTC overhead from this local run. No performance rewrite was
made. Stable local 1080p/30 FPS was **not achieved in this run**. Visible-display
latency, RTT, packet loss, jitter and transport startup/reconnect were not
measured here. GPU utilization had **zero valid samples**, remains unavailable
rather than 0% utilization. One frame remains in flight in this diagnostic.

Resource observations after the first five seconds:

- 720p handles 517 throughout, GDI 9, USER 14. Private bytes 122081280 initially,
  122425344 finally, peak 127508480.
- 1080p handles 521–523 (first 523, last 522), GDI 9, USER 14. Private bytes
  209338368 initially, 197898240 finally, peak 209448960.
- Both diagnostic processes exited normally. No process-wide leak-free claim:
  this duration and component scope cannot resolve the known WinHTTP/WebIO
  Event retention issue, which is not exercised by MediaProbe.

Raw CSV/logs, hardware metadata and computed pacing/resource summary are under
the path saved in `.tools/encoder-review22-media-root.txt`. Release logs and
manifest are under `.tools/encoder-preview22-release-root.txt`. CSVs contain
timings/counters only; no raw desktop image is packaged or committed.

## Packages and remaining gates

Desktop files verified against the clean release outputs:

- `3TView-Setup-preview22.exe`, SHA256
  `D62742DEB79272C86C25259640DE153F73E173E9AB85A2BDFD7891EC7ADF9CB9`.
- `3TView-Portable-preview22.zip`, SHA256
  `128E0619411E9ED054B7DB61CB780972CD189FCD93D96791BE6BD4B21C58B19C`.
- `3TView-HuongDan-preview22.txt`, `3TView-SHA256-preview22.txt`.

Package CRC, public endpoint profile, secret-file exclusions and native/WPF
version matching passed. Previous installers were preserved. Installer
install/upgrade/uninstall behavior was not re-executed this round. Preview is
unsigned. No C driver, physical A/C media, actual TURN allocation/relay,
fresh physical revocation/reconnect, UDP-blocked network or extended network
resource-retention qualification is claimed. Existing automated authorization,
input, chat and signaling regressions passed without permission changes.

Changed files: `native/codec.cpp`, `tests/codec_stream_change_tests.cpp`,
`version.props`, `README.md`, `scripts/package-encoder22.py`, this report.

Operator next step: install matching .22 clients on A and C after exiting old
clients; A requests C, C manually approves view-only. If successful, disconnect
and reverse direction. Export both reports immediately if the problem remains.
Keep server166 .18, TLS, firewall, TURN token and session expiration unchanged.
