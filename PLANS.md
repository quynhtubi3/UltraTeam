# Milestones and gates

2026-11-18 concurrent controllers supersede exclusive handoff as the user's
product priority. Source integration and 25 native / 233 signaling / 175 desktop
regressions passed. Manual multi-controller, physical, soak and latency gates
remain open. Keep concurrentControl OFF until reviewed matched client/server
deployment; no 166 change or new package. See
artifacts/concurrent-control-development-report.md.

2026-11-16 continuous duration is now the approved desktop default when the
server and peers support renewal; no duration checkbox. Keep legacy finite
mode explicitly labeled until reviewed deployment; no server 166 change yet.
Local manual view-only renewal/stop passed at generations 0..3. Next gates are
long-duration and physical TURN acceptance plus reviewed matched deployment.
Do not remove expiry checks or combine unqualified handoff.
See CONTINUOUS_SESSIONS_VI.md.

2026-11-16 M3B native/owner adapter implemented behind disabled capability.
Next: WPF per-session request/grant/revoke commands, native-proof-driven Host
reservation updates, interruption regression and attended two-Viewer handoff.
No public deployment, new installer or performance claim from contract tests.
Renewable consent-path issue remains open and must be resolved before updating
166 for continuous sessions; combined handoff/renewal configuration is rejected.
See artifacts/control-handoff-native-adapter-report.md.

2026-11-16 M3A integrates authenticated control handoff messages with SessionHub,
including approval/end/suspend/expiry/credential and external ICE lifecycles.
Flag defaults OFF; live Native/IPC/WPF wiring is still the next gate. Do not
update 166 or expose buttons/capability before the full client is implemented
and tested. Real native cleanup producers and per-packet secret scope validation
are required; protocol fixture booleans are not OS-input acceptance evidence.


2026-11-16 M2 adds native generation fencing at actual input dispatch and a
bounded release/OS-lease cleanup helper used in engine teardown. Existing
Unicode per-unit cancellation behavior must remain unchanged. Native contracts
and full regressions gate this checkpoint. The authenticated handoff protocol,
owner IPC adapter and WPF buttons are still pending; do not claim live switching
or deploy to 166 from this native milestone. No new FPS/latency claim is made.


2026-11-16 live control handoff is authorized: Viewer requests or Host-initiated
selection, with exactly one controller. M1 adds a bounded policy coordinator and
cleanup/readiness contract tests only; it is not wired to the product yet. M2
must bind authenticated signaling and real native release/lease proof; M3 adds
WPF commands and attended two-Viewer handoff qualification. No server 166 deploy
or automatic Host approval. See artifacts/control-handoff-development-report.md.


2026-11-12 renewable-session implementation is in preview.38 source. Native
20/20, server 172/172 and desktop 155/155 passed. Attended video qualification
is OPEN: operator reports checking renewal, but the engine received finite
consent. Investigate the consent path; do not attribute this to operator error
or claim unlimited-session readiness. Public server 166 remains unchanged.
See artifacts/renewable-session-development-report.md for outstanding gates.


2026-11-12 session-duration preparation: preserve recovery tag
`3tview-before-session-duration-be3e6c3`. Deterministic authorization lifetime
regressions pass; production timeout/config behavior is unchanged. Unlimited
sessions are NOT enabled. Next milestone must negotiate renewable approval with
both endpoints, preserve finite-mode expiry/revocation, refresh TURN through a
supported peer lifecycle, and keep input/chat/file epochs safe. Actual video
crossing 10/60 minutes and 4–8 hour resource soak require manual Host consent;
advancing a fixture clock is not long-duration media qualification. Server 166
and delivered preview.37 packages are unchanged by this preparation.

2026-11-12: user explicitly requested N:1, up to four viewers. Implement M3 in
isolated host slots, explicit server admission, participant-owned consent/chat/
files and one controller protected through actual native cleanup. Preserve
preview.36 recovery and previous 1:N selection/focus regressions. Local four-
viewer video testing requires four operator approvals; never auto-approve.
Public server 166 is not changed by source development. No unlimited session
duration; current operator-reported public limit is 600 seconds.
M3 source checkpoint: native 19, signaling 154, desktop 153 tests PASS. Four
real locally approved viewer streams, isolated disconnect and Host revocation
PASS in run e2e-20261112-143302; physical/control/soak gates remain open. See artifacts/n-to-one-development-report.md for failed runs and limits.

2026-11-11 M2 local view-only qualification: two manually approved real-desktop
tabs, switching and independent teardown PASS, operator visually confirmed both.
Focus bursts are bounded and close cancels a pending focus ACK promptly. Release
preview.35 from clean `1031103` passes desktop 137, signaling 150, native 17.
See artifacts/one-to-many-validation-report.md. Physical 1:N control, 3–4 streams,
soak/resource-retention gates remain open; server 166 is unchanged and requires a
separately reviewed backend/quota update. Session duration remains unchanged.

2026-11-11: continue interrupted Qoder multi-session work from server M1
`35455c4`; preserve uncommitted M2 as `02648db` with recovery tag
`3tview-qoder-m2-recovery-20261111`. Complete one verified milestone at a time:

- M1 server: connection-bound session ownership and configurable quotas; retain
  legacy 1/1 defaults until explicit operator opt-in. No public deployment.
- M2 1:N: independent viewer tabs/engines, focus acknowledgement + stale-input
  fence, exception-safe teardown and session-owned dialogs/chat/files. Validate
  native/managed and real owner IPC before operator-approved multi-video retest.
- M3 N:1: NOT implemented/qualified. Requires participant contexts and native
  exclusive controller lease with release acknowledgement; never advertise it
  from the current single-participant Host.
- M4 shared capture/encoding, background decode/render budgets: defer until
  multi-session profiling identifies a bottleneck. No speculative core rewrite.
- M5 chat/file per-peer acceptance, M6 performance/soak, M7 installer: open.

See artifacts/multisession-m2-audit-report.md. Existing physical hardware and
Internet gates remain open; local fixtures cannot close them.

2026-11-09 preview.19: investigate operator-reported A↔C black screen before
adding file transfer. A's logs show authenticated relay then remote suspension,
and static capture with ignored IDR recovery requests. Fix retained real NV12
recovery, preserve authorization and timestamp honesty, run real local codec
regression and full suites, then paired operator retest. C's report remains
required; no blanket network-root-cause or resolution claim.

2026-11-09: user authorized sequential chat then file transfer development.
Checkpoint existing TURN work at de3c420 before changing the product. First
milestone is explicit Host chat permission, bounded session/nonce/sequence/epoch
fencing, reliable ordered WebRTC text and an ephemeral WPF chat window. Automated
and actual local SCTP tests precede operator-approved desktop chat. Next milestone
is separately approved file transfer, only after reviewing chat acceptance. No
file transport, public server change or two-machine acceptance is implied by
this source milestone. See CHAT_TESTING_VI.md.

2026-11-04 alternative ingress preparation: isolated IIS 443 ARR/Rewrite site,
keeps old QLVC/ANCM and uses separate loopback signaling state. Signed installer
payloads and local syntax/TLS/ACL/policy fixtures checked; actual installation,
public TLS/WSS/video remain UNVERIFIED. See artifacts/iis443-preparation-report.md.

2026-11-04 operator server deployment: explicit public IPv4 TLS listener opt-in,
self-contained Windows signaling package and restricted PFX/config preparation.
Signaling 85/85 and desktop 36/36 passed. Public runtime/TLS/TURN/Internet remain
unverified; see artifacts/windows-server166-preparation-report.md.

2026-11-04 current source milestone: input queue/release/exception hardening and
owner IPC v2 generation fencing. Release native build, CTest 12/12, desktop 36/36
and signaling 65/65 passed. Physical input/Internet and refreshed packaging remain
open. See [input stability report](artifacts/input-stability-report.md).

2026-11-04 offline milestone while the public server is unavailable: preview.3
removes recursive installer directory cleanup, repairs publish DLL naming and
native version dependency tracking. Real isolated legacy-install -> upgrade ->
reinstall -> uninstall tests preserved device identity and unowned files. See
[preview.3 packaging report](artifacts/preview3-packaging-report.md).

Current status (2026-10-29): Phases 3A–3D are implemented and locally verified
(WPF host/viewer, authorized view-control, revocation and reconnect handling,
disk-backed signaling, TURN credentials, signed endpoint bootstrap). Phase 4A adds
release versioning, a per-user Inno Setup installer, reproducible release
automation, firewall guidance, Ubuntu LTS operations material and signed-endpoint
verification. The installer was built with Inno Setup 6.7.3 and install,
in-place reinstall, uninstall, clean reinstall and user-data preservation were
qualified on Windows 10 x64. Latest local suites: Signaling 65/65, Desktop 29/29,
Native 11/11. See [the Phase 4A report](artifacts/phase4a-report.md),
[installer guide](installer/README-VI.md) and
[Ubuntu deployment guide](deploy/README.vi.md).

Phase 4B audits Internet deployment readiness and fixes locally verifiable
deployment defects: health-timer retry semantics, restore/backup safety, dynamic
UFW relay range with SSH lockout guard, coturn quota alignment, certificate
renewal hook, a stronger preflight (loopback binding, TLS chain, WSS 101, endpoint
signature/pin/expiry) and a TURN allocation check. It adds a 16-case Internet
qualification matrix, a 165-assertion deployment-template test and a release gate
for WinHTTP/WebIO Event/handle growth. No VPS, DNS record, public certificate or
TURN allocation was created. See
[the Phase 4B readiness report](artifacts/phase4b-deployment-readiness.md) and
[the Internet qualification matrix](deploy/QUALIFICATION-INTERNET-VI.md).

Phase 4B.2 prepares the first real public deployment without purchasing or
touching infrastructure: an operator-executable Ubuntu 24.04 runbook
([RUNBOOK-UBUNTU-24.04-VI.md](deploy/RUNBOOK-UBUNTU-24.04-VI.md)), an
endpoint-signing/Preview-binding procedure
([ENDPOINT-SIGNING-RELEASE-VI.md](deploy/ENDPOINT-SIGNING-RELEASE-VI.md)), a
security/cost/capacity review
([phase4b2-security-cost.md](artifacts/phase4b2-security-cost.md)) and an
operator input checklist. Public deployment, real Internet/TURN acceptance
and endpoint activation remain **CHƯA XÁC MINH**. See
[the Phase 4B.2 preparation report](artifacts/phase4b2-report.md).

Phase 4B.3 is a pre-production security/release audit. It ties TURN credential
lifetime to the authorized session (`credentialSeconds >= sessionSeconds`,
fail-closed at startup, re-issued on resume), adds edge `limit_req`/`limit_conn`
zones for Nginx, public-key (age/gpg) backup encryption with an offline
self-test, and re-verifies the signed endpoint, embedded public key, pins,
serial/expiry and release secret scan. No VPS, DNS, ports, certificate or TURN
allocation is created; public infrastructure stays **CHƯA XÁC MINH**. See
[the Phase 4B.3 audit and GO/NO-GO table](artifacts/phase4b3-report.md).

Open gates that must not be reported as passed: physical two-computer LAN and
Internet qualification, real TURN relay, public HTTPS/WSS infrastructure and DNS,
signed-endpoint activation in a released build, Authenticode signing, SmartScreen
qualification, Windows 11 and standard-user installer qualification, and the
Windows WebIO Event retention documented in
[the retention report](artifacts/phase4a-retention-report.md).
Controlled physical two-computer LAN qualification remains the next validation
step, with hardware codec qualification tracked separately.

Historical Phase 2B preparation: physical two-computer qualification, actual LAN
performance, revocation/interrupt behavior on that pair and newer-Windows/hardware
comparisons remain UNVERIFIED. See [LAN_TESTING_VI.md](LAN_TESTING_VI.md)
and [the Phase 2B report](artifacts/phase2b-report.md).

Phase 2A stabilization remains relevant: preserve the source recovery tag
`phase2a-verified-74e5985`. See [the stabilization report](artifacts/stabilization-report.md)
and [repeatable diagnostics](STABILIZATION_WINDOWS.md). Same-thread COM/MF ownership
across attempts addresses measured work-pool churn; the separate Windows WebIO
Event retention is an external blocker carrying no application-handle leak.

## 1 — Native media loopback (software validation complete; hardware gates open)

Implemented: actual DXGI capture, GPU NV12 conversion, real MF H.264 encode/decode, decoded Direct3D preview, strict hardware policy with explicit software fallback, one-frame pipeline, CPU stage telemetry, GPU timestamp query ring, process CPU/memory sampling, per-frame CSV, content snapshot/PSNR validation, bounded complete-pipeline recovery.

Current extension: GPU rotation/cursor composition, pointer-only capture events, safe CPU-input NV12 surface reuse, shared recovery duration, in-band codec error handling, three real profiles, continuous resource/handle telemetry and coalesced diagnostics. Native checks: 43; CTest: 2/2; real media/cursor/lifecycle/profile tests and a 120-second resource run executed. See `artifacts/video-engine-report.md` and Vietnamese `VIDEO_ENGINE_WINDOWS.md` for current commands/results. These extend, not replace, the historical review evidence.

Validated at the initial checkpoint: nonblank decoded desktop content, repeated 1080p software-codec loopback, 12 native contract checks, strict hardware-mode rejection, and visible-window/cancellation cleanup. The subsequent review expands tests to 30 native contracts, real GPU buffer length/ownership, explicit CPU decoder output and padded dimensions. Current review results and exclusions are in `artifacts/review-report.md`; the phase gate remains open.

Gate still open: real supported hardware encoders, independent decode-engine verification, display/device-loss recovery, physical rotated/high-DPI/multiple displays and extended controlled-duration/workload coverage. Cursor composition is implemented and actual color/mono cursor data was exercised; masked-color delivery and physical rotation still need dedicated cases. Software loopback does not satisfy the hardware-encoder requirement. The user explicitly authorized Phase 2A after initial software media validation; these hardware gates remain separate and must not be reported as passed.

Highest priority: run strict hardware mode on supported Intel/NVIDIA/AMD devices and inspect actual active codec paths and output. Evaluate which driver MFTs can sustain one-frame low-latency operation; introduce a bounded tracked-sample pool only if measured allocation overhead warrants it. Do not silently increase codec buffering to force a pass.

## 2A — Network media (local vertical slice verified; remaining gates open)

Pinned libdatachannel 0.24.6/Mbed TLS 3.6.7; direct compressed H.264 bridge without re-encoding; WinHTTP signaling; ASP.NET Core .NET 10 authenticated device/session service; explicit local approval; DTLS fingerprint/session binding; three-frame dependency-aware queue; PLI/IDR/SPS/PPS recovery; REMB bitrate updates; real clock/CPU/RAM/network telemetry. Native/managed and two-process real desktop tests execute on this Windows machine. See [Phase 2A report](artifacts/phase2a-report.md) for actual outcomes and failures fixed.

Reliability update: bounded library NACK recovery, absolute/high-resolution pacing, approved-session resumption with credential rotation, and deterministic impairment/regression tools are implemented; see `artifacts/reliability-report.md`. Next priority: qualify two physical computers/direct/STUN/TURN paths and trace remaining 1080p pacing/processing misses. Same-peer ICE restart/path migration, capture/device-loss rebuilding in the network wrapper, hostile-media tests and long-duration resource tests remain open. Do not start Phase 3 or advanced UI. Simulated receive impairment and localhost measurements do not close real LAN/Internet acceptance gates.

User-requested Internet preparation while physical B is unavailable is tracked in
`INTERNET_TESTING_VI.md`. This does not close the Phase 2B gate: existing physical
logs show an initial LAN media run, but paired raw viewer evidence, controlled
motion, explicit physical revocation and repeated-resource tests remain incomplete.
Native config checks/relay qualification tooling can be tested locally. Real TURN
allocation and two-network acceptance require actual infrastructure/peers. Current
libjuice supports TURN UDP; TCP/TLS fallback and automatic TURN issuance/refresh
remain separate work, with no Phase 3 authorization inferred.

## 3 — Authorized remote control (implemented locally; physical gates open)

Device IDs, short-lived authentication, explicit host approval, view/control permissions, visible indicator and immediate disconnect are implemented. Session-bound encrypted data channels, host-side counting and letterboxed pointer mapping are covered by local E2E tests. Physical IME behavior, mixed-DPI multi-monitor combinations and hardware-specific input acceptance remain UNVERIFIED.

## 4 — Desktop product (implemented as preview; installer qualification pending)

The .NET 10 WPF host/viewer, MVVM structure, Vietnamese strings, native renderer hosting and diagnostics are implemented. Phase 4A adds version pinning, per-user Inno Setup packaging, reproducible release automation and release docs. Install, in-place reinstall and uninstall were qualified on Windows 10 x64, including data preservation and optional desktop shortcut. The package remains unsigned; Windows 11, standard-user and SmartScreen qualification are open.

## 5 — Optimization (local measurements only; Internet gates open)

Local capture/encode/decode/present timings and resource diagnostics exist. Defined LAN p95 capture-to-visible-display ≤100 ms and good regional Internet ≤200 ms are not established; local Present-return numbers cannot close them.

## 6 — Commercial hardening (partially implemented; release gates open)

Release packaging, installer sources, secret scanning and a verified signed-endpoint workflow exist. Authenticode signing, signed automatic updates with rollback protection, long-duration soak tests, physical-device loss, fuzz/security integration tests and dependency/H.264 patent review remain open. No commercial readiness claim is made.
