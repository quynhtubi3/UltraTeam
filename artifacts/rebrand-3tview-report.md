# 3TView branding checkpoint — 2026-11-03

Recovery: `3tview-before-rename-e317c73` -> `e317c73`.

Implemented product name 3TView, new typographic 3T icons, desktop/native executable
names, installer branding, version 1.0.0-preview.2 (file 1.0.0.1), valid C# project
and namespace names ThreeTView.*, build/test references, deployment template names
and current documentation. Existing historical artifacts/binaries are preserved.
No remote server, IIS, DNS, firewall or certificate-store modification was made.

ProfilePaths reuses an existing NovaRemote profile in place unless a 3TView profile
already exists. Tests verify legacy DPAPI identity remains the same device ID,
new installations use 3TView and an existing new profile is never overwritten.
The legacy DPAPI entropy, challenge/signature domains and profile mutex remain
stable for compatibility. Installer AppId remains stable for upgrade recognition.

## Executed

- Native Release build: PASS, 3TView.Network.exe and probe/test executables produced.
- WPF build: PASS, 3TView.exe produced, zero warnings/errors in build output.
- Signaling: 65/65 PASS under renamed projects/namespaces.
- Desktop: 33/33 PASS (29 existing plus four profile-compatibility regressions).
- CTest: 11/11 PASS, including GPU resource regression.
- PowerShell syntax: all 34 scripts parsed after preserving UTF-8 BOM for Windows
  PowerShell 5.1. Removing BOM during the initial mechanical rename caused parser
  errors in Vietnamese release text; restored BOM and rechecked successfully.
- All .csproj ProjectReference targets exist.
- bash -n on deployment/script .sh files: PASS (syntax only, not Linux execution).

Source paths/build instructions and intentional compatibility exceptions are
listed in RENAMING_3TVIEW_VI.md. Product rename does not claim physical two-machine
video/input tests, new FPS measurements, actual TURN service, hardware codec
qualification, Authenticode or a commercial-ready release. Full installer upgrade
and uninstall across the branding transition still require operator qualification.

## Packaged preview and handoff

Code checkpoint: `4e48379` (clean tree when publishing). Self-contained publish
and Inno Setup compilation PASS. Read-back product metadata is 3TView/file version
1.0.0.1 for desktop, native engine and installer. Packaged engine SHA256 equals
the tested native executable. No machine-specific profile/credential was bundled.

Actual UI smoke: launched packaged 3TView.exe with a fresh isolated diagnostic
profile; window title 3TView; status correctly indicated no configured service.
Loaded coreclr.dll came from the portable directory. Requested normal close;
process exited with code 0. No screen capture or session approval occurred.

Desktop handoff files:

- `3TView-Code-Va-HuongDan-20261103.zip`: tracked source from 4e48379 plus four
  handoff documents, 209 files verified against source hashes.
- `3TView-BoCai-Va-HuongDan-20261103.zip`: installer, Vietnamese guide and SHA256
  list, three files verified against original hashes.
- `3TView-BanGiao-SHA256.txt`: checksums of both ZIPs.

Existing NovaRemote ZIPs remain recovery artifacts. Installer upgrade, physical
A/B media/input and public infrastructure were not exercised by this packaging run.
