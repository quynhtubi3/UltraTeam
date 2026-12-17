# Preview.47 delivery — tiled multi-session viewer — 2026-11-19

Clean release source: `a489d02b49a3` (`3tview-preview47-source`). Recovery tag:
`3tview-before-tiled-view-b492bee`. Detached build worktree:
`.tools/release47-clean`. Runtime/native code matches the checkpoint; the
pre-existing E2E-runner edit and release40 artifacts were excluded and preserved.

## Delivered on Desktop

| File | Bytes | SHA256 |
|---|---:|---|
| 3TView-Setup-preview47.exe | 45,888,321 | E4CEC30ED95C0DD9534BB37B4DA4C8A6CE9163FBD814DBA81494FB864D4C49D2 |
| 3TView-Portable-preview47.zip | 61,422,889 | C713757AD9E8A8A637F27EF34CA22E755BCA0C5395058F35BC89FB55BEB9877F |
| 3TView-HuongDan-preview47.txt | See Desktop | BAF5FD0B08A47A5E2AD7C89DEC91B3820C1082FD597054748C2A4BA0AB5A66F4 |

Also `3TView-SHA256-preview47.txt`. Export refused existing destinations, checked
all 257 portable payload hashes, artifact hashes, ZIP members and CRCs, exact
version/test metadata, clean source and public-only service profile. No source
checkout, test credentials, PFX, private key, Host/Viewer config or TURN token is
in the payload. The long-term TURN key remains server-only.

## Build and tests actually executed

* Native Release build: PASS; product/file versions 1.0.0-preview.47 / 1.0.0.47.
* Desktop application Release build: PASS, zero warnings/errors.
* Release-worktree server suite: **241/241 PASS**.
* Release-worktree Desktop suite: **217/217 PASS**.
* Full local native CTest: **25/25 PASS**, including the two locally available
  interactive-desktop checks. This is not physical two-machine acceptance.
* Total release regressions: **483 passed**. Existing test-project CS4014 warning
  at FocusBurstTests.cs:69 remains. No new application warning was introduced.
* Self-contained win-x64 publish, portable compression and Inno Setup compilation:
  PASS. Manifest `sourceDirty=false`, `signed=false`, public service configured.

An actual launch of the published self-contained EXE, without SDK/environment
overrides, showed preview.47, build a489d02b49a3 and online/waiting against the
existing pinned public signaling service. Used a new SID-restricted diagnostic
profile, manual approval required; no session or desktop capture was initiated.
Closed the owned smoke app gracefully: UI process absent and zero matching native
workers afterward. All 257 payload hashes remained unchanged after startup.
This single startup/cleanup check does not prove leak-free long-run operation.

Manifest and raw test logs:
`artifacts/release/preview47-20261119/3TView-1.0.0-preview.47/`.
Sanitized startup observation: `startup-observation.json` in that directory.
Independent exporter: `scripts/package-tiled-view47.py`.

## Reproduction

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 2
# In a clean source checkout/worktree with matching native build:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1 -ReleaseRoot artifacts/release/preview47-20261119 -ServiceProfile C:/Users/ABC/Desktop/UltraTeam/.tools/service-profile-preview42.json -SkipNativeBuild
& C:/Python314/python.exe scripts/package-tiled-view47.py artifacts/release/preview47-20261119/3TView-1.0.0-preview.47
```

Use a fresh release directory when reproducing and review existing destinations;
the exporter will not overwrite Desktop deliveries. The release command used
Bypass only for its authorized packaging process, with no persistent policy,
firewall, trust-store or server change. The service profile contains only public
WSS routing, environment and the independently established certificate pin.

## User workflow and remaining gates

Install the same preview.47 on A and B/C; fully exit older apps first. Connect
the first Host, then use + to add another. Choose **Bố cục → Chia tự động**:
two hosts appear side-by-side, three/four in 2×2. Columns and rows are also
available; tab mode is preserved. Select a tile header or video to route input
only to that Host after authorization and focus ACK. The activation click is
consumed. Closing one session rearranges survivors without recreating HWNDs.

No server166 update/configuration is needed for the layout UI. Existing server
session quotas still apply. No Internet upload or server deployment was done.

Physical tiled video, human control across tiles, throughput/FPS/latency,
mixed-DPI monitors, long soak and WinHTTP/WebIO Event retention remain
**UNVERIFIED**. UI snapshots use named synthetic sessions and blank HWNDs;
they do not demonstrate real remote desktop video. Four streams can increase
CPU/GPU/bandwidth demands. No new FPS or hardware-acceleration claim.

Unsigned Preview only; not commercial-release or universal Internet-readiness
qualification. See `docs/preview47-guide.txt` and
`artifacts/tiled-view-development-report.md` for details and changed files.
