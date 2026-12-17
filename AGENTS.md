# 3TView engineering rules

Preview111 uses 42 DIP file rows with direct receive and decline buttons.
Keep the receiver's folder choice, cancel while active, and open-folder action
after verified receipt. Pending and active rows share the same size.

Transfers in private and group chat use equal-height rows with a small file icon.
Show queued and offered files together inside the message history, in one bubble
per peer. Do not display a separate file shelf or a routine queue-count notice.
Queued files show Đã gửi once submitted to chat, with transmission still pending. An outgoing offer shows Đã gửi until verified completion
shows Đã nhận. Rejected or cancelled transfers show Hủy nhận. Row actions remain
scoped to the relevant transfer and recipient.

Chat history is memory-only and survives temporary channel suspension within the same session. Ending a session clears it. F11 covers the selected monitor, including its taskbar area.

Preview106 keeps the chat recipient badge slot measured even when read.
Create the dock for sessions and close it after the last recipient leaves.
Fullscreen shows the selected remote desktop on the Viewer's current monitor,
hides local session chrome and the shared dock, and restores the prior window
state and pane layout on exit. Keep the original video aspect ratio.

Preview105: private and group file transfers use the same chat-sized bubble,
incoming on the left and outgoing on the right. Keep group shelf and receiver
consent. Group member popup disconnects only the selected directly bound session;
local and advertised roster-only rows have no disconnect action. Match private
and group F1 hints. Round only the tile close button's top-right corner.

Preview102: pinning changes the dock glyph without accenting its border.
Keep the session tile header free of tooltips while retaining button hints.
Show pending file names only in their own conversation. Group transfers are
listed by recipient. Preview103 uses an explicit file view within the history
border, with one scroll area, a pending-receipt count and a fixed composer.

Private chat omits repeated computer names in the conversation. Group messages
retain sender labels. Viewer tab labels use connection state until an authenticated
peer name arrives. Copy feedback expires 30 seconds after the latest copy.

The main connection window is 586 DIPs wide and sizes its height to content.
Copy feedback belongs to the copy glyph and follows a successful clipboard
write. Only focusing the local PIN text highlights that field's border.

The Viewer tab-strip plus opens the existing main connection window and focuses
the partner ID field. Keep explicit submission and route the new tab to the
requesting Viewer. The screenshot folder action shares the capture directory.

Collapsed chat keeps group messages unread even if the room is selected.
Count each incoming group message on its source tab and once on the dock;
clear group alerts when the room is actually viewed. File confirmation is a
full-size, immovable overlay matching both dimensions and the position of the chat owner. Keep file icons visible while names scroll horizontally. Send only the remaining confirmed files. Viewer failure details
stay available to diagnostics without a persistent error banner.

Keep the presented desktop on idle. Periodic encoder refreshes wait for
a captured frame; an explicit recovery request can replay the retained surface.
Displayed or duplicate RTP announcements must not trigger idle PLI refreshes.
Chat header and recipient-close hover use the tab-add hover brush.

Chat links open HTTP(S) on user click. File offers present metadata and
receive/cancel actions within the conversation; do not request or generate
content previews. The add-machine sheet accepts the same pasted numeric
credential pair as the main window; submitting is a separate user gesture.
Group transfer cards belong inside the history border above the composer.
Visible tabs animate a fixed-size eyelid over the pupil. Hidden tabs keep a closed eye; honor the Windows animation setting.

The chat dock starts at the monitor's right work-area edge. Pinning holds it
expanded across focus changes; minus collapses it to the edge and X sends it to the Windows
notification area, even while pinned. Group member names in the scrolling label are display-only.
Room membership and file delivery continue to use the existing session bindings.

2026-12-10 desktop UI: preserve the medium-weight role-swap glyph (1.5 DIP
shafts) on both toolbars. Switching tabs retains single or split layout.
Group chat replaces member rows; its close action targets the local group's
sessions. The tab chat preview alone shows newest messages first, omits machine
names, and places receipt/direction and time below the text. Keep the full
chat chronological. App scrollbars have transparent tracks and no end arrows.
The visible-tab eye may blink briefly when Windows client animations are on.

Preview87: opening the explicitly labelled receive-support shortcut opts into
receiving password-authenticated connections for that run. No settings dialog
or per-session prompt is required. Never persist this launch choice. Diagnostic
launches must not implicitly enable access. Preserve server proof and PIN checks.

2026-12-09: Four-digit PIN pairing no longer requires the Host to rotate a
still-valid PIN after five failures. The signaling server admits another guess
15 minutes after the last evaluated wrong PIN, across Viewers and restarts.
Requests rejected during cooldown do not extend it. Retain Host-local access
policy, authenticated server proof, credential expiry and participant revocation.

2026-11-25 preview55 removes the customer view-only consent button, NOT native
grant validation or the local password-access opt-in/server proof. Names shown
on video tabs are advisory authenticated peer labels. Desktop-loss retries are
only approved, unrevoked, unexpired Host duplication errors through existing
bounded authenticated resume; never capture secure desktop, relax UIPI, reset
input poison or infer key-up from reconnect. Callback fault diagnostics must
remain allowlisted scalars without exception text/paths/credentials. Recovery:
3tview-before-desktop-recovery55-c16454a. Physical UAC/tiled-session interruption
root cause and long soak remain open; local fixtures are not physical acceptance.

2026-11-25 preview54 explicitly remembers successful partner PINs across app
restarts at the user's request, superseding historical no-PIN-history rules
only for the separate CurrentUser-DPAPI remembered-partners store (10 entries).
Never persist a failed/pending connection's PIN, journal it, export it, send it
automatically, or copy this store into a release. History/paste only fill fields;
Enter/click is required. Clearing history clears remembered PINs too. Host PIN
is always visible by explicit request. Preserve local password-access opt-in.
Recovery: 3tview-before-ui54-c70102d. Optional peer-name telemetry is display-only,
accepted once per authenticated unexpired attempt with exact session+nonce;
never use it as identity. No server update/capability change follows implicitly.
Chat recipient rows must remain focusable; per-row X disconnects only that
recipient, closing the panel merely collapses it. Preserve explicit broadcast,
epochs, bounded queues, input ownership and file consent.

2026-11-25 preview53: recent partner history is now10 entries at the ID input,
superseding the old100-entry UI limit. Store no PIN; selection fills ID/clears
PIN or restores an already existing session, never grants access. Preserve an
edited D credential when C finishes startup. Password access remains explicit
local Host opt-in plus authenticated server proof, never default enablement.
Recovery: `3tview-before-recent-multisession-ac0ff85`. New A-side52 evidence is
owner-focus/input-delivery-failed while video advances, not a fixed30-minute
expiry. Timing fixtures are isolated from unrelated parallel UI/crypto tests;
this is not a production timeout fix. Keep2-second ACK and native fences.
See artifacts/preview53-development-report.md; physical dual-session soak and
initial signaling interruption remain OPEN. No166 update from local results.

2026-11-25 preview52 idle-video watchdog: preserve
`3tview-before-idle-video-watchdog-4c1670b`. Recovery must bind announced RTP
timestamps to actual presentations, not age of the last static desktop frame
or metadata receipt freshness alone. Give a queued frame its decode/present
opportunity before checking. Duplicate/late metadata and stale presentations
never renew the5-second pending-frame progress deadline. Preserve the separate
15-second startup deadline and all authorization/lease/input fences. Synthetic
clock replay is not a30-minute physical soak. A-side51 logs show renewable
generation1 then video-recovery-timeout; initial RTP interruption still requires
paired Host evidence. See artifacts/preview52-session-investigation.md.

2026-11-25 preview51 review: recovery `3tview-before-preview51-input-cursor`
(a97a3a0) preserves Qoder preview50 and manual-window source. Video input must
focus SurfaceHost, not Window (local toolbar focus can otherwise keep input
OFF). Retain native focus ACKs/epochs, foreground/visible-session fencing and
swallow the activation click. Never reparent live HWNDs. Cursor handle creation
is capped at64; overflow uses the shared OS arrow, never destroy an in-use
cursor or allocate unlimited uncached icons. Monochrome inverse-video uses a
documented contrast approximation. Tests remain synthetic/local, not paired
human input/DPI/performance acceptance. See artifacts/preview51-development-report.md.

2026-11-19 tiled Viewer preview47: recovery tag
`3tview-before-tiled-view-b492bee`. Keep native surface HWNDs attached across
tabs/tile/row/column layouts; never reparent or destroy a live engine's host.
At most four outgoing sessions, retaining server quotas and one selected input
recipient. Tile activation must use the existing bounded OFF/ACK/ON router;
the activation click is swallowed. Layout controls consume local keyboard input.
Chat selection is independent. See artifacts/tiled-view-development-report.md.
Synthetic HWND layout snapshots are not physical multi-computer video/input or
performance acceptance. No server166 update is required for this UI layout.

2026-11-19 native fixture stabilization: recovery tag
`3tview-before-native-fixture-stabilization-cc4d865`. Owner focus fixtures must
use production-sized bounded pipe buffers; keep the negative zero-requested-
buffer/withheld-read reproduction. Native fixture I/O failure must not return
success. LocalStopNotice must drain a matching queued ended before interpreting
EOF, within the unchanged 250-ms confirmation budget. Timeout/EOF remain
unconfirmed and never prove OS key-up. The TLS probe checks actual fixture
disconnect receipt, explicit confirmation outcome and bounded callback cleanup;
a synthetic 400-ms ACK delay is not physical revocation acceptance. See
artifacts/native-fixture-stabilization-report.md. No 166 deployment or new
installer follows implicitly from local tests.

2026-11-19 independent desktop chat UI: preserve checkpoint
`3tview-before-independent-dock-preview46` (401078c, interrupted work, not a
passed release). SharingWindow is not owned/positioned by Viewer; do not restore
Viewer merely by collapsing chat. Keep one dock, one bounded idle timer, native
work-area clamping and UI-only preferences. Partner history stores up to 100 IDs
under CurrentUser DPAPI, never PINs; selecting history fills ID and clears the
password, never connects or grants access. MainWindow stays 700x500 with no bottom
session-status card; retain underlying status/stop/session logic. UI snapshots
use synthetic data and never enroll/capture/approve. See
artifacts/floating-desktop-ui-report.md for tests and open physical/DPI gates.

2026-11-18 user explicitly requested four-digit PIN + no per-session prompt.
This supersedes historical mandatory manual approval ONLY for a local Host's
explicitly enabled password-access policy. Default stays manual; enabling mode
needs a local warning/confirmation and rotates credentials. Authenticated server
passwordAccessProtocol=1 + per-request passwordAccessAuthorized proof + local
mode are ALL required. Old/disabled/nonpersistent servers stay manual. Five
wrong PINs lock the Host globally until owner rotation, including across viewer
identities/restarts. Never bypass TLS, SDP/DTLS binding, nonce/epoch, native input
ownership, expiry/revocation or receiver file consent. Stop-all disables this
policy. Never enable a real Host's setting or inject actual input in fixtures.
Recovery: 3tview-before-drag-auth-review-afdceed. 166 needs an operator-reviewed
server update enabling concurrentControl/passwordAccess; clients alone do not
enable four controllers. Drag uses a captured header gesture and non-modal
window positioning; never call Window.DragMove from queued MouseMove callbacks.

2026-11-18 compact chat uses one WPF workspace for incoming/outgoing sessions.
Recovery: 3tview-before-compact-chat-92a6e4c. Selecting a chat never selects a
video tab or grants input/file permission. Broadcast is explicit text-only fanout
to captured ready recipients/generations, never a private-history relay. Keep
200 timeline items per chat, 8 read-only memory archives, 50 broadcast records
and 32 queued files bounded; archives strip engine delegates, paths and actions.
Closing/collapsing chat must not disconnect. File preview and receiver consent
remain separate; never bypass either for real users. Contract UI fixtures may
drive only their synthetic local-file preview, never actual Host approval.
Fence chat-delivered by chatEpoch too. See artifacts/compact-chat-report.md;
physical file/multi-session/input/DPI/performance gates remain open.

2026-11-18 user explicitly authorized up to four simultaneous controllers per
Host, with separate manual approval for each. This supersedes the historical
single-controller product requirement ONLY for negotiated concurrentInputProtocol=1
and operator-enabled concurrentControl; legacy mode and disabled live handoff
retain their exclusion. Recovery: 3tview-before-concurrent-control-32d6201.
The native SID-restricted 4 KiB input ledger is retained by the WPF owner. One
must verify existing kernel-object owner/protected DACL before mapping keys;
Create* security attributes do not protect an already-existing object. One
short interprocess transaction serializes move/click, text and cleanup; held
keys/buttons belong to each slot/generation and only the final owner emits up.
Never guess releases for a dead worker, reset poison automatically, or enable
new control after cleanup uncertainty. Failed/abandoned/overdue input ownership
fails closed; the owner keeps poison across replacement. Do not remove native
inputEpoch/focusEpoch or peer/session authentication. No server 166 update or
new installer is authorized implicitly by local test results. See
artifacts/concurrent-control-development-report.md. Physical, simultaneous
human input, long soak and latency qualification remain open.

Explicit local stop now has a cancellation-unwind disconnect notice declared
before the release guard, so input cleanup runs first, notification second and
peer destruction last. Use current/pending-renewal nonce; server end is NOT OS
key-up proof. Ordinary network interruption remains resumable. Pre-fix manual
concurrent runs reached video but one viewer ended by reconnect-timeout; their
raw runner PASS is superseded by acceptance-review.json. Never count timeout
as explicit revocation. Post-fix full attended media-stop acceptance remains open.

2026-11-16 unreleased native signaling uses documented asynchronous WinHTTP
cancellation. Serialize API calls with owned-handle close; completion waits must
not hold that lock. Callback-owned buffers/context survive until HANDLE_CLOSING,
and callbacks never reference Signaling/UI/media. Admission is bounded to 64 live
contexts; do not detach readers or force-close pending synchronous operations.
Input authorization is fenced before heartbeat teardown. This fixes reproduced
slow cancellation, not the unknown initial physical network interruption.
See artifacts/async-signaling-cancellation-report.md. Never overwrite preview.39
packages or imply deployment on 166 from local tests.

2026-11-16 WinHTTP stop isolation reproduced ~7.8s reader join when a test TLS
peer withholds close for eight seconds, versus 3.3..5.6ms with responsive close.
Native probe never captures or injects. Full server tests 221 PASS; new cases are
Category=WindowsNative and require ThreeTView.SignalingStopProbe built first.
This is characterization, not a bounded-cancellation fix or proof of the initial
physical interruption. Do not call WebSocketClose/CloseHandle concurrently with
pending synchronous receive or detach/kill the reader. Follow documented async
cancellation and callback lifetime rules for the next fix. See
artifacts/signaling-stop-isolation-report.md. No deployment/new installer here.

2026-11-16 operator confirmed public 166 preview.39 ready (PID 41932) and then
reported a relay session ending after 26m44s. Two archive analysis shows two
renewals followed by reconnect-timeout, not fixed session expiry. Root cause of
the initial interruption is OPEN. Keep 20-second resume vs ~19-second journal
gaps distinct from measured native teardown and unsynchronized peer clocks.
Unreleased source adds bounded 12-journal export and QPC/cleanup observation,
without changing timeout/authorization/WinHTTP ownership. Do not claim a network
fix or ship over the existing preview.39 artifacts. See
artifacts/relay-reconnect-report-20261116.md. No new real capture approved here.

2026-11-16 preview.39 packages were built from clean source a28383f, including
an operator-confirmed continuous-session updater. No deployment on 166 occurred.
First verify/extract the server ZIP and run plan-only 1-KIEM-TRA.cmd. Do not
silently execute Apply or roll back state after credentials may have changed.
Keep live handoff OFF. See artifacts/preview39-delivery-report.md and
docs/preview39-guide.txt; physical >10-minute/soak/TURN renewal gates stay open.

2026-11-16 user explicitly removed the duration checkbox. Approved desktop
sessions now request renewal automatically when server/both-peer capability is
present, with a visible duration notice. This supersedes the historical opt-in
checkbox requirement, NOT manual Host approval. Never automate approval or
upgrade unsupported peers/finite grants implicitly. Older deployments retain
finite behavior with an explicit warning until a reviewed server/client update.
Keep finite monotonic leases, both fresh authenticated resumes, nonce/epoch
rotation and terminal expiry/revocation. Local manual view-only run
e2e-20261116-135302 passed: real presentations at generations 0..3, Host stop,
five sampled fixture processes gone after cleanup; not long/physical/control
qualification. Live handoff plus renewal remains rejected. See
CONTINUOUS_SESSIONS_VI.md and artifacts/continuous-session-default-report.md.

2026-11-16 M3B adds opt-in native wire control scope and worker-thread handoff
adapter plus managed owner-command freshness fencing. Desktop NativeConfig
still does NOT advertise controlHandoffProtocol. Do not enable capability or
deploy until WPF Host reservation transitions/buttons and attended handoff are
qualified. Preserve local native generation plus wire token/controlEpoch plus
owner inputEpoch/focusEpoch. Old ups/releases must not release a new owner's
keys. Blocked/timeout cleanup is immediate; ACK only bound server revoke to
avoid duplicate completion races. No journal I/O on the pipe reader. Do not
combine liveControlHandoff and RenewableSessions. See
artifacts/control-handoff-native-adapter-report.md and CONTROL_HANDOFF_PROTOCOL.md.

2026-11-16 M3A wires ControlHandoff into SessionHub behind liveControlHandoff
(default false), requiring both controlHandoffProtocol=1 peers and an isolated
Host slot. Capability must stay unadvertised until native wire-token validation,
current owner-IPC intent fencing and real cleanup/readiness producers exist.
Release receipts bind exact Host Peer, saved nonce and transaction, including
late cleanup after removal. Fresh native recovery needs a one-use 10-second
challenge from a registration newer than the block; never use socket end as
key-up proof or reset poison. Preserve original expiry and intent/epoch floors.
See CONTROL_HANDOFF_PROTOCOL.md and artifacts/control-handoff-protocol-report.md.


2026-11-16 M2 native cleanup barrier passed 21 CTest, 155 desktop and 190 server
regressions. releaseController runs
on the mutex-owning worker and fences callbacks before bounded input cleanup
and OS lease release/poison. Its receipt is LOCAL evidence only, not proof of a
negotiated wire control epoch. The future handoff adapter must additionally bind
Host worker/PID, session nonce, transaction and packet control generation. Keep
inputEpoch/focusEpoch unchanged. Contract fixtures replace every injector; never
call SendInput. No live handoff capability, buttons or server deployment yet.
See artifacts/control-handoff-native-report.md.


2026-11-16 user authorized live control requests and Host-initiated handoff.
Recovery tag: `3tview-before-control-handoff-8db4b42`. M1 ControlHandoff is a
policy component only, not active SessionHub/native/WPF integration. Never treat
fixture ReleaseProof booleans as OS release evidence. A future adapter must bind
current authenticated peers/nonces and only accept release/readiness from the
owning Host worker. Timeout/disconnect never proves key-up. After target prepare
starts, an old owner's ACK cannot clear target cleanup uncertainty. Keep one
controller, bounded requests, native poison and epoch fencing. No deployment yet.


2026-11-12 renewable authorization is opt-in preview.38 source work. Preserve
`3tview-before-renewable-leases-9145698`. Finite/ordinary resume never extends
expiry. Only explicitly consented renewable sessions with both capable peers
may get a new lease generation after BOTH fresh authenticated connections resume
before old expiry. Rotate nonce, peer binding and channel epochs. Expiry and
revocation are terminal. Never automate the duration checkbox or Host approval.
See artifacts/renewable-session-development-report.md; no public deployment yet.


2026-11-12 N:1 local view-only test passed with four manually approved real
streams, isolated Viewer disconnect and Host stop-all. Keep physical/control/soak
gates open. Never await journal I/O on the owner pipe reader: focus ACKs and
inputEpoch fences must progress independently of logs/UI through bounded queues.
Serialize initialization with later IPC writes. ReleaseInput must target only
the selected outgoing Viewer after startup, never the incoming Host worker.

2026-11-12 M3 N:1 work is authorized, maximum four incoming viewers. Recovery
tag: `3tview-before-n-to-1-preview36-79533c4`. The experimental host pool uses
explicit hostPoolProtocol=1 and stable hostSlot 0..3, one isolated native worker
per participant. Legacy hosts remain single-connection; server defaults stay 1/1.
Each participant needs manual approval; only one control grant may exist per
Host, including suspended grants. A user/SID-restricted native mutex protects
OS input cleanup; the parent retains the poison event across automatic worker
replacement. Never reset poison automatically or treat server End as key-up
acknowledgement. Control handoff currently requires disconnect/re-request and
fresh manual consent. No shared capture/encoding optimization is claimed.
N:1 physical/control/performance acceptance remains open until operator evidence.

2026-11-11 1:N local qualification: keep the focus router bounded to one pump
and the latest desire, preserving a sticky OFF barrier. Closing a session must
cancel a pending native focus ACK before awaiting startup/focus completion.
The manual multi-session runner requires -MultiSessionOnly -ManualApproval;
never substitute automated approval or control input. Two view-only tabs passed
real local desktop presentation with operator confirmation, not physical 1:N
control qualification. See artifacts/one-to-many-validation-report.md.

2026-11-11 multi-session continuation: recovery tag
`3tview-qoder-m2-recovery-20261111` preserves interrupted Qoder code, not a passed
release. 1:N uses one RemoteSession/native viewer per remote Host, independent
chat/file contexts and an acknowledged owner/native focus transition. All IPC
input now carries focusEpoch as well as authorization inputEpoch. Never enable
the next tab merely because writing focus=false completed; require focus-result
or retire the old engine. Focus ACK confirms local gating, not remote key-up.
Keep server quotas defaulting to legacy 1/1; multi-session deployment requires
explicit reviewed configuration. Do not advertise N:1 capacity before native
participant ownership/exclusive control lease exist. Physical multi-session
video, performance and soak gates remain open. Never automate actual Host
approval or call SendInput in contract fixtures. See
artifacts/multisession-m2-audit-report.md. Historical composer instructions below
precede Qoder's phase5 direct-text/UniKey path; preserve its current regressions.

On 2026-11-09 the user explicitly kept the four-digit password AND manual
Host approval. Do not remove approval. Unicode typing uses a separate local
composer and bounded authenticated control-channel commits, never implicit
view-only input, clipboard sync or an IME/keyboard-layout change on the Host.
Require peer capability + inputEpoch; never auto-retry an unacknowledged commit.
Preserve partial Unicode-up cleanup and the marked-injection feedback guard.
The compact dock has no disconnect X; keep an explicit Stop action in its
expanded panel and the main/viewer windows. Both docks use local monitor work
areas. See artifacts/unicode-input-screen-dock-report.md.

On 2026-11-09 the user removed the separate chat checkbox. Desktop approval
buttons now explicitly include chat in their labels and send chatAllowed=true
only on manual Host approval, for both viewing and control. Never auto-approve
or set Ready before authenticated channel readiness. Protocol/server defaults
remain deny without an explicit grant; older peers are not upgraded implicitly.
Session chat is explicitly user-authorized; file transfer is the next separate
milestone. Chat requires Host chatAllowed approval, both peers'
chatProtocol=1 capability, authenticated SDP/DTLS identity, current session nonce,
monotonic sequence and owner chatEpoch fencing. Do not persist chat content in
support journals/history, auto-approve the manual ChatSmoke windows or imply
file permission from view/control/chat. See CHAT_TESTING_VI.md and
artifacts/session-chat-report.md. Physical chat and performance gates remain open.

Owner IPC is now v3 (v2 before M2) and requires inputEpoch across reconnects plus
focusEpoch across tab selection. Ship WPF
and native engine together. Preserve bounded transition queues, release barriers,
owned key/button-up rate-limit bypass and exception cleanup. Never auto-approve
a host or call actual SendInput in contract fixtures. See artifacts/input-stability-report.md.

The user renamed the product to 3TView on 2026-11-03. C# identifiers/projects use
ThreeTView; shipping desktop/native executables use 3TView. Preserve recovery tag
3tview-before-rename-e317c73. See RENAMING_3TVIEW_VI.md for intentional legacy
DPAPI/signature domains, mutex and profile compatibility. Do not rename these
cryptographic constants as cosmetic cleanup. Historical reports keep their names.

The user subsequently authorized full desktop product development (Phase 3A/3B/3C),
superseding the earlier LAN-first/no-Phase-3 priority. Preserve recovery tag
phase2b-before-desktop-1d99ffd. Build one tested product milestone at a time;
use WPF .NET 10 and the existing native engine through a narrow versioned,
user/PID-restricted boundary. Never display an unbacked temporary password or
implement control/chat/file permissions as implicit view-only permissions.
Physical LAN/Internet/hardware and commercial release gates remain unverified.

Current validation order is physical LAN first, Internet second. See
artifacts/network-qualification-report.md. B availability must be confirmed before
launching a paired run; incomplete physical gates cannot be closed with local tests.

Internet preparation was subsequently authorized while physical B is unavailable.
Keep physical LAN/Internet qualification gates open. Current libjuice supports
TURN UDP only; reject unsupported TURN TCP/TLS and never downgrade a turns URL.
Use INTERNET_TESTING_VI.md and run-internet.ps1 for the separate workflow. No
automatic public server exposure, firewall/router/trust changes or Phase 3.

Phase 2B LAN qualification is authorized, view-only. Preserve `phase2a-verified-31cc2d8`. Follow `LAN_TESTING_VI.md`. LAN provisioning binds a designated RFC1918 interface and uses IP/DNS SAN plus scoped CA/leaf pin verification. Transfer only the viewer package, never server PFX/password or host token. Firewall helpers default to plan-only and require explicit operator approval; never install trust silently. Same-machine tests using a LAN IP are not two-physical-computer acceptance. Physical gates remain UNVERIFIED until operator evidence exists; no Phase 3.

Stabilization recovery baseline: `phase2a-verified-74e5985`. Read `STABILIZATION_WINDOWS.md` and `artifacts/stabilization-report.md` for current measurements and unresolved ownership gates. NT handle tracing is optional self-process diagnostics only; never close observed library/OS handles. Keep GPU-query profiling separate from throughput baselines on the legacy driver. Thread census must stay off the media worker. Reject IDRs lacking cached SPS/PPS before feeding the decoder, then use bounded PLI recovery.

Phase 2A is explicitly authorized by the user after initial software media validation. Preserve Phase 1 tests and keep hardware qualification as a separate release gate; do not block network work on missing hardware encode. Network media must use a maintained WebRTC stack and an authenticated, explicitly host-approved view-only session. Bind peer SDP fingerprints to the authorized session through authenticated TLS signaling. Never send credentials before certificate authentication or start capture before host approval. No remote input or advanced UI in Phase 2A.

Phase 2A build: `scripts/build-network.ps1 -Test`; real network checks: `scripts/network-smoke.ps1` and `scripts/network-security-smoke.ps1`. Read `NETWORK_WINDOWS.md` and `artifacts/phase2a-report.md` for measured scope and open gates. Keep Mbed TLS and consumer DTLS-SRTP configuration identical. Require full TLS chain/hostname verification plus the configured pin before registration; pin-only trust is insufficient. Provisioned tokens, PFX files, dependency checkouts and raw desktop artifacts must stay out of Git. Never report a two-process localhost test as a physical-computer/Internet test or claim hardware execution from DXGI output alone.

Reliability suite: `scripts/network-reliability.ps1`; results: `artifacts/reliability-report.md`. Serialize builds/GPU regressions and performance benchmarks. Protocol v2 can resume only an already approved, unexpired session after both devices reauthenticate, within the server grace period, with nonce rotation and fresh peer binding; revocation is terminal. Never extend original authorization expiry on retry. Synthetic loss must occur before SRTP (including retransmissions); post-decryption discard cannot prove NACK recovery because replay checks have already consumed the packet sequence number.

Build one measurable milestone at a time. Phase 2 is gated on a real desktop → H.264 → decoded Direct3D presentation run; never substitute generated frames or screenshots. Media code belongs in `native/`, independent of WPF. Keep queue sizes bounded, release every acquired duplication frame, and report fallback paths. Do not claim hardware acceleration from device names or advertised attributes alone. Preserve raw benchmark artifacts and distinguish CPU submission, GPU execution, Present return, and visible display latency. No network control, input injection, or background capture before host consent and session authorization exist. Native local capture is an explicitly launched, visible diagnostic tool only. Do not add remote commands or bypass OS security boundaries.

Use `scripts/build.ps1` and CTest. Document unsupported hardware and failed tests as failures or blocked checks. Never convert missing measurements to zero. Do not advance the phase gate merely because compilation succeeds.

Current validation entry point: `scripts/validate-video-engine.ps1`. See `VIDEO_ENGINE_WINDOWS.md`. GPU tests must use real captured desktop pixels; coordinate/mask unit fixtures do not substitute for a real H.264 run or physical display/hardware tests. Preserve historical reports; use `artifacts/engine` for current raw diagnostics. Cursor smoke temporarily moves the local pointer and restores it; it adds no remote input feature. Do not turn a PDH sample, a DXGI texture or a shader interval into a hardware codec/visible-display latency claim.
