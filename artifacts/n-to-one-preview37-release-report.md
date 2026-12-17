# Preview.37 N:1 delivery — 2026-11-12

Source commit: `cd617d967b1d43f9b9f9939e5d5c439d1b1fb7b5`.
Recovery checkpoints: `79533c4` (before N:1) and `64ae8b5` (initial source).

The attended local run `desktop/e2e-20261112-143302` passed four real H.264
desktop streams, separate Viewer disconnect, Host revocation and zero applied
input. The operator visually confirmed all four windows. See
[development evidence and limits](n-to-one-development-report.md).

Release packaging ran all suites again: signaling **154/154**, desktop
**153/153**, native **19/19** PASS. Self-contained Windows x64 desktop and server
published successfully. Installer and portable built successfully; installer is
an **unsigned preview**, not a signed commercial release. Installer installation
and physical multi-computer N:1 were not executed by this packaging check.

Desktop delivery files:

| File | Bytes | SHA256 |
| --- | ---: | --- |
| 3TView-Setup-preview37.exe | 45849633 | A22B1E321AB4285C4512BF63BD888E398B8EB8A720C55EFF3B1BEF7BC85BC6D0 |
| 3TView-Portable-preview37.zip | 61355964 | 1F2A6E38BB01404526414352795E88820EDF801BED8438AB6DA49EBB72333EBC |
| 3TView-CapNhat-N1-preview37.zip | 50289862 | FE5EE8C413B3D926A7B50ED5C50C272BD7ED6F70ED5B0F39AEBEDE535CA2CD9D |

`3TView-preview37-HUONG-DAN.txt` is beside those files on Desktop. The server ZIP
contains two root directories, `3TView-Server166-preview37` and
`3TView-UpdateN1-preview37`, intended for extraction into `C:\` on server 166.
The updater defaults to plan-only; application requires a separate `-Apply`
wrapper and manual `UPDATE-N1`. It verifies its manifest and the owned loopback
backend, preserves a quiesced backup, and changes only the backend binary and
quotas 4/4. Existing session duration, credentials, TLS/IIS/firewall/trust and
service/task configuration are preserved.

Server manifest SHA256:
`C70EFFAD82E424CED97D01E2AEE512CE27335215CB3DCC372D6F1EEC1B83571C`.

Executed package checks: SHA256 of delivered copies; ZIP CRC integrity; every
server payload hash; manifest hash embedded in both command wrappers; no server
private config/token/PFX/key files; client packaged public endpoint/profile;
server ProductVersion preview.37; packaged server `--validate-config` with the
local protected N:1 fixture (no listener). Updater syntax/quota-preservation
checks also passed offline. No server 166 deployment was executed.

Local common overlap window: 17.323603 seconds, four 1080p software encoders,
21.65–22.40 presented FPS per Viewer. Combined 29 fixture processes averaged
51.08% CPU and peaked at 1509.05 MiB private bytes on i7-2600/15.89 GiB RAM.
Presentation spikes remain; 30 FPS, hardware codec execution, long resource
stability, physical N:1 control and Internet N:1 remain UNVERIFIED.

Reproduce desktop packaging from the source checkpoint:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1 -ServiceProfile .tools/public-client-package-profile.json
```

The process-only policy exception was explicitly authorized for packaging; no
persistent policy, trust-store or firewall change was made. The public profile
contains only the existing public WSS URL and independently checked certificate
pin. Provisioning credentials and raw test workspaces remain excluded from Git
and all delivered packages.
