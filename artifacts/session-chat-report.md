# Session chat milestone — 2026-11-09

## Follow-up: self-operated WPF + native chat test

The operator requested automatic testing instead of operating the manual Host
approval. No production approval was automated. The two prior diagnostic main
windows were closed only after their exact diagnostic profile and idle online
status were verified. Their original local smoke runner owns server cleanup.

Added `Desktop.Tests/ChatUiIntegration.cs`, invoked on the existing WPF STA
fixture, and a `--stdio-fixture` mode ONLY in `3TView.ChatTests.exe`. This test
binary is not a shipping engine mode. It connects two actual libdatachannel
PeerConnections through local ICE, DTLS fingerprint verification and reliable
ordered SCTP; authorization/SDP are fixture data, exchanged in memory. Owned
redirected process pipes connect the fixture to two actual WPF ChatWindows.
It does not call NativeEngine approval, capture any desktop, inject OS input,
connect to production signaling or alter firewall/trust settings.

Executed automatically:

- Disabled draft/send before fixture readiness.
- Actual WPF TextBox binding and UI Automation Invoke on the **Gửi** button.
- Actual routed Enter key handler on the second window; no Windows SendInput.
- Vietnamese/emoji sent both ways through actual DTLS/SCTP and exact text equality
  at the other ChatViewModel, with native send acceptance clearing the draft.
- Newlines, quotes, backslash and markup-like plain text preserved.
- UI rejects a multibyte string above 2 KiB; native rejects an oversized bypass
  request without adding messages.
- Actual data-channel close plus application gate closure, transcript/draft
  clearing, and rejection of a subsequent forced send.
- The owned native fixture exited with code 0; no ChatTests child remained after
  the run. This is not long-duration leak qualification.

Security hardening: ChatBridge now receives the original monotonic authorization
deadline in production and checks it on submit, outgoing, receive AND dequeue.
This prevents text queued just before expiry from being delivered after the
deadline even if expiry falls between outer session-loop checks. Deterministic
contract tests cover those exact boundaries. Resumption does not extend expiry.

Follow-up results: native Release build PASS (same two pre-existing scheduler
C4244 warnings), **13/13 CTest PASS in 26.42 s**, **72/72 desktop PASS in 26 s**,
**130/130 signaling PASS in 29 s**. The initial focused WPF integration run also
passed (1/1, 4 s). See `.tools/chat-ui-native-build.log`,
`.tools/chat-ui-ctest.log`, `.tools/chat-ui-desktop-tests.log`,
`.tools/chat-ui-server-tests.log`, `.tools/chat-ui-integration-test.log`.

This verifies the standalone chat UI/model and actual native chat transport
together through test-only pipes. The SHIPPING owner-IPC/session-approval/video
path jointly remains **UNVERIFIED** without actual Host approval. Physical
LAN/Internet chat, TURN chat, chat load versus FPS and long-duration resource
retention also remain **UNVERIFIED**. No physical gate is closed by this fixture.
Original milestone results and scope follow below.

## Scope and recovery

Reviewed existing source at bd0192a and both outstanding TURN deployment edits.
Preserved those edits in de3c420 after PowerShell syntax parsing and diff checking;
they were not deployed or remotely executed. Recovery tag:
`3tview-before-chat-files-bd0192a` (points to de3c420).

Development version: **1.0.0-preview.18**, file version **1.0.0.17**. No installer
or server166 rollout is implied. WPF and its native engine were built together,
and SHA256 comparison confirmed the copied engine equals the new native build.
No production profile, credential, firewall, certificate trust store or IIS
configuration was changed. Existing capture, conversion, codecs, renderer,
loss recovery, inputEpoch/release fencing and transport architecture remain.

## Implemented

- Optional Host checkbox, off by default; chat is independent from view/control.
  Server validates its type before mutating approval. Both authenticated peers
  must advertise chatProtocol=1; old clients/server remain chat-disabled.
- Separate reliable ordered SCTP channel 4 using the installed libdatachannel
  API. Existing SDP/DTLS fingerprint verification precedes chat delivery.
- Versioned text envelope, exact session/nonce binding, monotonic sequence and
  local epoch fencing; stale callbacks, IPC commands and replays are rejected.
- 2 KiB UTF-8 texts, 16-entry queues, 5 messages/s sender pacing, receiver burst
  limit 20/s, SCTP buffered-amount threshold 16 KiB plus at most one message.
  Parsing and delivery are bounded per media iteration; malformed/overflow chat
  retires chat without deliberately failing the video/input channel.
- Separate WPF chat window at both ends, Enter/send button, Unicode, unread
  count, bounded 200-message RAM transcript. Explicit native send acceptance
  clears the draft; rejection retains it. Channel acceptance is not delivery or
  read confirmation. No chat content is journaled or written to session history.
- Suspension/end clears transcript/pending text. The original session expiry is
  not extended. Revocation prevents session resumption.
- Repeatable local two-process WPF diagnostic tool, no auto-connection or Host
  approval. Its localhost CA remains file-scoped; no OS trust installation.

## Actual builds and tests

| Check | Result |
|---|---|
| Native Release build, Windows x64/MSVC | PASS; two existing C4244 scheduler warnings remain |
| CTest (product contracts, real desktop GPU resource test, SCTP integration, vendor SRTP tests) | **13/13 PASS**, 34.80 seconds |
| Signaling Release xUnit | **130/130 PASS**, test duration 32 seconds |
| Desktop Release xUnit including real WPF windows | **72/72 PASS**, test duration 20 seconds |
| ChatSmoke Release build | PASS, zero warnings/errors |
| Native executable copied into desktop output matches built engine | PASS, SHA256 equality |
| Actual manual WPF launch | Two distinct processes opened and both showed “Trực tuyến — chờ yêu cầu” via read-only UI Automation |
| Operator-approved video + chat through full desktop application | **UNVERIFIED — awaiting operator result** |
| Physical two-machine LAN/Internet chat, TURN relay | **UNVERIFIED** |
| FPS/latency impact, extended resource retention | **UNVERIFIED — no new benchmarks or leak-free claim** |
| File transfer | **NOT IMPLEMENTED in this milestone** |

The native SCTP integration actually creates two PeerConnections with host ICE,
DTLS fingerprint checks and reliable ordered SCTP in one process. Three cycles
exchange Unicode text in both directions, reject pre-permission traffic and
replay, then close. SDP is exchanged in memory with fixture authorization;
there is no production signaling/approval UI in this native test and no desktop
capture or actual SendInput. It does not close a physical-network acceptance gate.

Server regressions cover default denial even for view-control, Viewer approval
rejection, malformed chat permission without partial approval, nonce rotation,
unchanged expiry, explicit revocation, expired grants, legacy peer reconnection
and refusing chat content on signaling. Native contracts cover UTF-8, size/rate,
both queue bounds, stale local epochs and wrong nonces. Desktop tests cover
surrogate validation, byte limits, draft retention, disabled send, RAM bounds,
notification/reset and omission from support journals. The first Unicode test
used an attribute string whose invalid surrogate was normalized by metadata;
it was corrected to construct the invalid UTF-16 string at runtime, then the
complete suite was rerun successfully.

Local raw outputs are retained in `.tools/chat-native-build.log`,
`.tools/chat-ctest.log`, `.tools/chat-server-tests.log`,
`.tools/chat-desktop-tests.log` and `.tools/chat-smoke-build.log`.
CTest detail is in `build/network/Testing/Temporary/LastTest.log`.
Manual profiles/journals are under ignored `artifacts/desktop/chat-manual-*`.
These protected folders contain fixture credentials and must not be exported.

## Source changes

Native: `native/network/chat.h`, `shared.h`, `desktop_pipe.h`, `transport.cpp`,
`signaling.cpp`; tests: `tests/network_tests.cpp`, `tests/chat_transport_tests.cpp`,
`cmake/Network.cmake`.

Server: `server/ThreeTView.Signaling/Protocol.cs` and
`server/ThreeTView.Signaling.Tests/AuthorizationTests.cs`.

Desktop: `Services/NativeEngine.cs`, `ViewModels/MainViewModel.cs`, new
`ViewModels/ChatViewModel.cs`, new `Views/ChatWindow.xaml(.cs)`,
`Views/IncomingWindow.xaml`, `Views/SharingWindow.xaml`, `Views/ViewerWindow.xaml`,
`MainWindow.xaml.cs`; `Desktop.Tests/ChatTests.cs`, `SharingWindowTests.cs`.

Tool: `tools/ThreeTView.ChatSmoke/Program.cs` and its csproj. Metadata/documentation:
`version.props`, `AGENTS.md`, `README.md`, `PLANS.md`, `ARCHITECTURE.md`,
`SECURITY.md`, `CHAT_TESTING_VI.md`, this report.

## Next acceptance step

Operator explicitly approves view-only plus chat in the newly opened local
test windows, verifies real desktop video and Unicode both ways, then tests
disconnect/default-denied chat. Only after reviewing that result should file
transfer integration begin. File transfer needs independent permission,
per-file acceptance/save location, bounded chunking/backpressure, integrity
checks, cancellation and partial-file cleanup. No database is needed.

Deploying chat to two physical machines requires the matching new signaling,
WPF and engine build; the public server has not been updated by these tests.
Existing Internet/video/WinHTTP resource-release gates remain open.
