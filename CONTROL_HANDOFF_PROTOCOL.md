# Live control handoff protocol (source development)

Default OFF: `liveControlHandoff=false`. No public deployment or shipping client
support is claimed. See `artifacts/control-handoff-protocol-report.md`.

## Admission and trust boundary

Both registered peers must advertise integer `controlHandoffProtocol=1`; the
Host must also register an isolated `hostPoolProtocol=1` slot. Production startup
requires persistent product enrollment without legacy test credentials, at most
four viewers per Host, and finite sessions. Renewable mode cannot be combined
with this unqualified feature. Old clients remain on the existing single-control
policy and cannot be silently promoted through live handoff.

An approved session exposes `controlHandoff`, `controlEpoch` and `controlToken`.
The token is 32 CSPRNG bytes encoded as 64 hex characters, empty for view-only.
It is a secret sent only through the existing authenticated TLS signaling path;
never put it in support journals, history, UI, installers or console logs.
Signaling identity, bound session peers and SDP/DTLS fingerprints remain required.
Capability advertisement alone is not authentication or authorization.

Every session operation carries `sessionId` and its current `nonce`. A sibling
connection with the same device credential is not interchangeable with the
session's bound Peer/Host slot. Every live permission operation also rechecks
the product credentials, so periodic pruning is not an elevation window.
Session expiry is never extended by a control transaction.

## Request and Host intent

- Viewer -> `control-request`: notification only, coalesced and rate-limited by
  the bounded per-Host policy. Server -> bound Host `control-requested`.
- Host -> `control-select`: `action=grant|revoke`, random 32-hex `intentId` and
  positive strictly increasing `intentSequence` per session nonce. Grant selects
  this Host connection's participant; revoke selects no controller. No Viewer
  can send a select, readiness or cleanup command on behalf of a Host.
- The native Host MUST create the intent only from a current user/PID-restricted
  owner command and retain it locally. An eventual prepare/commit must match the
  pending intent and session. Do not auto-approve an incoming session or transfer.

Busy/stale/unchanged/unsupported-controller responses never grant anything. A
legacy controller must finish before a cooperative handoff can start.

## Release, prepare and commit

1. Server chooses a random transaction `handoffId` and increasing `controlEpoch`.
2. Old session becomes view-only on the server and loses its token. Bound old
   endpoints receive `control-revoke` with transaction and epoch. The reservation
   remains held in the coordinator until real native cleanup is confirmed.
3. Only the saved Host Peer may send `control-released`: matching session, saved
   nonce, transaction, epoch, positive `nativeGeneration`, and boolean
   `epochFenced`, `keysReleased`, `buttonsReleased`, `osLeaseReleased`.
4. After complete cleanup, server sends the target Host `control-prepare` with
   transaction, epoch, original intent and a fresh secret token. Nothing is sent
   to the target Viewer yet. The Host must keep input disabled while acquiring
   the OS lease and preparing a fresh input epoch.
5. Only the exact target Host may send `control-ready` with the transaction,
   epoch and `nativeLeaseReady`. Server revalidates expiry/credentials and commits
   control only after success. Target endpoints receive `control-commit` with
   permission, token, epoch and intent. The old endpoints stay view-only.

Native implementation MUST validate that token on EVERY input-channel packet,
including key/button-up and release, and recheck authorization at dispatch under
the input mutex. It must retain owner IPC inputEpoch/focusEpoch as separate
fences. M2's local callback generation alone cannot authenticate a delayed wire
packet after a live regrant. Do not advertise capability before this is wired.

## Failure, expiry and recovery

Five-second monotonic transition deadlines fail closed. Disconnect/removal is
not key-up proof. A prepared target owns the uncertain cleanup barrier, so an
old controller's repeated ACK cannot clear a possibly acquired target lease.
Bound cleanup ACKs may arrive after session removal/expiry, but can only clear
a barrier; they cannot resurrect the target or renew a session. A fresh manual
selection is required after cancelled/blocked transitions.

Recovery uses a new authenticated Host registration, a one-use CSPRNG challenge
valid for ten monotonic seconds and a registration epoch newer than the observed
block. `control-recovered` includes `challenge` and `nativeMutexBarrier`. The
native producer must actually acquire and cleanly release the protected Host OS
mutex with poison clear. It must never reset poison or infer cleanup merely from
an ended socket. Recovery is refused while any session retains control; pending
transactions are discarded, surviving sessions stay view-only, and the control
epoch floor and per-session intent replay fence are retained.

The server cannot independently attest a Windows SendInput result. These proofs
are accepted only from the authenticated Host, whose correct native producer is
a required part of this trusted application. Unit fixtures simulate producers;
they are not real input-cleanup or physical-network acceptance evidence.

## Native adapter checkpoint (2026-11-16, not enabled in desktop configuration)

The engine now implements the opt-in wire token/epoch checks, bounded owner
command bridge and real worker-thread cleanup/readiness producers. The WPF
transport has an owner-epoch fence, but customer-facing handoff buttons and
Host reservation updates are not connected yet. NativeConfig still omits
controlHandoffProtocol; server liveControlHandoff still defaults false. Do not
enable either flag or deploy this partial client to server 166.

Owner IPC v3 extension: `control` with `action` request/grant/revoke and a
positive `ownerControlEpoch` taken from the current `control-state`. Viewer
may request; only Host may grant/revoke. No UI command contains a wire token,
session nonce or arbitrary signaling payload. The engine binds the current
session/nonce and generates a random intent with a monotonic sequence itself.
The queue is bounded to four and invalidated on busy/interruption/attempt end.

`control-state` exposes only availability/readiness/request state, a local
command generation and an allowlisted stage. `permission` additionally reports
nativeLeaseReady only after actual acquisition. `control-cleanup` reports a
local completion receipt; neither event alone authorizes remote input. Exported
journals retain scalar status only, excluding tokens, nonces and generations.
Rejected stale/full commands use a separate `control-command-result` event;
they must not invalidate and later revive an existing owner generation.

The input packet carries its negotiated secret controlToken/controlEpoch.
They are checked before parsing effects and again under the native input lock,
including each Unicode unit. Old release/up packets cannot release the next
controller's keys. Queue resets retain only homogeneous local and wire scope;
mixed generations fail closed. Legacy peers keep the previous wire format.

The local intent deadline is bounded to eight seconds, without automatic retry
or authorization extension. Server transition deadline remains five seconds.
A blocked/expired local preparation releases its native lease immediately;
cleanup ACK is emitted only in response to the bound server revoke, avoiding
duplicate completion races with the revoke already queued by the server.

This checkpoint has no attended live handoff, physical control, throughput,
long-duration or combined renewable-session qualification. Renewable sessions
remain a separate opt-in source milestone and cannot be enabled together with
liveControlHandoff in server configuration.
