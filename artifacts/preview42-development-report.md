# preview.42 — drag crash / password access / concurrent deployment

## Reported failures and diagnosis

The preview.41 header invoked `Window.DragMove()` from queued MouseMove after
releasing mouse capture. WPF can observe the primary button already released
and throw; there was no exception guard. This is the crash in the supplied stack.
[Microsoft documents that DragMove requires the primary button held down](https://learn.microsoft.com/en-us/dotnet/api/system.windows.window.dragmove?view=windowsdesktop-10.0).

The new header never calls DragMove. It arms a gesture only on header press,
uses screen-space offset and a threshold, cancels on up/capture loss/deactivate,
resamples primary-button state after callbacks, and moves only the chat HWND
with non-modal SetWindowPos. It does not inject input or resize video.

For N:1, the last operator-confirmed public backend is preview.39, while the
concurrent server implementation was introduced later and defaults OFF.
Client preview.41 alone cannot enable it. This is a concrete deployment mismatch,
not proof that every physical N:1 failure has been diagnosed. The client now
shows authenticated server capability in Settings/participants. Also repaired
Stop-all command availability when the primary Viewer has left but additional
participants remain, and while idle password access needs revocation.

Recovery tag before this task: `3tview-before-drag-auth-review-afdceed`.
Existing dirty local runner and release40 artifacts are preserved.

## Password policy explicitly selected by the user

The user chose four numeric digits AND no per-session prompt. A Host must first
enable this policy locally in Settings, accepting a specific warning. It defaults
OFF for existing/new users. This is persistent pre-consent, not silently removing
approval from every installed Host. Changing policy stops sessions and rotates
the PIN/credentials through existing identity-proved enrollment. The Host's
main Disconnect/Stop-all disables this policy before returning online.

Server operator flag `passwordAccess` defaults OFF and requires persistent
desktop enrollment with legacy test credentials disabled. Host registers
`passwordAccessProtocol=1` and its local mode. A per-request
`passwordAccessAuthorized` bit is sent ONLY after the existing authenticated
product-device/password check and with healthy persistent state. Native code
requires negotiated server capability and matching local config before exposing
that bit to WPF. WPF requires local consent, capability, proof and a valid session
ID before using the existing decision path for control + chat. Old/disabled/
nonpersistent deployments remain manual. No Ready/capture before the ordinary
authenticated grant/fingerprint flow. File receiving still requires consent.

Existing five-failure lockout is host-wide, persists across server restarts and
does not reset with another Viewer. Owner identity-proved PIN rotation unlocks.
This does NOT make a four-digit PIN strong; guessing and deliberate lockout risk
remain. Signaling is trusted to validate passwords/identities; this is not a
zero-knowledge password system. TLS chain/hostname/pins, DTLS identity binding,
nonce/inputEpoch/focusEpoch, cleanup poison, revocation, finite renewable leases
and OS SendInput restrictions remain required.

Owner IPC rejects queued non-disconnect writes after Stop begins. Async approval
completion cannot activate a replacement engine/session; existing reservations
are not released by stale completions. UI/file work stays off the owner reader.

## Executed checks

- Native Release build: PASS (existing scheduler/narrowing C4244 warnings).
- Native CTest: 25/25 PASS, 25.76 s.
- Full server: 240/240 PASS, including 7 new password-access cases.
- Full Desktop: 197/197 PASS, including 5 drag cases, 6 policy cases and owner-stop
  ordering. Product UI fixture also exercises synthetic named-pipe password
  decisions on primary/additional slots and stop-all after primary leaves.
- Pure updater JSON transformer: 14/14 PASS, default execution policy unchanged;
  only the extracted transformer ran, never the deployment entry point.
- Server cases: wrong PIN never reaches Host, global lockout, missing local mode/
  server support/persistence denied, malformed capability rejected, four synthetic
  concurrent grants and isolated terminal revocation.
- Native media, cursor, file, owner-focus/input and lease regression suites PASS.

These are fixtures/real local IPC and native contracts; no actual Host was enabled,
no real desktop automatically approved, and no actual SendInput was automated.
Physical simultaneous control, the reported machine's manual drag, password-only
desktop streaming, Internet/soak/resource/performance qualification remain
UNVERIFIED until operator execution. No new FPS/latency claim.

Raw evidence: `artifacts/desktop/drag-auth-tests/{drag-fix.trx,password-server.trx,
server-full.trx,desktop-full.trx,native-full.log}`. A transient compile attempted
before a newly added fixture was included in MSBuild evaluation failed; the full
final build/test rerun passed. FocusBurstTests CS4014 remains a pre-existing warning.

## Deployment to 166

`deploy/windows/Update-Access166.ps1` derives from the reviewed continuous updater.
It defaults to plan-only, verifies package hashes/ACLs/current listener PID/path/
start-time/config hash, validates candidate configuration before stopping, makes
a protected config + quiesced-state backup, uses File.Replace with a real backup
path for PowerShell 5.1 compatibility, and waits for readiness from its owned PID.
It never rewinds potentially updated state automatically on failure.

Only four fields change: maxSessionsPerViewer=4, maxViewersPerHost=4,
concurrentControl=true, passwordAccess=true. Enabled handoff is rejected for review.
Renewal/lease duration, TURN token, TLS, IIS, firewall, services/tasks and other
websites remain unchanged. Operator must explicitly type UPDATE-ACCESS locally
on 166. This task has not remotely executed an update on 166.

See `docs/preview42-guide.txt`. Validate backend42/capabilities first, then install
both clients42 and have the Host deliberately enable password access. Actual
deployment and physical control remain open gates, not consequences of compilation.
