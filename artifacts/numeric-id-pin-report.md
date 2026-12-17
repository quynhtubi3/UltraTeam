# Numeric device IDs, temporary PINs and supplied application icons

Date: 2026-11-05. Recovery checkpoint: `3tview-before-numeric-id-e3fc4c8`.
Application target: 1.0.0-preview.12, file version 1.0.0.11.

## Implemented behavior

- Server allocates random **8-digit public IDs**, 10000000–99999999, with
  collision checks and a bounded 128-attempt allocation loop. Reserved aliases
  remain after credential expiry; they are not assigned to other identities.
  The persistent alias directory is bounded to 16,384 identities; admission
  fails clearly at capacity. Existing 1,024-active-device limit remains.
- The P-256 identity, 24-character key fingerprint and role-scoped random
  256-bit tokens remain internal and unchanged. A short ID is only a routing
  alias. The client resolves aliases over the authenticated HTTPS presence
  endpoint with its viewer token before passing the canonical ID to native code.
  A failed numeric lookup cannot fall back to treating the short ID as identity.
- Server generates temporary **4-digit PINs**, 1000–9999, using the OS-backed
  cryptographic random generator. Rotation excludes the immediately previous
  password by comparing its PBKDF2 digest. Only salted PBKDF2 digests are stored.
- A PIN permits at most five failed attempts for its entire lifetime, across
  viewer identities, restarts and minute boundaries. The Host must rotate it
  after lockout. Existing authorization/password expiry and explicit manual
  view/control consent remain enforced; a PIN is never an unattended grant.
- Display/copy uses the server-issued alias, not an invented local short ID.
  Before enrollment the UI says it is waiting for an ID. The hidden password
  mask reflects the actual password length.
- Incoming approval displays the requester's short alias, while authorization
  and resumed-session fingerprint checks continue using canonical identities.
- Replaced `assets/3TView.ico` with the supplied `3TSoft.ico`. WPF caption,
  taskbar/executable and installer reference that asset. A default Window icon
  also covers secondary WPF windows. No icon cache purge or OS setting change.

## Compatibility and deployment

The existing persistent JSON envelope is extended with optional aliases and
per-device password length. Existing records without these fields continue
validating their original 12-character passwords until rotation/expiry. The
new client still accepts a validated legacy enrollment reply when the server
has not been upgraded; it does not pretend that server-issued old IDs are short.

To activate the numeric workflow on the public service, the signaling backend
on server 166 and both desktop endpoints must be upgraded. Until that deployment
is performed, the new client can continue showing old server-issued credentials.
This source change does not remotely update the production server.

Back up the protected persistent directory while the owned backend is stopped
before upgrading. Do not run concurrent writers, reset device identity, delete
state or copy server secrets to desktop endpoints. An older server writer will
not preserve the new alias/length fields; rollback must restore the matching
pre-upgrade state backup and expire/re-enroll affected grants, rather than
opening the new state with an old binary. Stable aliases depend on retaining
the server directory; they are not globally unique across independent servers.

Four digits provide only 9,000 possibilities. The lockout and mandatory Host
approval reduce online guessing exposure, but do not make the PIN a strong
standalone credential. An authenticated attacker can exhaust attempts to deny
pairing until the Host rotates its PIN. No unattended-access claim is made.

## Verification

New regression coverage includes numeric format/uniqueness, retained aliases
after offline expiry and restart, old-state migration, lockout across different
viewers and restart, authenticated alias resolution, rejection of invalid viewer
credentials, and real local HTTPS/WebSocket approval/rotation/revocation.
These tests exercise the protocol with a local TLS test server, not a physical
video session. Final clean release source `a916cc0`: native Release build PASS,
server **119/119**, desktop **53/53**, CTest **12/12** PASS. Self-contained desktop
and Windows x64 server publication PASS; unsigned Preview installer compiled.
Public deployment and physical acceptance remain UNVERIFIED; no new video/FPS
or UDP-blocked-network claim.

Actual Win32 ExtractIconEx extraction of the published desktop EXE, native
network EXE and installer matched the supplied 32x32 3TSoft icon pixel-for-pixel
in all three cases. No icon cache deletion was performed. An already running
old application retains its old resources until restarted/upgraded.

## Verified Desktop handoff

- `3TView-Setup-preview12.exe`: directly runnable customer installer.
- `3TView-CaiDat-preview12.zip`: installer, Vietnamese guide, public manifest
  and SHA256SUMS; **46,245,720 bytes**. SHA256:
  `51CB4E22B4195C7E109656E3292228D3B26942BC64A9FDD9AE90E921731FC45D`.
- `3TView-Server166-preview12.zip`: separate public server binaries, licenses,
  payload manifest and operator guide; **50,275,663 bytes**. SHA256:
  `F2DC21D1DEEB19C62927CDF3AC1AA12CA129A92E90B19FAE7C44E100A1057808`.

Both ZIPs were reopened and their contents checked byte-for-byte against their
inputs. Client payload hashes and public-only service profile were independently
verified. The server package excludes private configuration, credentials, PFX,
keys and persisted device state. Do not send the server package to end users.
It has no automatic deployment launcher: process/state ownership and a protected
backup must be reviewed on server 166 before any backend replacement.

No public server, installed client, firewall, trust store, global execution
policy or active sharing session was modified. Effective PowerShell execution
policy after the authorized process-scoped packaging remains Restricted.
