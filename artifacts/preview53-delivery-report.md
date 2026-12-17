# Preview53 delivery — 2026-11-25

Clean source: `e4d9f24f7bdfe9f200d62059e661a1ef6a340513`, recovery/release
tags `3tview-before-recent-multisession-ac0ff85` and `3tview-preview53-source`.
The release was packaged in the detached `.tools/release53-clean` worktree;
sourceDirty=false, product1.0.0-preview.53, file1.0.0.53.

See [development report](preview53-development-report.md) for exact changes,
failed intermediate stress runs and the unresolved physical interruption.

## Delivered to Desktop

| File | Bytes | SHA256 |
|---|---:|---|
| 3TView-Setup-preview53.exe |45905484|EA4A0E136DC5262ADFAC8DC1D96E7177B5FBC278719E07E986E40F5B9EFB7B5F|
| 3TView-Portable-preview53.zip |61433204|7C95C103378E5B375B17250A4B3200D738E2CD548375C3AE0D0698B5EEC8B7EB|

Also exported `3TView-HuongDan-preview53.txt` and
`3TView-SHA256-preview53.txt`. All export destinations were new; no52 artifact
was overwritten. The guide explains updating both endpoints, the10-partner
dropdown, credential clearing, existing local password-access consent and
collecting both endpoints' support reports after a failure.

## Actual final validation

- Signaling242/242 PASS, Desktop223/223 PASS, native25/25 PASS in clean release
  packaging, with no skipped suites. Native total34.15s; Desktop44s; server49s.
- Native build and self-contained win-x64 desktop publish PASS.
- Inno installer compile PASS. Installer and client remain unsigned previews;
  this run did not execute installation on another computer.
-257 manifest payload sizes/hashes and every portable ZIP member verified;
  ZIP integrity PASS. Forbidden private key/token/config exclusions PASS.
- Public production profile points to `wss://3tview.ezsoft.vn/ws`; it contains
  public TLS pin metadata only. No private root or development profile shipped.
- Packaged native engine exactly matches the tested binary:
  `456AE2E1B5BE4B4DDE3B9B90C9B369EC9E7726164A0E7BA3783927028A57F45C`.
- Real WPF controls exercised with synthetic metadata:10 rows, ordering,
  selection, cleared old PIN, combined paste, preservation of D's new PIN,
  restore of an existing session. Dark popup snapshot inspected; ID text is
  legible. No synthetic fixture enabled real Host password access or injected
  OS input. No real desktop session was started in this delivery run.
- Native fixed-deadline IPC fixtures now use an explicitly nonparallel xUnit
  collection.500 ON/OFF cycles passed, but this is not proof of product focus
  behavior under arbitrary UI/CPU/network contention. Earlier mixed-run EOF/
  timeout failures remain documented, not reclassified as physical fixes.

Logs and manifest:
`artifacts/release/preview53-20261125/3TView-1.0.0-preview.53/`
(`tests-server.log`, `tests-desktop.log`, `tests-native.log`,
`release-manifest.json`, `version.json`). Earlier test evidence is retained in
`artifacts/desktop/preview53-tests/`.

## Reproduce

Use a new worktree/release/export location rather than overwriting this release.
The existing operator authorization allowed Bypass only in the packaging
process; it did not change persistent execution policy.

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 4
powershell -NoProfile -ExecutionPolicy Bypass -File .tools/release53-clean/scripts/build-release.ps1 -ReleaseRoot C:/Users/ABC/Desktop/UltraTeam/artifacts/release/preview53-20261125 -ServiceProfile C:/Users/ABC/Desktop/UltraTeam/.tools/service-profile-preview42.json -SkipNativeBuild
& C:/Python314/python.exe scripts/package-recent-partners53.py artifacts/release/preview53-20261125/3TView-1.0.0-preview.53
```

No166 application/config/TURN secret, lease, IIS, firewall, trust store, service,
task or real Host setting was changed. Unrelated pre-existing runner/release40
work was preserved outside this source checkpoint.

## Still open

Original A→D failure reason and A→C session loss remain UNVERIFIED as fixed.
Latest A logs identify owner-focus/input-delivery-failed while video advances;
matching C/D and166 evidence is required to attribute the cause. No new FPS,
latency, leak-free or uninterrupted-duration claim is made. Known WinHTTP/WebIO
retention remains open. A→C plus A→D physical input, LAN/Internet/TURN and30+
minute dual-session soak must be run by the operator. Local UI/IPC tests cannot
close those gates. Password access still needs local Host opt-in and supported
authenticated server authorization; a client update alone cannot enable it.
