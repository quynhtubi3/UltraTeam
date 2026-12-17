# Server 166 ? isolated IIS proxy 443 preparation

2026-11-04. Operator requested a simpler path without provider-account access.
The shared QLVC application declares netcoreapp3.1; do not upgrade ANCM/Hosting
Bundle or edit that application. A signed Microsoft ARR + URL Rewrite reverse
proxy is prepared instead. No remote installation/configuration has been run.

## Prepared artifacts

- deploy/windows/Setup-IIS443.ps1: default plan-only; -Apply + SETUP-443 needed
  before mutation. Refuses wrong server/IP, non-admin/32-bit shell, existing target,
  conflicting site/pool/SNI/port, shared IIS config or existing proxy modules.
- Microsoft x64 URL Rewrite 2.1 and ARR 3 MSI payloads, official IIS download links,
  SHA256 and valid Microsoft Authenticode signatures checked. Neither was executed.
- deploy/windows/proxy.web.config: fixed loopback upstream, hostname+HTTPS
  conditions, explicit endpoint allowlist, overwrite forwarded headers using IIS
  REMOTE_ADDR, deny other paths, cache disabled and request body limit 64 KiB.
- deploy/windows/TlsPinCheck.cs: normal chain/name validation plus SHA256 pin,
  authenticated/encrypted TLS1.2 with revocation checking; no accept-all callback.
- deploy/windows/Run-IIS443.ps1: only starts/stops the new owned site/backend;
  checks loopback listener PID/image, never stops old IIS sites or the 8443 process.
- CMD entry point + Vietnamese guide. No private config, PFX/password, test token,
  source checkout or Hosting Bundle is included in the ZIP.

The apply path backs up IIS config, installs WebSocket/Rewrite/ARR without
requesting reboot/IIS reset, stops on restart-required/nonzero exits, compares
old-site metadata/bindings/certificate maps/pool settings and existing ANCM hash,
imports only the 3TView TLS identity to LocalMachine/My, and creates a new SNI
site/app pool. It does not add a CA to Root, modify firewall or overwrite files.
The DLL hash/invariants do not prove zero interruption or old-app functionality:
shared extension/feature installation may affect live requests. Operator consent
and business checks remain necessary; /norestart is not a zero-downtime promise.

New backend: existing server binary, only 127.0.0.1:18081, strict localhost proxy
trust, enrollment, no legacy credentials, separate private state/config to avoid
concurrent writers with the existing 8443 server. No TLS secret is needed in the
proxy backend config; original PFX/config and console remain untouched. Local
privileged processes on this same server remain part of the proxy trust boundary.
The pool receives only webroot read and root traversal; private inherits no pool
rights. Failure stops only the new owned site/backend, leaves files/logs/backup for
review, never globally restores/uninstalls modules or deletes customer files.
A partial setup is not blindly retried. No unattended Windows service or autostart
is installed. Default site ServerAutoStart=false; use the scoped run helper after
operator review, not repeated setup. Certificate renewal/pin rotation is separate.

Local post-apply gates are actual backend PID/health, normal TLS chain/name + pin,
HTTPS health and real RFC6455 upgrade 101 with matching Sec-WebSocket-Accept.
The upgrade diagnostic deliberately sends no registration/credentials; it is not
an authorized session, host consent, video or media-transport acceptance test.
Public testing from A must still follow operator startup.

## Executed checks on A

- Microsoft Authenticode Valid on both MSI payloads; recorded SHA256:
  rewrite_amd64_en-US.msi:
  37342FF2F585F263F34F48E9DE59EB1051D61015A8E967DBDE4075716230A32A
  requestRouter_amd64.msi:
  FB61FDB7101795A34D5129CB37EEE43AB675C7ED76BA3A3B23B039D8C90C2A4B
- Both PowerShell scripts parse; command audit rejects policy/firewall changes,
  broad deletion, IIS reset and stop/restart-service commands.
- Proxy XML parse + fixed upstream/host/TLS/header/deny/cache/body-limit assertions.
- C# helper compiled with actual Windows PowerShell Add-Type; six policy fixtures:
  matching pin+None, reject bad chain, bad name, absent cert, wrong pin, null cert.
  These fixtures do NOT validate a production certificate/network handshake.
- Read-only Microsoft.Web.Administration reflection/binding-property access on A;
  no CommitChanges, installer, certificate import or feature install on A.
- Fresh non-production ACL fixtures: private directory does not inherit site-reader
  access. An initial Set-Acl approach failed SeSecurityPrivilege; corrected to
  Access-only DirectorySecurity APIs, retested PASS. No production ACL changed.
- Read-only MSI table inspection did not yield a usable service-control guarantee;
  do not claim that installer internals cannot interrupt IIS. No MSI admin-install
  or executable installation action was used to inspect the payloads.

Full setup/rollback/module/SNI/ARR/WebSocket on Server2019: UNVERIFIED, pending
operator execution. Actual temporary backend process cleanup/ACL against virtual
pool identity: UNVERIFIED beyond API/fixture checks. Public TLS/WSS from A: not
executed for the new site yet. No new media or performance claims. Existing
application source is unchanged (last native 12/12, desktop 36/36, signaling 85/85;
not rerun for deployment-only files). Installer/core version compatibility of the
actual old shared server still needs operational testing.

The resulting ZIP is for operator deployment only, not a signed commercial build.
It bypasses the need for external inbound 8443 for SIGNALING, not the need for
actual STUN/TURN/media NAT traversal. TURN remains absent; Internet desktop video,
physical two-network testing, release signing and long-duration resource gates
remain UNVERIFIED. Old unsupported runtime security remains the server owner's
separate maintenance obligation; this deployment does not patch QLVC implicitly.

Sources:
https://www.iis.net/downloads/microsoft/url-rewrite
https://www.iis.net/downloads/microsoft/application-request-routing
https://learn.microsoft.com/en-us/iis/extensions/url-rewrite-module/reverse-proxy-with-url-rewrite-v2-and-application-request-routing


## Operator apply incident and recovery

The operator applied the original 1e7e59e package. WebSockets and both signed MSIs
installed, new site/pool/private backend were created, and backend PID/health
checks passed. The legacy metadata guard then failed BEFORE starting the new
site; catch stopped that site and killed its newly started backend. No global
IIS restart/restore/uninstall was run.

The first inspector incorrectly wrapped ConvertFrom-Json with @() under Windows
PowerShell 5.1, yielding a nested array and merging all sites into one comparison.
Reproduced locally: wrapped count 1 versus direct count 2 for a two-record fixture.
Corrected to direct assignment. Its state mismatch was consequently not evidence
of a changed site state. However, the operator's binding output independently
showed a REAL missing legacy fallback SSL mapping: both non-SNI 443 bindings of
Default Web Site lost certificate/store metadata. Before: Base64 certificate
ugxgEgJc1OcszVsxJyfruqyVccs=, My. After: empty/empty. 98 and 84 maps remained.

The original setup assigned CertificateHash/CertificateStoreName on a pending
new SNI binding. This is treated as unsafe on the target IIS. Source now commits
only the SNI binding and uses explicit netsh hostnameport certificate registration,
with an immediate legacy invariant check. This revised fresh-apply path has NOT
been applied/tested on the server; do not rerun the old installer package.

The operator restored ONLY the missing 0.0.0.0:443 HTTP.sys map using the original
certificate BA0C6012025CD4E72CCD5B312727EBBAAC9571CB in My, IIS application GUID,
without deleting existing SSL entries or restarting IIS. Actual netsh success
and displayed hash confirmed. The baseline had not captured every HTTP.sys SSL
policy field; exact original optional policy settings cannot be asserted from
that metadata alone. Existing-site comparison/business verification is required.
After restoration, the agent's curl from A to https://ezsoft.vn (resolved directly
to .166, normal certificate validation, no proxy, response body discarded)
returned HTTP 200 and exit 0. This confirms that endpoint recovery, not all
business functionality of the five sites. New 3TView site/backend remain stopped
pending corrected legacy comparison and separate resume verification. No TURN
or Internet-media acceptance is closed.


## Subsequent scoped resume and locked-section diagnosis

Corrected inspector on the server reports CHANGED_FIELDS=0 with matching legacy
site order. Operator ran the existing scoped Run-IIS443 helper (no reinstall),
which started the separate backend/site and passed its local TLS/pin probe.
Agent A independently verified public chain+hostname+SHA256 pin with TlsPinCheck
and confirmed ezsoft.vn HTTP 200. However 3TView /health returned IIS HTTP 500;
Run's startup message is NOT a health/WSS/session qualification result.
Operator localhost HTTPS detailed error identifies HTTP 500.19, WebSocketModule,
BeginRequest, 0x80070021: the distributed webSocket override is locked at parent.
The offending webroot section was generated by this toolkit.

Source removes only the distributed webSocket element and sets enabled=true
through applicationHost.config scoped to the new site, as Microsoft's documented
per-site administrative method. It does not unlock the section globally or edit
old sites/bindings. Parser PASS; a copy of the original XML was patched in a
fresh local fixture and reloaded, confirming locked element removal and unchanged
rewrite policy. Actual operator application and public HTTP/WSS recheck are still
pending at this checkpoint. No restart, installer retry or OS trust change ran.

## Public signaling verification after scoped fix (2026-11-04)

The operator removed only the locked webSocket node, retained a private backup,
and enabled WebSockets in applicationHost.config for 3TView-Signaling443 only.
The corrected legacy inspector again returned CHANGED_FIELDS=0. Operator local
HTTPS /health returned HTTP 200 with service ThreeTView signaling, protocol 2.

Actual independent checks from Computer A subsequently passed:
- Normal public TLS chain, hostname and configured SHA256 leaf pin verification
  using TlsPinCheck (no certificate validation bypass).
- Public https://3tview.ezsoft.vn/health HTTP 200.
- Public /ws HTTP 101 upgrade with a verified Sec-WebSocket-Accept for a fresh
  request key. The diagnostic sent no credentials or registration; its bounded
  curl timeout waiting for subsequent WebSocket traffic is expected.
- /ready returned status=ready, persistence=persistent, ice=disabled, peers=1.

Published the existing WPF application self-contained win-x64 successfully in a
fresh ignored diagnostic directory. Its native engine hash matches the existing
validated Release engine. Backed up A's public service profile, preserved existing
DPAPI device identity bytes, and configured wss://3tview.ezsoft.vn/ws with normal
public TLS and leaf pin
EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A.
The visible application registered successfully: UI reports online and awaiting
requests, with a masked temporary password and one native child connected to
the public endpoint on TCP 443. No host approval or desktop capture was started.
A separate Desktop shortcut points to this diagnostic publication; existing
distributed installer/ZIP packages were not replaced.

These checks qualify public signaling reachability and one real application
registration only. TURN is not configured. Paired authenticated video, different
network/NAT traversal, relay selection, performance and revocation remain
UNVERIFIED. Backend service/autostart and certificate renewal are not installed
by this verification. Existing-site metadata equality and an endpoint HTTP 200
do not prove all legacy business workflows unaffected.
