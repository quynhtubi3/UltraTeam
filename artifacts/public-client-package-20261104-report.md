# Public-signaling desktop test package — 2026-11-04

Source checkpoint: 3d8ca91306a185445b275d579d09eab107da5ef7, clean when packaged.
User explicitly approved process-scoped ExecutionPolicy Bypass for the existing
packaging script. Executed one packaging process:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1 -SkipNativeBuild -ReleaseRoot <fresh-artifacts-directory> -ServiceProfile .tools/public-client-package-profile.json
```

The public profile contains only WSS URL, leaf SHA256 pin, development=false and
environment=production. No root, password, token, identity or private key is copied
from A. Existing release workflow now supports this opt-in public default and
rejects unknown fields/custom roots/development profiles. The app's pre-existing
ServiceProfile.Load reads it from the app directory only when no explicit saved
user profile exists; no media/native/IPC rewrite.

## Actual results

- Packaging process exit 0; self-contained win-x64 publication and Inno Setup
  6.7.3 installer compilation PASS. Native rebuild skipped because the previously
  built Release engine is unchanged; packaged engine hash matches tested binary.
- Regression suites executed by the release workflow: signaling 93/93, desktop
  36/36, CTest 12/12 PASS. Logs and full manifest retained in ignored release root.
- All manifest-listed published payload hashes rechecked PASS.
- Actual published app launched with a fresh diagnostic profile and NO per-user
  service configuration: UI online/awaiting requests, ready/no screen sharing,
  one native child and established public 443 connection. Auto-configuration PASS.
  App closed gracefully and its native child exited. No consent, capture, input,
  peer session or password output. This is a local idle-client smoke test only.
- dumpbin dependency check on the native engine lists Windows system DLLs only;
  no external MSVC redistributable import. Self-contained WPF includes .NET.
  Clean Windows N/KN/media feature and clean second-machine execution UNVERIFIED.
- Final Desktop ZIP extracted into a fresh verification directory, installer,
  public manifest and Vietnamese guide hashes match SHA256SUMS. No private files.
- Installer Authenticode status NotSigned, accurately recorded in manifest/guide.
- Effective PowerShell policy after packaging is Restricted; no persistent policy,
  firewall, trust-store, IIS or server configuration changes by this packaging.
- Public /ready after idle smoke: ready/persistent/stun-only, peers=1 (existing A).

## Operator handoff

Desktop archive: 3TView-CaiDat-MayKhac-20261104.zip, 46,144,472 bytes.
SHA256: 6DF8DE58E161A1520E796EA70E578F15C568CE062CC7E77CB535294B49EA59BA.
Contains 3TView-Setup.exe, HUONG-DAN-CAI-DAT.txt, release-manifest.json,
SHA256SUMS.txt. Also retained the same named uncompressed Desktop directory.
Installer bytes: 46,621,275; SHA256:
182B80449A7054AE70E44946624DC0ADF98D5C5CB13A5863D3221AFFD04C0D62.
This is the desktop client for B, not the server166 deployment package.

## Limitations

No real installation of this exact setup on B yet; new installer wizard,
SmartScreen, clean-machine install and physical different-network video remain
UNVERIFIED. Installer mechanics have historical isolated qualification, not a new
installation pass here. No TURN fallback, Internet FPS or visible latency claim.
Explicit saved user profiles survive upgrades and may need operator review if
they point at an old server. Same preview.3 application version; payload hash and
source commit distinguish this configured test package from earlier preview.3.
Current static leaf pin needs authenticated update on certificate renewal.
The generic preview preinstallation notice mentions signed bootstrap; this
particular test distribution uses the documented public default profile instead.
Commercial release remains gated. Inno compiler banner reports "Non-commercial
use only"; historical license wording is not relied on as commercial clearance
for this internal test package. No service/autostart or renewal was installed.
