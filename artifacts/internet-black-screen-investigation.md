# Internet black screen investigation — 2026-11-04

Operator reports two different networks, manual host approval, black viewer,
then disconnect. No claim that the direct-only Internet gate has passed.

## Evidence before changes

Read existing A diagnostics from the preserved legacy profile (no credentials
read or copied). Latest host diagnostic directory 2fb56295844e41ca8f2c270763630d3a
contains one actual encoded IDR (6,751 bytes), after_host_media_creation and
after_peer_creation ownership stages. media.csv contains only its header;
presentations and transport-stages contain only headers. Earlier viewer
diagnostic c6e5f2a660674836984878341a243d67 reached viewer media creation, with
no connected-loop media rows. These artifacts support investigation of peer
negotiation rather than claiming the encoder cannot output H.264. They do not
identify a specific firewall/NAT device or prove decoder correctness on B.
Host approval/"sharing" UI is not proof of a selected media path.

Confirmed observability problem: managed NativeEngine drains and discards both
stdout/stderr; native owner IPC collapses every failure into session-failed.
The UI suggested checking passwords/TLS even for a post-approval ICE timeout.
Existing negotiation timeout is 30 seconds; no change to that deadline or security.

## Focused changes

- Exact native exception-code allowlist differentiates ICE timeout, encoder
  startup timeout, video recovery timeout and peer identity rejection. Unknown
  errors remain generic, never copying raw exception text into customer logs.
- Negotiation progress publishes peer/ICE/gathering states and a 3-bit local
  candidate-type mask only when changed. No SDP, addresses, token or IDs.
- A strict managed journal saves only allowed scalar state/progress/failure
  fields to session-events.jsonl beside existing per-run diagnostics, bounded
  to 256 records and a file-size guard. Unknown fields/values are omitted or
  mapped to safe constants. Asynchronous writes, no raw stdout retention.
- User-facing timeout text separates an approved session from an established
  P2P media path and explains that UDP restrictions/TURN may be relevant.
- Capture, encode/decode/render, packetization, encryption, approval and
  authorization checks unchanged. No firewall or trust-store modification.

## Execution

Native Release build PASS; CTest 12/12 PASS, 17.57 seconds. Native contracts cover
timeout classification and redaction of unknown/string/non-standard exceptions.
Desktop tests 39/39 PASS (36 existing + 3 journal/message tests), including
secret/unknown-field redaction, malformed counters and bounded repeated events.
Initial new test build missed using System.IO; fixed and the suite reran PASS.
No new signaling code; previous 93/93 result is preserved, not relabeled as a
new server test execution. No new physical network/video run yet.

## Still required

Run diagnostic build on A, preserve its device identity, have operator retry from
B and explicitly approve view-only. Inspect ICE progress/failure journal. If
checking/failed or ice-timeout confirms no path, resolve actual network reachability
or supply authenticated TURN. Do not claim this instrumentation makes restrictive
NAT work, and do not weaken TLS or enable unattended approval to get a demo.

## Diagnostic A startup

Published e05d806 into a fresh ignored diagnostic application directory. The
previous known A application had no native child and closed normally; started
new A with the same default profile. Identity DPAPI file hash unchanged. UI
online/awaiting requests and ready/no screen sharing; journal recorded Connecting,
Authenticating and AwaitingApproval. Public /ready peers=1, stun-only. Updated
only the previously owned test shortcut to the new publication. No B installer
replacement or server configuration change. Requested an operator-driven retry
and manual view-only approval; no actual session has yet been approved by the
agent and physical root-cause/recovery remain pending.

## Correlated physical retry: ICE timeout confirmed

Operator screenshot reports Negotiating ("Dang thiet lap phien ma hoa"), control
permission approved, H.264 decoder initialized but no video. New diagnostic run
67d887643bdd43b6b68230b5a06069e3 contains:
- 2026-11-04T10:34:53.7217146Z Negotiating.
- 10:34:54.0065645Z peer=connecting, ICE=checking, gathering=in-progress, mask=1.
- 10:34:54.0624691Z peer=connecting, ICE=checking, gathering=complete, mask=3
  (host + server-reflexive candidate observed; no relay).
- 10:35:23.759959Z failure=ice-timeout, followed by ended.
No Streaming/connection event; media/transport CSVs contain headers only. Thus
this attempt did not establish an authenticated WebRTC media path before the
existing 30-second negotiation deadline. A decoder/render/input fix cannot be
claimed to repair this observed failure. Selected ICE pair and video performance
are unavailable, not zero-valued measurements. Physical different-network video
acceptance FAIL for this attempt. Exact network drop point remains unknown.

Read-only A inspection: active interface Local Area Connection, Private profile;
Windows firewall profiles report enabled. ActiveStore rule enumeration fails
"Access is denied" under current agent token, so application allow/block rules
could not be verified. No firewall change/elevation/disable was attempted. Need
an operator's elevated read-only rule inspection before attributing the failure
to a local policy; B/NAT/UDP reachability and authenticated TURN fallback remain
separate unresolved checks. No request for another blind retry.

## Elevated operator firewall inventory

Operator's elevated A read returned three enabled Private inbound Allow rules,
all referencing build/network/bin/Release/NovaRemote.Network.exe (two application
rules plus NovaRemote-LAN-A-Media). Current A executable was independently
resolved from the known running desktop process: the fresh diagnostic app's
engine/3TView.Network.exe. Thus these three legacy rules do not authorize the
current engine image. Active interface remains Local Area Connection, Private.
This is a confirmed path mismatch in the supplied rules, not proof that no
other effective rule exists or that firewall is the sole cause of ICE timeout.
No legacy rule was removed and no new rule applied. Proposed next change needs
operator approval: a temporary UDP inbound rule limited to the exact diagnostic
engine, active Private interface; remote addresses/ports must accommodate ICE's
current dynamic endpoints. Do not broadly disable firewall or change server166.

## Approved temporary A firewall rule

User explicitly authorized the proposed change ("Lam di"). First non-elevated
New-NetFirewallRule was denied; no success claimed. Started one visible native
PowerShell administration process through operator-controlled UAC, with no .ps1
execution-policy bypass or persistent policy change. It created rule
3TView-Diagnostic-A-UDP-4252f6cb, inbound Allow/Enabled, Private profile,
InterfaceAlias Local Area Connection, Protocol UDP, local ports Any, remote
addresses Any, EdgeTraversalPolicy Block. Program is ONLY the current diagnostic
publication's engine/3TView.Network.exe. Dynamic ICE endpoints require this
program-scoped remote/port range; it is not a global open-port rule.
Elevated process reread the rule/application/port/interface filters and recorded
PASS for the exact scope. No existing rule, server166 config or firewall profile
was changed. Effective connection success is still not proven by this rule.

Known A had no native child after the failed attempt. Invoked ResumeHost only,
then independently confirmed UI online/awaiting requests and public peers=1.
No host approval or capture was invoked. Operator should use the current A
temporary password for one paired retry. B firewall/NAT reachability remains
unverified. To remove this diagnostic rule after testing, use an elevated
Remove-NetFirewallRule -Name '3TView-Diagnostic-A-UDP-4252f6cb'; no removal has
been performed and no legacy rules should be deleted as part of this rollback.

## Retry after A rule: media still not established

Operator again reports black viewer. Latest run f62b10ccef1e41c49488d1bb8de7b65e:
12:16:34.6860386Z Negotiating; 12:16:34.8294994Z peer connecting, ICE checking,
gathering complete, candidate mask 3. At 12:17:01.8238668Z Terminated followed by
generic session-failed (NOT an observed ice-timeout code in this run). No
Streaming/selected-path event and media CSV has headers only. Thus fixing the
known A rule mismatch did not establish media; do not claim the rule solved NAT
or identify the exact remote failure from A's generic terminal code. B effective
application rules/profile and B-side failure evidence are still missing. Pause
blind video retries, inspect B read-only next; no B firewall change is authorized
by the earlier scoped A rule approval and none has been made by the agent.

## B rule approval and operator helper

B operator read-only inventory: Ethernet/Public, no matching application rule
shown. This does not rule out other generic policies or prove firewall is the
sole cause. User explicitly approved adding the proposed program-scoped UDP
inbound Public/Ethernet rule, while noting ordinary users should not need manual
setup. Prepared CHO-PHEP-MANG-MAY-B.cmd and Vietnamese guide instead of another
product install or typed PowerShell commands. Existing installer opt-in network
setup and authenticated TURN fallback remain product gaps, not completed work.

Helper checks administrator context, exact default per-user install path and
SHA256 of the originally distributed 20261104 native engine, Ethernet/Public,
then requires ALLOW-UDP. Adds only named diagnostic rule, no profile/policy/root
change; validates ActiveStore application/protocol/port/address/interface scope.
An existing same-named rule is verified rather than overwritten. Rollback is
documented for that named rule only. No automatic capture/session or UAC bypass.
The CMD contains visible inline PowerShell commands; it does not load a .ps1,
change execution policy or use encoded/dynamically loaded script text.

Actual local checks: PowerShell AST parse, command-line length (2686 chars),
scope/mutation audit PASS. CMD /PLAN /NOPAUSE executed non-elevated on A and
correctly rejected before any change, exit 1. ZIP freshly extracted and payload
hashes matched. Elevated B apply and post-change physical streaming UNVERIFIED;
the agent has no remote execution access to B. No claim of video repair.

## Operator confirms B rule applied

Operator on B ran the helper, explicitly entered ALLOW-UDP and returned
RULE_B_APPLIED_AND_VERIFIED, RESULT_CODE=0. This is operator evidence of the
helper's elevated ActiveStore scope verification, not agent remote execution
or proof of media success. A was then inspected: known app running, no native
child, public peers=0. Requested ResumeHost through the known A UI only, leaving
manual consent and capture gating intact. Need one post-both-rules paired retry;
different-network video remains UNVERIFIED pending that result.

## Post-both-rules operator retry remains unsuccessful

Operator again reports black video after B helper success. A journal for run
fc5846e58ecd4ba185be877fcad1239f shows Negotiating at 15:17:00.5207292Z,
ICE checking/gathering complete/mask 3 at 15:17:00.6299000Z, no Streaming event
at inspection. Subsequent run c7a7c0177f044bdd903cd439911e134a shows Negotiating
15:17:58.6488258Z, checking/complete/mask 3, then Terminated/session-failed at
15:18:17.6641667Z. No selected-pair/video success evidence. Do not substitute
the generic failure with an invented exact NAT/firewall root cause.

Pinned libjuice source inspection also confirms JUICE_STATE_CONNECTING can be
set during local gathering, so the checking event alone does NOT prove complete
remote SDP/candidate delivery. Current journal does not record those counters.
No further local rule broadening or repeated blind media tests are justified.
Prepare the missing authenticated TURN fallback and validate actual relay before
claiming it fixes this pair. Existing Windows server has no qualified TURN runtime;
no Hyper-V/WSL/coturn install or public UDP exposure is authorized/performed here.

Managed relay alternative reviewed from official Cloudflare documentation:
https://developers.cloudflare.com/realtime/turn/faq/ (1,000 GB allowance; usage
beyond allowance is billed) and https://developers.cloudflare.com/realtime/turn/
(UDP supported). It requires operator account/configuration and separate issuer
integration; current coturn REST HMAC secret is NOT automatically a Cloudflare
API credential. No account, purchase, API token or external provisioning occurred.
