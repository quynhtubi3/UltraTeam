# A-only interruption tracing, preview.10 diagnostic publication

Baseline 3493be8 / preview.9. Operator says C/B keep connecting while A/C fails.
The supplied ZIP's five journals exactly matched A's local journals; it did not
provide an independent host-side trace. A reaches authorization, then suspends
within about 0.4–0.5 seconds before recorded media/Streaming. Cause is UNKNOWN.

Read-only checks found A is on Private / Local Area Connection and the existing
enabled inbound UDP Allow rule points to the exact deployed engine path. The
display name is "3TView Diagnostic A - UDP Private" (not the internal rule ID).
No additional firewall rule, profile change, driver change or TLS bypass is
justified by these observations. This does not rule out all network policies.

## Changes, deliberately scoped to A diagnosis

- Native signaling stores numeric WinHTTP receive error / remote WebSocket close
  status when available. WinHttpWebSocketQueryCloseStatus exists in the installed
  Windows SDK and compiled/linked; reason bytes are wiped and never forwarded.
- Owner events identify server suspension, peer failure/closure, heartbeat lease
  timeout, or signaling closure. These are trigger locations, not proof of which
  endpoint caused the underlying failure. A server-suspended event can also follow
  a suspend request; a peer-failed flag can include callback errors.
- Journal exports accept only enumerated source names and bounded numeric status.
  Unknown/unavailable numeric values stay absent/null, never guessed. No SDP,
  nonce, endpoint address, credential or raw exception/close-reason text is added.
- WPF remembers approval within one engine generation. AwaitingApproval during
  resumed reauthentication says it is recovering an approved session, instead of
  telling the user to grant consent again. New engine generations reset that
  display state. No permission is granted by this flag; native authorization,
  fingerprint verification, fresh nonce and original expiry remain authoritative.

Native SDK build passed. Managed tests cover interruption redaction/bounds and
the initial-wait vs approved-resume caption sequence, without capture or input.
The full serialized regression/publication results are recorded after running.

Final verification: native Release build PASS; server 115/115, desktop 53/53,
CTest 12/12 PASS. Self-contained win-x64 publication from clean source 9441502
PASS, installer and portable ZIP deliberately skipped. Existing customer ZIP9
is unchanged. Effective execution policy remains Restricted after the authorized
process-scoped publication workflow.

During publication the user closed the prior diagnostic A instance and launched
the normal installed preview.9 (PID 16772, LocalAppData/Programs/3TView). Read-only
rule inspection found no matching rule for that engine path, while the existing
Private UDP rule matched the diagnostic engine path. This is a path difference,
not proof that Windows Firewall caused every failure or that TURN requires a
new inbound rule. No rule was added/changed. Normal installed EXE hash matched
the known preview.9 release before graceful close; it had no native child.

Backed up and updated ONLY the existing diagnostic directory, verified all
manifest payload hashes, and launched A diagnostic preview.10 PID 18372 with
its explicit existing profile. identity.dpapi and service-profile.json hashes
were unchanged; normal installed files were not modified. Backup is
artifacts/desktop/before-a-diagnostic10-f0dc8a2335624c5e96acf0dc9dfbb47e.
Actual UI reports preview.10 / Trực tuyến — chờ yêu cầu / chưa chia sẻ màn hình.
The previous stale-PID check aborted before modification; process/path/profile
identity was re-established before this rollout. No capture or approval executed.

Server source also confirms one session per Host. Requested a new manual A-to-C
view-only attempt with B-to-C disconnected if active; a busy Host can reject a
new request, but this alone does not explain the older authorized interruptions.
Await the operator's result/new A trace before assigning root cause or claiming
a successful physical-video fix. C/B remain on their working build.

## First actual diagnostic attempt: failed, trigger now known

Operator confirmed black video/disconnect with the diagnostic window. Actual A
PID/version remained preview.10. Latest local journal
f2e13105e6ee428ca4637371974b4fcb records authorization at
2026-11-05T06:42:21.5131987Z, then interruption source server-suspended at
06:42:22.1066693Z (~594 ms). It reauthenticated, awaited resume and received
reconnect-timeout at 06:42:42.970486Z. No Streaming event, connection-progress
event or media CSV data row was recorded. No local peer-failed/peer-closed,
signaling-lease or signaling-closed trigger preceded the suspension.

Server source sends suspended when an approved participant asks to suspend or
when a resumable participant signaling connection is removed. This proves the
received server-control path, not whether C's codec, C's signaling, network or a
server-side condition was the original cause. B/C working does not identify the
initiator of this particular authorized session's failure. Correct host-side
evidence remains missing: prior upload was exactly A's five journals.

Do not declare success, change firewall rules, force software decoding or keep
requesting identical trials on this evidence. Obtain the support report directly
from C's main application for the matching interval. Physical A-to-C gate remains
FAIL/UNRESOLVED; no new source change or benchmark is claimed by this observation.

This is an internal A diagnostic publication with installer/portable ZIP skipped,
not another instruction to reinstall C/B. Codec, media queue, REMB policy, ICE,
capture and rendering algorithms are unchanged. A-to-C root cause and any real
fix remain UNVERIFIED until a manually approved paired attempt supplies the new
trigger evidence. Existing commercial, physical and resource-retention gates stay
open. Never automatically approve a host or reuse approval after revocation.
