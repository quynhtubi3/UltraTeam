# Preview52 delivery — 2026-11-25

Code source `19223b43f39e0c3cd13069c871a539f9bf19c2e0`, tag
`3tview-preview52-source`, built from clean detached `.tools/release52-clean`.
Recovery `3tview-before-idle-video-watchdog-4c1670b` preserves preview51.
See [investigation](preview52-session-investigation.md) for actual A-side
renewal/interruption evidence, confirmed idle/decode-order watchdog defect,
timestamp-bound repair and remaining unknown physical RTP cause.

## Desktop exports

| File | Bytes | SHA256 |
|---|---:|---|
| 3TView-Setup-preview52.exe | 45895781 | 36BE97130AE6E214A92A2B82EB35D77C4A11AA20E0C44E5C2F3A52911F0D0007 |
| 3TView-Portable-preview52.zip | 61430116 | 8C6F245E0CEFEE4735C8B59D0A62689FEB8DE7E24FD346E27938761A975D296D |

Also exported `3TView-HuongDan-preview52.txt` and `3TView-SHA256-preview52.txt`.
Prior packages untouched. Payload contains257 verified files with only public
service routing configuration. No Host/server credentials, PFX or TURN token.
Preview remains unsigned; no commercial release/Internet qualification claim.

## Actual final verification

- Native Release build PASS. Existing scheduler numeric-conversion warnings
  remain; no final compile errors.
- Signaling241/241 PASS (27s), Desktop218/218 PASS (27s), native CTest25/25
  PASS (30.11s), no skipped/failed final tests. Network contracts include777
  checks; the30-minute idle case is synthetic monotonic time, not wall-clock soak.
- Independent15-second first-frame deadline retained. New contracts cover
  announced/unpresented frame deadlines, idle activity, stale/duplicate metadata,
  sparse updates/silence, actual/duplicate presentation, dequeue-before-timeout,
  backward time and RTP wrap. No timeout increase or authorization bypass.
- App/native version1.0.0-preview.52, file1.0.0.52, clean-source identity checked.
- Packaged native engine hash matches the tested build.
- Published self-contained app launched with a fresh SID-restricted diagnostic
  profile, password access=false. UIAutomation inspected only version, build
  and online status; correct52/source and online status PASS.
- Closed that test app gracefully; all four recorded native child processes
  exited. No real approval, capture or input; no ID/PIN read. Existing user
  application/active session left untouched.
- After startup, exporter verified all257 manifest payload hashes, ZIP contents,
  installer/portable SHA256 and secret-file exclusions. sourceDirty=false.

Raw final logs:
`artifacts/release/preview52-20261125/3TView-1.0.0-preview.52/tests-{server,desktop,native}.log`
and `artifacts/release-build-preview52.log`. Targeted regression logs:
`artifacts/idle-watchdog-rtp-contract-tests.log`. An intermediate fixture
variable-name compile collision was fixed; it is not a passing run.

## Reproduction

```powershell
.tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release --parallel 2
.tools/cmake/cmake/data/bin/ctest.exe --test-dir build/network -C Release --output-on-failure
.tools/dotnet10/dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.tools/dotnet10/dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
powershell -NoProfile -ExecutionPolicy Bypass -File .tools/release52-clean/scripts/build-release.ps1 -ReleaseRoot C:/Users/ABC/Desktop/UltraTeam/artifacts/release/preview52-20261125 -ServiceProfile C:/Users/ABC/Desktop/UltraTeam/.tools/service-profile-preview42.json -SkipNativeBuild
C:/Python314/python.exe scripts/package-idle-watchdog52.py artifacts/release/preview52-20261125/3TView-1.0.0-preview.52
```

Use NEW worktree/release/export destinations to reproduce without overwriting
this checkpoint. Existing process-only packaging Bypass authorization was used;
no persistent execution policy, trust, firewall, IIS, service, task, server166,
TURN configuration/secret, lease duration or Host-access setting was changed.

## Operator acceptance still required

Save the matching Host support ZIP before updating. Update both clients together
and manually qualify a session beyond30 minutes, including long idle followed
by interaction, renewal, video recovery and explicit Host stop. Real two-machine
video/input, >30-minute soak, Internet/TURN behavior and resource retention for52
remain UNVERIFIED. The A-side51 journal confirms successful renewal followed by
video-recovery-timeout, not a fixed20/30-minute expiry; it does not by itself
prove the original RTP interruption's cause. No new FPS/latency or leak-free
claim; known WinHTTP/WebIO retention remains open.
