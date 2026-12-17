# Security

Renewable leases (preview.38 source): default `renewableSessions=false`.
Opt-in requires persistent product enrollment without legacy tokens, both peers
advertising sessionLeaseProtocol=1 and explicit manual Host duration consent.
Each lease remains 60..3600 seconds. A request alone never extends access: both
fresh authenticated connections must resume before old expiry. New generation,
nonce and peer/channel binding are mandatory. Ordinary resume retains expiry;
revocation and expiry remain terminal. Native remaining-time confirmation uses
a conservative monotonic request timestamp. No server 166 change is made here.


Session chat (preview.24): protocol-level view/control alone do not grant chat.
At the user's request, the desktop no longer has a separate checkbox: the two
manual approval buttons explicitly say viewing/control **plus chat** and submit
chatAllowed=true only on approval. Rejection submits false. The native/server
default remains deny without a grant and both peers must support chatProtocol=1.
This does not enable unattended access, pre-approval messaging or remote input
for view-only sessions. Readiness still requires an authenticated open channel. The
native engine requires the existing authenticated peer, an unexpired session,
the current nonce and monotonic message sequence. Owner IPC also requires the
current chat epoch. Resume rotates the nonce and discards old queued text;
revocation is terminal. Chat content is excluded from support diagnostics and
session history, displayed as plain text, and never interpreted as a path,
command, HTML or automatically opened hyperlink. No database is added. OS dumps
and paging remain outside the promise of no application transcript persistence.
Physical chat, Internet chat and performance qualification remain open.

Internet preparation: `INTERNET_TESTING_VI.md` and `scripts/run-internet.ps1`
require role-specific protected credentials, independently verified signaling
leaf pin, normal chain/hostname policy, and authenticated TURN. No public
deployment, firewall/router or OS trust-store modification is automatic. Native
validates ICE configuration before signaling/capture, rejects silently ignored
TURN transports on libjuice and omits credential-bearing URLs from diagnostics.
The supported build has TURN UDP only; UDP-blocked TCP/TLS fallback is not qualified.

Phase 2B adds explicit RFC1918 Kestrel binding and short-lived IP/DNS SAN
development certificates. Viewer delivery contains only its own token and public
certificates; server PFX/password and host credentials remain on A. Import uses
independently verified root/leaf SHA256 values and an allowlist with protected ACLs.
CA trust stays file-scoped, with full chain/hostname/EKU/validity plus pin checks
before credentials. Firewall scripts are plan-only unless the operator explicitly
applies and confirms exact peer/program/Private-profile rules. No trust store or
firewall changes were authorized for automatic execution. Continued unbounded
WinHTTP/WebIO Event retention is a commercial release blocker until resolved or
bounded by evidence. See [LAN_TESTING_VI.md](LAN_TESTING_VI.md).

Stabilization preserves TLS chain/hostname plus pin checks before credentials,
explicit host consent, fingerprint/nonce binding, view-only permission and terminal
revocation. New regressions cover revocation during resumption in deterministic
hub tests and over real TLS signaling. Optional self-process NT ownership
diagnostics never close observed OS/library handles and introduce no remote
diagnostic command channel. See [the stabilization report](artifacts/stabilization-report.md)
for unresolved resource retention and executed security checks; encryption alone
does not authenticate the intended peer or remove trust in the signaling service.

## Phase 2A implemented security boundary

Reliability update (protocol v2): a transient transport closure may suspend an already approved, unexpired view-only grant for at most 20 seconds. Media pauses; both current authenticated device connections must confirm its ID/nonce before the server rotates credentials and permits fresh peer/fingerprint negotiation. This retains original host consent and expiry; it does not authorize a new session. Explicit disconnect, expiration, protocol violations and lost server state remove the grant and cannot resume. Native retries are bounded and TLS chain/hostname/pin validation runs on every new signaling connection. Server heartbeats bound unobserved signaling loss; monotonic grant deadlines anchored before authorization requests and checked at RTP send gates prevent late resumption or delayed frames beyond the grant lifetime. A new session still requires the visible host approval action.

Old generation callbacks are retired before the next peer is created; nonce rotation rejects stale signaling. A temporarily closed ICE/DTLS path pauses first and waits briefly for authoritative revocation, preventing normal peer shutdown from racing into a resume loop. Receive repair uses normal encrypted transport; synthetic loss moved before SRTP so the existing cryptographic replay checks remain enabled. Reordering can cause redundant retransmissions which correctly trigger replay rejection; those warnings are not bypassed.

The native network executable is view-only and visibly launched. Each device authenticates to ASP.NET Core signaling using a cryptographically random provisioned token; the server stores SHA-256 token hashes and compares them in constant time. The server assigns the configured host/viewer role; clients cannot grant themselves a role. Secrets are file-based, never CLI credentials. Local provisioning protects the directory before writing tokens/PFX/password, uses a seven-day localhost certificate and discards the private local CA key. Device enrollment/revocation/token rotation and production credential storage are not yet product features.

WinHTTP requires `wss://`, rejects URL credentials, disables ambient Windows authentication/cookies/redirects, and sends device tokens only after certificate authentication. Normally WinHTTP verifies the OS-trusted chain, validity and hostname, then 3TView verifies the configured SHA-256 leaf pin. Local tests may configure `trustedRootFile`: only the initial anonymous TLS/WebSocket upgrade defers unknown-CA rejection; **before completing the upgrade or sending registration**, CryptoAPI builds an exclusive-root chain and requires server-auth EKU, validity, a complete trusted chain, zero chain trust errors, and `CERT_CHAIN_POLICY_SSL` with the actual URL hostname and no policy ignore flags. The leaf pin must also match. The private CA is scoped to that connection, never installed into a Windows trust store. Pin-only trust is not accepted. The local CA has no CRL service; production PKI/revocation and certificate/pin rotation procedures still need qualification.

No capture/encoder or peer negotiation starts until the pending host presses the visible **Approve view-only** button. UI decisions carry the displayed session generation, preventing stale approval clicks from approving another pending session. Default pending approval lasts 30 seconds; approved session credentials last 300 seconds. The server enforces participant membership, nonce, approval state, expiry, one offer/answer and immutable SHA-256 fingerprints per authorized connection generation. Authenticated clients cannot signal media for another session. Explicit disconnect, expiration, signaling loss or peer failure stops media; a new session requires fresh approval. Input/data command execution is absent; the data channel carries bounded diagnostics only.

libdatachannel verifies the remote DTLS certificate against the fingerprint delivered through authenticated signaling; the application additionally checks the connected fingerprint before consuming frames. The library owns DTLS/SRTP/SCTP cryptography. Its built-in Windows WebSocket path is disabled because the inspected backend did not provide the required certificate verification. Media encryption is never disabled to fix builds. The pinned 0.24.6 includes upstream's Mbed TLS DTLS fingerprint verification security fix. Both Mbed TLS and the consumer compile against the same DTLS-SRTP configuration.

**Trust assumption:** the signaling server and securely provisioned device configuration are trusted authorities for device identity and fingerprint/session binding. A compromised signaling server could substitute fingerprints; there is no independent out-of-band peer key verification. Therefore no end-to-end protection against a malicious signaling service is claimed. TURN carries encrypted media, but this repository has not qualified a deployed relay or claimed end-to-end security based solely on transport encryption.

Limits: 64 KiB signaling messages, bounded outgoing/incoming queues, IP handshake limiting, per-device message rate, participant/session limits, format bounds and candidate limits. Slow peers cannot accumulate unlimited signaling or kill the expiration timer by overflowing a revocation notification. Video queues/assembly and diagnostics have explicit bounds. These controls have tests but are not a complete DoS/fuzz/security assessment. Logs omit tokens, full SDP and PFX secrets. Artifact paths may contain private desktop imagery from explicitly enabled diagnostic readback; do not publish raw diagnostics without review.

Executed negative coverage: actual WinHTTP rejects wrong pin, unknown public trust, wrong hostname, wrong private root and invalid token; real TLS service tests reject pre-approval format, wrong session nonce and expired credentials. Managed contracts also cover identity/role/membership, denial, disconnect, stale session and fingerprint reuse. Physical peer substitution/TURN, malformed media fuzzing, pin rotation, production enrollment, prolonged abuse and secure release/update remain unverified. See [network instructions](NETWORK_WINDOWS.md) and [test report](artifacts/phase2a-report.md).

## Preserved Phase 1 diagnostic boundary

The current executable is an explicitly launched local capture/codec diagnostic with a visible window and console, Esc/close cancellation, no listener, no remote input and no remote command facility. It captures the selected ordinary interactive desktop through documented APIs. It must fail rather than bypass protected content, UAC or secure desktop boundaries. It needs no elevation. Capture stops when the bounded run finishes or is cancelled; OS/driver calls may delay cancellation.

CSV logs contain timings and frame metadata. `--verify-content` explicitly writes one actual decoded desktop BMP, which may include private information. Do not upload these artifacts automatically. Artifacts are local developer diagnostics, not a remote recording feature. Do not use crash dumps or logs to retain credentials or desktop pixels by default.

Review hardening: cancellation is distinguished from genuine media failures, GPU sample lengths are initialized, native resource owners cannot be copied, CPU-decoded upload respects coded dimensions/strides and uses staging rather than a driver-blocking UpdateSubresource call. Test runners impose process deadlines and preserve native stdout/stderr. A kernel/driver-stuck process can resist full cleanup; a diagnostic timeout must never be interpreted as a pass. No system GPU reset or OS security boundary bypass is attempted by the harness.

Video Engine extension: pointer shapes are bounded/validated before small metadata uploads; rotated desktop/cursor processing remains on the GPU. The local `cursor-smoke.ps1` intentionally moves the OS pointer without click/key injection and restores it afterward; this test is explicitly launched and supplies no remote control channel. GPU-engine diagnostics query only this process's instances. Local resource/image artifacts are excluded from source control and are not automatically published.

The following are the original broader product requirements. The view-only Phase 2A controls above implement part of them; remote-control and commercial-release requirements remain open. No commercial remote-access readiness claim is made:

- Explicit host approval per session; separate view and control grants; conspicuous active-session state and immediate revocation/disconnect.
- Cryptographically random short-lived session credentials; hashed/securely stored long-lived secrets where needed; server-side authorization, expiration and rate limits.
- Authenticated HTTPS/WSS signaling. Bind WebRTC peer fingerprint and session identity to the approved authenticated participants, including renegotiation and reconnect. DTLS-SRTP alone does not establish who the peer is.
- Established WebRTC encrypted media and SCTP data channels. Deploy established TURN software with short-lived scoped credentials; validate relay access cannot reveal media plaintext before making an end-to-end claim.
- Permission checks at the host for every input channel/session generation; strict message sizes/rates; safe coordinate mapping; release injected keys/buttons on loss of authorization/disconnect.
- No arbitrary command execution, stealth, persistence for unattended capture, UAC bypass, protected-desktop injection or privilege escalation.
- Signed updates, authenticated manifests, rollback protection, dependency provenance and license review before distribution.

Security validation pending: hostile signaling/SDP/data, replay/expiration, peer substitution, permission escalation, consent bypass, stuck keys, denial of service, malformed media, safe crash recovery and resource leaks. Phase 1 native bounds/timeouts are not a substitute for that review.


Desktop input hardening (2026-11-04): local owner IPC v2 adds a per-attempt
input generation to reject old managed writes after reconnection, including stale
release commands. It retains current-user pipe ACL and reciprocal PID checks.
The host still requires explicit `view-control`, approved-session fingerprint
binding and an unexpired grant; the input generation grants no authority.
Malformed/oversized input and critical queue overflow trigger an owned-input
release barrier. Rate limiting cannot discard an owned key/button release.
Exceptions also run bounded input cleanup; OS rejection remains visible and a
subsequent attempt cannot proceed with known unreleased input. The OS can reject
SendInput; no UIPI/UAC/secure-desktop bypass or guarantee of successful release is
introduced. Physical input, integrity-level and interruption tests remain open.


Windows direct public TLS binding now requires explicit `allowPublicListener`;
LAN provisioning remains RFC1918-only. Public mode rejects wildcard addresses,
requires enrollment, persistent state and disabled legacy tokens, and cannot
combine with proxy mode. Direct TLS remains mandatory. This is not automatic
public exposure; operator startup/firewall authorization is separate. Deployment
helpers never install trust or alter IIS/firewall. Protected server.json contains
a TLS PFX password: keep it outside web roots and never transfer it to clients.
See artifacts/windows-server166-preparation-report.md for actual validation scope.
# Short device IDs and PINs

Product enrollment supports server-reserved 8-digit routing aliases and
4-digit temporary PINs without a leading zero. Aliases are not identity proof:
P-256 enrollment, role-scoped random tokens, authenticated TLS signaling,
approved-session fingerprint binding and explicit Host consent still apply.
Each short PIN locks after five wrong attempts until Host rotation, including
across viewer identities and server restarts. Four digits have only 9,000
possibilities; this mechanism must never enable unattended access. Preserve the
persistent alias directory and back it up before server upgrades. See
`artifacts/numeric-id-pin-report.md` for migration and rollback constraints.

Application-scoped PINs (preview.13) retain the same PIN while the desktop renews
a short authenticated lease. Current Host tokens, not PINs, authorize renewal.
Application end revokes credentials and grants; crashes/outages expire the lease
within 90 seconds of the last renewal. Renewal cannot unlock a guessed PIN,
revive a revoked/expired lease or extend an approved media grant. See
`artifacts/application-password-report.md` for lifecycle and deployment details.
