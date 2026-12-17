# 3TView ? Windows Server 166 signaling preparation

Date: 2026-11-04. Base source: b5a66bf. This is an operator deployment step,
not Internet-media qualification. No remote execution, IIS/firewall/trust changes
or public listener was performed by the agent.

## Operator evidence

Server 2019 x64, IP 123.30.158.166 assigned locally; TCP 8443 has no listener.
The operator obtained a public certificate for DNS 3tview.ezsoft.vn, valid
2026-11-04 10:10:09 through 2027-02-02 10:10:08 (operator-displayed local time).
Public leaf SHA256: EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A.
Public chain/hostname over an active signaling listener remains UNVERIFIED.
Never transfer the PFX or private config to a client machine.

## Focused implementation

The existing direct TLS listener delegated to RFC1918-only LanAddress.Binding,
which would reject this assigned public IPv4. Added default-false
allowPublicListener, without changing LAN provisioning. Explicit public mode
accepts a canonical unicast IPv4, rejects wildcard/loopback/link-local/multicast/
class-E addresses and cannot combine with reverse-proxy mode. It additionally
requires desktop enrollment, disabled legacy tokens, absolute persistent state
and the existing mandatory direct TLS certificate/password. No custom network
transport or media change. A missing/invalid field never selects a wildcard.

New operator files under deploy/windows:
- Prepare-Signaling166.ps1: fresh protected private directory, explicit PREPARE,
  read old PFX password locally via SecureString, pin/time verification, randomized
  password and AES256_SHA256 re-export through PFXData, read-back verification,
  restricted config/state, public endpoint metadata only. Original PFX/vault kept.
- START-SIGNALING166.cmd: explicit START-8443 prompt; starts existing Kestrel binary
  using protected config; no firewall, service, IIS, policy or trust installation.
- README-SERVER166-VI.md: ordered operator steps, secret/reuse/renewal limitations.

CertificatePassword is still plaintext in server.json per the existing loader;
only current operator SID and SYSTEM receive access to the private directory.
This is not a secret vault. Never publish this folder, place it under a web root
or send it back as diagnostics. The old leaked PFX/vault password also still needs
rotation in the original ACME workflow before long-term operation. Any reused
Administrator password must be rotated independently. No password is in the ZIP.

## Executed validation on A

- dotnet test server/ThreeTView.Signaling.Tests -c Release: **85/85 PASS**;
  20 new public-listener configuration cases, all previous 65 retained.
- dotnet test desktop/ThreeTView.Desktop.Tests -c Release: **36/36 PASS**.
- Native code unchanged; last native run at b5a66bf: 12/12 PASS, not rerun here.
- Self-contained win-x64 dotnet publish: PASS.
- Published exe actually launched locally with NOVA_SIGNAL_CONFIG removed:
  expected nonzero rejection with NOVA_SIGNAL_CONFIG is required; no listener.
  This is a startup guard check, not a successful server session.
- New PowerShell preparation and launcher payload: parser checks PASS.
  Full preparation script NOT executed on A or the remote server.
- Direct Windows PKI cmdlet exercise with a fresh one-hour fixture certificate:
  original PFX kept, export AES256_SHA256, read, re-export AES256_SHA256 with another
  password, read and compare leaf identity; old password rejected. PASS. No OS
  certificate-store import. The first fixture attempt failed before export due
  to a PowerShell read-only KeySize assignment; corrected to RSACng(2048) and the
  complete roundtrip passed. No production certificate was involved.
- Package scan rejects private key/PFX/config files. Build hash manifest supplied.

Raw TRX/fixture results: ignored artifacts/desktop/public-server-20261104.
Build/startup/package files: ignored artifacts/release-3tview/server166-*.
No .ps1 execution-policy bypass was used. No permission policy changed.

## Delivery and gates

ZIP: 3TView-Server166-Signaling-20261104.zip on Desktop. The per-file manifest
identifies the source checkpoint, payload hashes, pin and scope. It includes
self-contained server runtime, scripts, instructions and notices; no credentials,
private keys or developer profiles. Next action is COPY + HASH + EXTRACT ONLY,
then stop for operator results. Approval for preparation/startup/firewall remains
separate; helper prompts are not authorization to open the firewall automatically.

This is SIGNALING ONLY. No TURN server, public relay allocation, active HTTPS/WSS,
physical two-network video, resource-retention, signed release or unattended
service gate is closed. The operator must execute actual Server 2019 startup,
public TLS chain/hostname/pin/WSS checks, explicit host approval and later TURN
qualification. Preserve all existing IIS bindings and scheduled ACME jobs.

API verification:
https://learn.microsoft.com/en-us/powershell/module/pki/export-pfxcertificate?view=windowsserver2019-ps
https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md
