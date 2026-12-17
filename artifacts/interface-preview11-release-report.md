# Interface preview.11 installer — 2026-11-05

Clean release source: `48d0708`, containing supplied 3TREMOTE WPF interface
adaptation `b3a3b91`. Application version `1.0.0-preview.11`, file version
`1.0.0.10`; assembly version and installer upgrade identity preserved.

Actual release workflow: `scripts/build-release.ps1`, using the existing public
service-profile input, run under the previously authorized single-process
ExecutionPolicy Bypass. Effective policy after packaging remains Restricted.

- Native Release build: PASS, 0 warnings/errors reported.
- Signaling: 115/115 PASS.
- Desktop: 53/53 PASS.
- CTest: 12/12 PASS.
- Self-contained Windows x64 publish: PASS.
- Inno Setup installer compilation: PASS.
- All manifest payload SHA256 values: independently checked PASS.
- Public client configuration: public WSS endpoint, development=false, only
  allowlisted public configuration fields. Release secret-material checks PASS.
- Desktop ZIP: reopened and all four entries verified byte-for-byte, including
  installer hash against release manifest. Contains installer, Vietnamese guide,
  public release manifest and SHA256SUMS.

Desktop deliverables:

- `3TView-Setup-preview11.exe` — directly runnable installer.
- `3TView-CaiDat-preview11.zip` — transferable package, 46,168,095 bytes.
  SHA256: `2A43337502F9879C1936C475B1FCE6DE909D6A54D3A819EB76E9B47362C989DD`.

This milestone did not install/upgrade the operator's application, change server,
firewall or certificate stores, or execute a physical remote session. The
installer remains unsigned Preview. Installation on another physical computer,
its performance, and the A-to-C suspended-session failure remain UNVERIFIED.
TURN/TLS fallback is not included; current transport still requires UDP.

UI rendering validation is documented separately in
`3tremote-ui-adaptation-report.md`. This is a UI and packaging delivery, not a
claim of new media/network performance or commercial release readiness.
