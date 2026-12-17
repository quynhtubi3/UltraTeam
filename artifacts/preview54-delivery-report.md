# Preview54 delivery — 2026-11-25

Shipping source: `ffa9c3faef7f5acf46c9e3765e28821d645288d9`, tag
`3tview-preview54-release-source`. Recovery: `3tview-before-ui54-c70102d`.
Packaged in the detached clean `.tools/release54-release` worktree.
Application1.0.0-preview.54, file1.0.0.54, sourceDirty=false.

Earlier internal54 candidates at020222b,19af5e6 andf70630f were NOT exported to
Desktop. Their logs/packages remain under distinct internal release roots;
only the above shipping source is represented by the Desktop files below.
See [development report](preview54-development-report.md) for implementation,
build-tool recovery, intermediate failures and validation scope.

## Exported artifacts

| Desktop file | Bytes | SHA256 |
|---|---:|---|
|3TView-Setup-preview54.exe|45908451|09E93C51A35E90CF489E22018E5128992A0383E0327F878A6DCEF450002D229A|
|3TView-Portable-preview54.zip|61438147|154D2764D2B5FE86DD9A80CF7B1A31E1113648A182982F5B202199081C135826|

Also `3TView-HuongDan-preview54.txt` (SHA256
`1A8DD1AEC98583A1A864BC1BB653ED558979149A14C91D75AA7EF68999D9E67B`) and
`3TView-SHA256-preview54.txt`. No old Desktop artifact overwritten.

## Actual final checks

- Signaling242/242, Desktop233/233 and native25/25 PASS in the clean shipping
  packaging run, no skipped suite. Desktop54s, signaling52s, native30.86s.
- Native network contracts785 checks passed, including optional name bounds,
  UTF-8, control characters, exact session and nonce rejection.
- Win-x64 self-contained publish and Inno installer compile PASS. Unsigned
  preview; this run did not install on another physical computer.
-257 payload sizes/SHA256 values, all ZIP member hashes and ZIP integrity
  verified. DPAPI/private config/key/token exclusions PASS. Only the public
  production profile for `wss://3tview.ezsoft.vn/ws` is bundled.
- Packaged native engine exactly matches the tested build:
  `C9EE84B747E9DD49584B7818AEDACCA67E6CE5C9E88DC62FC0B6EE39451C02E0`.
- Main-window and chat light/dark images inspected. Synthetic WPF controls
  exercised by routed mouse selection, not only SelectedItem assignment.
  Compact tab22×56 DIP; per-recipient X invokes its own command; header close
  only collapses. Stop sharing remains available on the main window.
- Contracts verify remembered PIN persistence/bounds/corruption/clear, successful
  presentation before remembering, report exclusion, no paste autoconnect with
  Connect enabled, no history autoconnect, peer-name reset on reused slots,
  isolated primary stop, input fencing before UI/history and global-stop wait
  for retiring workers. Fixtures never enable a real Host or call OS input.

Logs/manifests:
`artifacts/release/preview54-release-20261125/3TView-1.0.0-preview.54/`.
UI/test fixtures and screenshots: `artifacts/desktop/preview54-tests/`,
`artifacts/desktop/floating-ui/`, `artifacts/desktop/compact-chat-*`.

## Reproduce packaging

Use NEW destinations to reproduce; the exporter refuses to overwrite Desktop.
Native configuration/build commands are in the development report. The existing
process-only packaging Bypass authorization was used, with no policy change.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .tools/release54-release/scripts/build-release.ps1 -ReleaseRoot C:/Users/ABC/Desktop/UltraTeam/artifacts/release/preview54-release-20261125 -ServiceProfile C:/Users/ABC/Desktop/UltraTeam/.tools/service-profile-preview42.json -SkipNativeBuild
& C:/Python314/python.exe scripts/package-desktop-ui54.py artifacts/release/preview54-release-20261125/3TView-1.0.0-preview.54
```

## Operator notes and limits

Update BOTH clients, keeping engine and WPF together. No166 update is needed
for this UI/name telemetry change. Old history has no password to recover;
enter it once and complete a successful54 session before it can be restored.
Remote password rotation invalidates the remembered value. Selection/paste
never submits it automatically. Clearing history clears saved PINs. The vault
is CurrentUser-DPAPI protected, not a defense against same-user malware.

Peer names are advisory and shown with ID, never authentication evidence.
Physical two-computer name/chat/X/control, repeated participant reconnect,
per-monitor DPI, latency/FPS, Internet/TURN and30+ minute soak are UNVERIFIED
for54. Prior owner-focus interruption and WinHTTP/WebIO retention remain OPEN.
No unlimited-duration, leak-free, hardware-acceleration or commercial-readiness
claim. No real Host approval/capture/input, server166, TURN token, IIS, firewall,
trust store, service, task or actual Host access-policy modification occurred.
Unrelated runner/release40/server evidence work was preserved.
