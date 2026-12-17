# Preview51 delivery — 2026-11-25

Source: `ebab7b605608edd532e6f544eab8633d0798d1ee`, recovery/release tag
`3tview-preview51-release-source`. Clean detached worktree
`.tools/release51-clean`, sourceDirty=false. Previous Qoder work preserved at
`3tview-before-preview51-input-cursor` (`a97a3a0`). Development findings and
unsuccessful intermediate tests: [development report](preview51-development-report.md).

## Delivered files on Desktop

| File | Bytes | SHA256 |
|---|---:|---|
| 3TView-Setup-preview51.exe | 45898987 | 0F24F88981F65176C315CD7B1F6CDDA6E5A29B1EFB2802A2AD51E7D9E3BD19C2 |
| 3TView-Portable-preview51.zip | 61429876 | 292F0F5541DBDD33C7B97BB3388A845AC10E9014F8D4EEF468F5763DB01E92D1 |

Also exported `3TView-HuongDan-preview51.txt` and `3TView-SHA256-preview51.txt`.
No prior package overwritten. Customer guide clarifies that view-only retains
the composited video cursor; the local cursor changes apply to granted control.
No server166 update needed for these client changes.

## Verification actually executed

| Check | Result |
|---|---|
| Original preview50 Desktop suite | 218/218 PASS |
| Added first-window/toolbar/video activation assertion before focus fix | FAIL; retained TRX |
| Revised video-focus-target UI fixture | PASS |
| Final clean-source Signaling suite | 241/241 PASS, 32 s |
| Final clean-source Desktop suite | 218/218 PASS, 31 s |
| Final native CTest suite | 25/25 PASS, 25.20 s |
| Native cursor standard shape round trips | 16/16 captured and reconstructed |
| Local ICE/DTLS/SCTP chat/file/cursor delivery | PASS after fixing boundary fixture |
| Application/native/installer version identity | preview.51 / file1.0.0.51 PASS |
| Native engine matches tested build hash | PASS |
| Manifest payload and ZIP content verification | 257 files PASS |
| Restricted public service-profile shape and private-file exclusions | PASS |
| Published self-contained application startup | correct version/source and online status PASS |
| Published startup smoke graceful exit | application and four sampled native children gone PASS |
| Payload hashes after startup | 257 unchanged PASS |

First packaging attempt stopped at chat_local_sctp rather than skipping it.
Receiver byte-budget validation rejected the old256x256 fixture payload; its
size and hash/hotspot assertions were aligned with the documented production
budget. A targeted rerun passed, then the complete final packaging pipeline ran
all suites again. No timeout or authorization limits were relaxed.

Startup used a fresh SID-restricted diagnostic profile with password access
explicitly false. Only AppVersion, AppBuildIdentity and ServerStatus UIAutomation
fields were read. No ID/PIN read, actual approval, desktop capture or input
injection was performed in that smoke run. The existing user's application and
profile were left running/unchanged. A four-child exit check is not a leak-free
or long-running resource-retention claim.

Native build retains existing scheduler numeric-conversion warnings; Desktop
tests retain the existing FocusBurstTests CS4014 fixture warning. No build errors
or failed/skipped final tests. Preview is unsigned.

## Exact commands

```powershell
.tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release --parallel 2
.tools/cmake/cmake/data/bin/ctest.exe --test-dir build/network -C Release -R '^(chat_local_sctp|cursor_contracts)$' --output-on-failure
.tools/dotnet10/dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo --filter 'FullyQualifiedName~SharingWindowTests' --logger 'trx;LogFileName=video-focus-target.trx' --results-directory artifacts/desktop/preview51-tests

powershell -NoProfile -ExecutionPolicy Bypass -File .tools/release51-clean/scripts/build-release.ps1 -ReleaseRoot C:/Users/ABC/Desktop/UltraTeam/artifacts/release/preview51-20261125-final -ServiceProfile C:/Users/ABC/Desktop/UltraTeam/.tools/service-profile-preview42.json -SkipNativeBuild
C:/Python314/python.exe scripts/package-input-cursor51.py artifacts/release/preview51-20261125-final/3TView-1.0.0-preview.51
```

Packaging Bypass was process-only under existing user authorization; no machine
policy change. Use a NEW release/export destination for reproduction; scripts
must not overwrite this delivered baseline. Build-release itself runs the full
Signaling, Desktop and CTest suites before publishing. Raw final logs are under
`artifacts/release/preview51-20261125-final/3TView-1.0.0-preview.51/tests-*.log`;
outer log `artifacts/release-build-preview51-final.log`.

## Remaining acceptance

The reproducible focus failure is fixed in local UI contracts. Original physical
first-session click failure, actual two-computer mouse/keyboard operation,
multi-monitor DPI appearance, Internet/TURN recovery, long sessions and latency
remain UNVERIFIED for51 pending the operator's paired run. No new FPS benchmark
or performance improvement percentage is claimed. Native held-input ownership,
cleanup poison, TLS/DTLS binding, approval/password policy, leases and revocation
were preserved. WinHTTP/WebIO Event retention remains a separate open issue.
No server166, IIS, firewall, trust-store, TURN secret, service or task changes.
