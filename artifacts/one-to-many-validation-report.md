# 1:N bounded focus and local video qualification — 2026-11-11

Recovery baseline: `5a7e8cc`, tag `3tview-before-1n-latency-5a7e8cc`.
The Video Engine, WebRTC media path, Host consent, authorization expiry and
server 166 configuration are unchanged. Unlimited sessions remain deferred.

## Implementation and deterministic regression results

`RemoteSession` coalesces focus intents into one pump with a sticky OFF barrier.
`MainViewModel` keeps one routing task, waits for deselection ACKs before enabling
the current tab, and ignores intermediate selections. The viewer no longer sends
redundant release writes on the same deselection. Closing starts native Stop
before waiting on a pending focus ACK. Native final-dispatch focusEpoch fencing
and inputEpoch authorization fencing remain intact; ACK is local gating proof,
not proof of remote OS key-up.

The actual managed classes were exercised with a CurrentUserOnly named-pipe
fixture holding an ACK during 128 OFF/ON pairs and final OFF. Before: 258 focus
requests, 129 redundant release writes, 258 distinct router tasks. After: 2 focus
requests, 0 redundant release writes, 1 router task. A sibling never activates
before the release ACK. Close with a blocked ACK initially exceeded the fixture's
one-second deadline and passes after cancellation ordering was fixed. These are
contract measurements, not input-to-display performance measurements. Fixtures
perform no capture, Host approval or SendInput.

Tests executed on A: desktop 137/137, signaling 150/150, native CTest 17/17 PASS.
Raw logs: `.tools/1n-desktop-tests.log`, `1n-server-tests.log`,
`1n-native-tests.log`, `1n-focus-burst-before.log`, `1n-focus-burst-after.log`.

## Real desktop local run

Evidence: `artifacts/desktop/e2e-20261111-152956/` (ignored raw diagnostics).
`manual-result.txt`, `manual-summary.json`, phase/resource CSVs, hardware JSON,
two viewer diagnostic sets and two Host CSVs are preserved. The operator manually
approved two **view + chat** requests and confirmed real desktop in both tabs.
Two prior attempts were rejected by the harness because Control was approved;
they are not counted as successful view-only tests.

The successful run alternated A/C/A, about 20 seconds each. Closing A preserved
C's presentation; closing C left only the technician's original Host listener.
Host `input_applied=0`. No automatic remote keyboard/mouse operations occurred.

Hardware: Windows 10 Pro Education build 19045, Intel Core i7-2600 3.40 GHz,
8 logical CPUs, 17,062,875,136 bytes RAM. This ONE computer ran two capture/encode
Hosts, two decoding viewers, three WPF processes and an idle native Host.
Active hardware/software codec execution was not captured by this run; no
hardware acceleration claim is made.

| Phase | Active tab | A update FPS | C update FPS | Active tab Present gap p95 |
|---|---|---:|---:|---:|
| 0 | A | 18.60 | 18.60 | 116.462 ms |
| 1 | C | 18.18 | 17.56 | 129.884 ms |
| 2 | A | 19.08 | 19.08 | 100.316 ms |

A presented 3,695 frames, C 2,023 across different session lifetimes. Reported
queue drops A=0/C=6; lost RTP packets=0. Diagnostic RTT p95 A=105.93 ms/C=152.34 ms
includes local scheduling and is not Internet wire RTT. Active-phase decode p95
6.047–9.296 ms and render submission/Present-return stage p95 1.123–1.271 ms.
All distributions, including p50/p99 and frame age, are in `manual-summary.json`.
Static-desktop update FPS depends on workload; no controlled 1080p/30 claim.

Whole-machine CPU means: Host A 19.34%, Host C 18.90%, viewer A 1.99%, viewer C
1.90%; peak private bytes respectively 189,165,568 / 188,555,264 / 111,464,448 /
109,690,880. This points to the capture/encode processes dominating this local
stress workload; it does not isolate encoding from readback or establish a real
multi-device bottleneck. There is no justified decoder/media rewrite from these
measurements. No comparable before/after media benchmark exists for this change;
only focus command/task overhead has a controlled before/after comparison.

## Reproduction

From repository root, use the installed .NET 10 SDK:

```powershell
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/desktop-local-e2e.ps1 -MultiSessionOnly -ManualApproval -StreamSeconds 20 -KeepWorkspace
python scripts/summarize-1n.py artifacts/desktop/<new-run>
```

The process-only policy bypass was explicitly authorized for this manual test.
It changes no persistent policy, firewall or trust store. Select **Cho xem + nhắn
tin** in both actual Host dialogs; the tool never approves them. Summary generation
refuses to overwrite an existing summary. Retained .tools workspaces contain
private local test credentials and must not be distributed.

## Open gates and deployment

Physical multi-Host control correctness, 3–4 simultaneous streams, long soak,
resource-retention bounds, hardware codec qualification and Internet 1:N latency
are **UNVERIFIED**. Present-return is not visible-display or input latency.
GPU utilization, actual queue depth and bitrate are not inferred from missing
samples. Short cleanup tests do not resolve WinHTTP/WebIO Event retention.

Public server 166 has NOT been upgraded by this work. Server quota defaults stay
legacy 1/1; an operator must review a new backend and explicitly opt into
maxSessionsPerViewer=4/maxViewersPerHost=1 before public 1:N acceptance. Every
Host still manually approves, and only the selected authorized tab may control.
N:1 is not qualified. Ship WPF and native engine together (owner IPC v3).

## Release verification

Clean source checkpoint `1031103`, preview.35 (file version 1.0.0.34).
`scripts/build-release.ps1` completed with exit 0; no skip/dirty flags.
Its repeated tests passed signaling 150/150 (21 s), desktop 137/137 (23 s),
native 17/17 (25.28 s). The test fixture emits CS4014 for intentionally unawaited
input-focus scheduling in its selection-burst test; it is not an application
build failure. Self-contained win-x64 signaling publish also exited 0.
Desktop and native ProductVersion both verified as `1.0.0-preview.35`.

Build command (previously authorized process-only bypass):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1 -ReleaseRoot <new-directory> -ServiceProfile .tools/public-client-package-profile.json
.\.tools\dotnet10\dotnet.exe publish server/ThreeTView.Signaling -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false --nologo -o <release>/3TView-1.0.0-preview.35/server-app
python scripts/package-1n35.py
```

The packaging tool uses `.tools/1n-preview35-release-root.txt`; it requires exact
test counts, clean-source manifest and public non-development service profile,
rejects private-key/config/test payloads and refuses Desktop output overwrite.
Portable/server ZIP CRC validation passed. Server archive includes public
licenses and payload hashes, contains no updater or server credentials, and is
**preparation only**, not a claim of deployed 1:N support on server 166.

Desktop outputs and SHA256:

- `3TView-Setup-preview35.exe`: `5FC7BDD829987C84576198ADCEC0B869DF23D8380B37D8775E232C4357A7B8FC`
- `3TView-Portable-preview35.zip`: `CBAA83D21F574D4BA60DD70E2C1F74A30F3FDF961BC06A7C51DCA723E9DCE876`
- `3TView-Server166-preview35.zip`: `F7BE50E4410CBEF711583406C1DF22805ED849B358C398A8408AC7FB9761D539`

`3TView-HuongDan-preview35.txt` and `3TView-SHA256-preview35.txt` accompany them.
Release raw manifest/tests/build log are retained under
`artifacts/release-1n35-267f5519afe947f1a61486ffe1cf2af4/` and
`.tools/1n-preview35-release.log`. Packages are unsigned Preview, not commercially
qualified. No existing package or user file was deleted or overwritten.
