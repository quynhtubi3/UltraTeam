# Control handoff signaling adapter — milestone 3A, 2026-11-16

Continues native checkpoint `6f98f9f`. The M1 coordinator is now called by actual
SessionHub registration, approval, session-message, suspend, expiry and end paths.
`ControlHandoffProtocol.cs` binds control requests, selections, release receipts,
target readiness and recovery to the correct authenticated peers/session nonce.
Default configuration keeps this feature OFF; current native/WPF clients do not
advertise support. Server 166 remains operator-reported preview.37, quotas 4/4;
no remote deployment, config, credential, TLS, TURN or firewall change was made.
The pre-existing manual-runner changes remain untouched.
Recovery tag: `3tview-before-live-control-protocol-6f98f9f`.

Implemented safeguards include target-specific Host intent/sequence fencing,
one control reservation across pending/approved/suspended states, unexpired
product credentials at elevation, bounded failed-cleanup contexts, late cleanup
without session resurrection, monotonic timeout, fresh scoped control tokens,
and fresh one-use Host recovery challenges. Recovery requires native mutex/poison
barrier evidence and preserves surviving-session epoch floors. A socket ending
is never cleanup proof. Legacy endpoints cannot use live elevation. Opt-in
startup rejects a combined renewable/live-handoff configuration until qualified.

Control tracking occurs only when external ICE grants are actually issued;
failed/pending TURN issuance must not send a native cleanup command for a grant
the Host never received. Tests use a fake IExternalIceIssuer, with no public API
calls, TURN allocations, charges or media transmission.

Validation history:

- Initial server build succeeded with 0 warnings/errors.
- First focused run: 11/12 passed. One test read a prior blocked notification
  instead of the response to its new action. Its event drain was corrected;
  the safety behavior was not weakened to match the test.
- Expanded protocol suite passed 17/17; server regression then passed 207/207.
- Credential-expiry/revocation coverage expanded server regression to 211/211;
  desktop regression passed 155/155.
- Final source additionally covers three deferred external ICE cases. Final logs:
  `.tools/control-handoff-protocol-server-verified.log` and
  `.tools/control-handoff-protocol-desktop-verified.log` (record counts once done).
- A final initial-consent credential check covers the pending approval window as
  well as live elevation. Final acceptance: **218/218 server PASS** (34-second
  reported test duration), **155/155 desktop PASS** (30 seconds), 0 failed/skipped;
  `.tools/control-handoff-protocol-acceptance-server.log` and
  `.tools/control-handoff-protocol-acceptance-desktop.log`. Release build passed.
  Existing desktop FocusBurstTests CS4014 warning remains unrelated.

Tests exercise the real SessionHub, credentials, protocol routing and coordinator
with synthetic WebSockets and fake native proof producers. They do not approve a
real Host, call SendInput, stream fake video as acceptance or prove actual OS
cleanup. Native/GPU tests were not rerun in this server-only milestone; the prior
M2 21/21 result remains historical. Physical transfer, real control-token packet
fencing, operator UI, interruption tests and soak remain UNVERIFIED.

Next required milestone: implement the native signaling producer/consumer, wire
control-token fencing, owner IPC intent epochs and WPF request/grant/revoke
commands. A local cleanup receipt must not be mapped blindly into server proof;
the wire scope and transaction must also be fenced. Keep capability unadvertised
and the server flag disabled until that client milestone is complete. No new
installer is published here. See `CONTROL_HANDOFF_PROTOCOL.md` for exact fields.

```powershell
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```
