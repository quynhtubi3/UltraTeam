# Preview.4 relay client rollout

Recovery source 2c8bd53; release source 9348e7acb35b8c74819af5dd2e4fc50a55333921,
tag 3tview-preview.4. App 1.0.0-preview.4, file 1.0.0.3, stable assembly 1.0.0.0
and owner IPC v2. Version/manifest invariants passed release checks.

Operator confirmed CLOUDFLARE_BACKEND_READY after real issuance, then corrected
legacy IIS inspector CHANGED_FIELDS=0 with the same five-site order. This does
not prove business workflows of every old site or real video. No further server
configuration, billing, key, firewall or certificate changes by this rollout.

## Actual builds and checks

- Native Release build PASS, resource file regenerated from version.props.
- Existing build-release.ps1 executed for a fresh root with explicit public
  ServiceProfile and SkipNativeBuild. Process-scoped policy only as previously
  authorized; effective policy remains Restricted afterward.
- Release workflow reran signaling 115/115, desktop 39/39, native CTest 12/12 PASS.
- Self-contained WPF win-x64 publication and Inno Setup 6.7.3 compilation PASS.
  Unsigned internal test installer, no new commercial license clearance.
- Published payload hashes checked before copying; final archive extracted into
  a fresh directory and its installer/guide/manifest hashes matched SHA256SUMS.

## A update

The known diagnostic application had no native child. Normal CloseMainWindow
and UI Automation WindowPattern.Close did not terminate it; original files were
not overwritten at that failure. Backed up all existing files corresponding to
the new owned payload into a fresh ignored recovery directory, with hashes.
Confirmed exact PID/image and no native child again, stopped ONLY that idle
3TView process, then replaced only manifest-listed application files. No delete,
unrelated process stop or user-data rewrite. The old shutdown failure is an
unresolved investigation/release gate, not reported fixed in preview.4.

Updated all owned WPF/native payload together in the SAME diagnostic directory,
verified every copied hash, and started visible A. Existing identity.dpapi and
per-user service-profile.json hashes unchanged. App and native file versions both
1.0.0.3. UI reports online/awaiting request; public /ready reports
ready/persistent/cloudflare-udp, peers=1. No capture/host approval/input automated.
The executable path matches the previously approved A firewall rule; no rule
was broadened or recreated. User profile remains in legacy NovaRemote location
under the existing compatibility rules. Owned test shortcut keeps same target.

## B handoff

Desktop 3TView-CaiDat-Relay-preview4.zip, 46,143,622 bytes.
SHA256: 6514B64FC33C42B2FB16A612404F5F153FB6FA33596A65C16E07B19C508AF9ED.
Installer SHA256: C95B9AA5141B3EB661A6C10EA0501B3B99E73442384543B7D4490AFFAF2657FF.
Contains setup, short B update guide, public release manifest and checksums.
No production token/key/PFX/device identity. Existing named installer AppId and
per-user path retained; B should close app and install into same location without
uninstalling or deleting data. B-specific old firewall helper is hash-pinned to
preview.3 and must not be rerun on preview.4. A path-based Windows rule continues
to refer to the same image path after normal same-location replacement; this is
not proof of all network policies permitting UDP. Keep the existing Ethernet/
Public B test interface rather than changing NIC while comparing conditions.

B installation, paired matching versions, actual relay candidate selection,
H.264 presentation, revocation/reconnect, paired metrics, long-duration resources
and Internet acceptance remain UNVERIFIED. API issuance and idle A registration
are not substitutes. No new FPS, latency, acceleration or leak-free claims.
