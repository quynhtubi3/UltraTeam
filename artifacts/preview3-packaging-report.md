# 3TView preview.3 — packaging and data preservation

Date: 2026-11-04. Base: `2b5352d`. No remote server was accessed or modified.

## Confirmed defects and fixes

1. `scripts/publish-desktop.ps1` still hashed `ThreeTView.dll` after the assembly
   became `3TView.dll`. Corrected the filename and stale diagnostic wording.
2. `[InstallDelete]` recursively removed `{app}` before writing new payload files.
   This could remove unrelated files placed in an installation directory, including
   a custom `/DIR` location. Removed that broad deletion; ordinary payload file
   replacement and the installer's owned-file uninstall tracking remain in use.
3. CMake did not watch `version.props`: an incremental build after a version-only
   change still produced native version 1.0.0.1/preview.2. Added the file to
   `CMAKE_CONFIGURE_DEPENDS`; rebuilt executable reports 1.0.0.2/preview.3 and
   generate.stamp.depend now lists version.props.
4. Corrected Windows firewall guidance that mentioned unsupported TURN TCP/TLS.
   The installed libjuice transport still supports TURN UDP only.
5. The UI's AppInfo.FileVersion used assembly version (1.0.0.0) instead of file
   version (1.0.0.2). Read AssemblyFileVersionAttribute and extend the existing
   version contract test so the displayed diagnostic value matches the binary.

Version: 1.0.0-preview.3; file version 1.0.0.2; assembly version remains 1.0.0.0.
Production installer AppId is unchanged. A preprocessor override allows the test
installer to register under a newly generated identity instead of the real product.

## Actual installer qualification

Ran on Windows 10 x64 with the existing Inno Setup 6.7.3 compiler. Both test
installers used a unique fixture AppId and product/group name. Legacy source was
exported from e317c73 and changed only for fixture isolation; its payload came
from the preserved preview.1 package. The new installer used preview.3 payload.

- Legacy install: exit 0, isolated uninstall registry key verified.
- Started installed NovaRemote with a fresh diagnostic profile. It created a real
  DPAPI identity, initialized its device ID, and closed normally with exit 0.
- Created two unowned fixture files: one at the application root, one nested.
- Upgrade to 3TView: exit 0; both unowned file hashes and identity hash unchanged.
- Started installed 3TView with the same profile: same device ID; close exit 0;
  DPAPI bytes remained unchanged.
- Reinstall preview.3: exit 0; both unowned files and profile preserved.
- Silent uninstall: exit 0; owned 3TView.exe and test uninstall key removed, both
  unowned files and profile preserved.
- Real product uninstall-registry snapshot unchanged throughout.

All setup invocations used `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOICONS`,
an explicit fresh fixture `/DIR`, and individual `/LOG` paths. Uninstall used
`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG`. No automatic application launch,
capture, input injection, reboot, service, firewall or trust-store change was
part of this qualification. Test logs and private fixture identity stay under
ignored `.tools/installer-q-*`; a scalar summary is under ignored
`artifacts/release-3tview/preview3/installer-qualification.json`.

## Reproduce safely

1. Export legacy source with `git archive e317c73` into a fresh fixture directory.
2. Compile its installer with the preserved legacy payload and a new fixture
   AppId. Never install a fixture using the production AppId.
3. Build native and publish current desktop self-contained win-x64.
4. Compile `installer/3TView.iss` with `/DInstallerAppId` set to the SAME fixture
   identity, a distinct `/DProductName`, current `/DStageDir` and `/DOutputDir`.
5. Run install -> create diagnostic identity/unowned sentinels -> upgrade ->
   compare hashes/device ID -> reinstall -> compare -> uninstall -> compare.
6. Verify the real product registration was not changed. Keep logs; do not clean
   arbitrary application or user directories.

This proves the exercised local ownership/identity behavior, not every historical
upgrade path, interactive installer wizard, shortcut migration or physical-machine
media behavior. Physical LAN/Internet, actual TURN, signing and sustained resource
retention remain separate open gates. No FPS or visible-display measurement was
made in this milestone.

## Regression results and script limits

- `dotnet test desktop/ThreeTView.Desktop.Tests -c Release`: 33/33 PASS.
- `dotnet test server/ThreeTView.Signaling.Tests -c Release`: 65/65 PASS.
- `ctest --test-dir build/network -C Release --output-on-failure`: 11/11 PASS.
- Publish helper PowerShell parser: PASS. The corrected 3TView.dll hash target
  exists in the published folder and can be hashed successfully.
- Self-contained desktop publish: PASS, native and desktop report version 1.0.0.2.
- `git diff --check`: PASS, apart from ordinary CRLF conversion notices.

PowerShell script files were not invoked with ExecutionPolicy Bypass; the existing
policy was left alone. Build/publish/test/installer operations were executed via
direct commands. No claim is made that an end-to-end .ps1 launch was exercised.
