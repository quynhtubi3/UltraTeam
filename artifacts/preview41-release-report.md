# preview.41 export — 2026-11-18

Source: `077fb2ba83d0` (version checkpoint after compact chat `c71751f`).
Built with existing `scripts/build-release.ps1` in detached clean worktree
`.tools/release41-clean`, shared tools/native build through reviewed junctions.
Native Release rebuilt after version bump. No `-AllowDirty` or `-SkipTests`.
`-SkipNativeBuild` used only because the native build had just completed separately.
Existing dirty local runner and `artifacts/release40/` preserved.

Output root: `artifacts/release/preview41-20261118/3TView-1.0.0-preview.41/`.
Manifest records `sourceDirty=false`, server 233, Desktop 185, native 25 PASS.
WPF/native file versions: 1.0.0.41; product versions: 1.0.0-preview.41.
Installer numeric product/file version 1.0.0.41 (Inno metadata requirement).
Self-contained win-x64 WPF/native, Inno Setup completed successfully.

Exported to `C:/Users/ABC/Desktop/` without replacing previous packages:

| File | SHA256 |
|---|---|
| `3TView-Setup-preview41.exe` | `9C36862397FCC0C455B020288F49AC1BB4A41A2A1F00762673620117091FD5BF` |
| `3TView-Portable-preview41.zip` | `DBE51FED178B73A6B6025EF293883709C57831800E02340C5C87119B5DC28B0B` |
| `3TView-HuongDan-preview41.txt` | `678C24F3D69EDFDDD208FD7F9C50EC1FDB316443F58054E56D1910C3144657CB` |

`3TView-SHA256-preview41.txt` accompanies them. Export helper:
`scripts/package-compact-chat41.py <release-directory>`; it refuses overwrites,
verifies all 257 manifest payload files and every ZIP member/CRC, then checks
artifact hashes again after copying. No private certificate/key, DPAPI identity,
TURN API token, host/viewer/server config or test executable is shipped.

Public default profile: `wss://3tview.ezsoft.vn/ws`, production, development=false.
Normal SslStream TLS chain/hostname/revocation validation and leaf pin comparison
against the previously verified public profile succeeded before packaging.
No credentials sent during that check. Existing user-specific profiles still
take precedence, including any old LAN configuration; no silent migration.

Build invocation (process-only Bypass under the existing packaging authorization):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File .tools/release41-clean/scripts/build-release.ps1 `
  -ReleaseRoot C:/Users/ABC/Desktop/UltraTeam/artifacts/release/preview41-20261118 `
  -ServiceProfile C:/Users/ABC/Desktop/UltraTeam/.tools/service-profile-preview41.json `
  -SkipNativeBuild
```

No installation, current-app replacement, server166 change, firewall/trust-store
change, actual Host approval or desktop session performed by this packaging task.
The installer remains unsigned Preview; installer install/uninstall and physical
multi-machine chat/file/performance acceptance for this package remain UNVERIFIED.
See `compact-chat-report.md` for detailed local qualification and open gates.
