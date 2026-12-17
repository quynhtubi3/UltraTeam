# Architecture

Concurrent input source milestone (2026-11-18) adds an operator-enabled,
both-peer capability-negotiated mode for four manually approved controllers.
A bounded SID-scoped native ledger coordinates per-participant key/button
ownership. Legacy mode stays exclusive. See
artifacts/concurrent-control-development-report.md for cleanup rules and open
manual/physical/performance gates. Not deployed.

Renewable authorization (preview.38 source) reuses suspend/reauthenticate/resume
to recreate peers with fresh TURN configuration and SDP/DTLS identity binding.
SessionLease enforces monotonic bounds, consecutive generations and terminal
expiry. A bounded 132-message session/nonce-bound queue holds negotiation racing
lease confirmation. Recreation can pause video, releases input and may cancel
file transfers. It is not a seamless-renewal claim. Recent telemetry and optional
ownership output are capped; long-duration resource qualification remains open.


## Four-viewer Host pool — 2026-11-12

An opt-in authenticated Host pool registers stable slots 0..3 with
`hostPoolProtocol=1`. Each slot owns one native peer/capture/codec context and
one individually approved pending/active/suspended session. MainViewModel keeps
slot 0; HostParticipant actors own slots 1..3 and their chat/file/dialog state.
Server admission and a SID-protected native lease allow at most one controller;
the WPF parent retains cleanup-poison state across worker replacement. Legacy
hosts and default server quotas remain 1/1. IPC stays v3; ship native and WPF
together. No shared encoder/capture fan-out is implemented.

The IPC reader handles focus ACKs and epoch fences without awaiting the Dispatcher
or diagnostic disk writes. A bounded ordered 64-event observer queue performs
logging/UI delivery. Initialization and later framed writes share one serializer.
ReleaseInput routes only to the selected outgoing Viewer after startup; incoming
Host workers never receive local Viewer release commands. Native owned-key cleanup
and release barriers remain mandatory on disconnect.

Four real locally approved streams, isolated disconnect and Host revocation passed
on one computer. Physical N:1, control handoff, soak and hardware/performance
qualification remain open. See artifacts/n-to-one-development-report.md.

## Multi-session development checkpoint — 2026-11-11

`MainViewModel` retains its local Host engine while independent `RemoteSession`
objects own outgoing viewer engines, authorization/UI state, chat, file models
and diagnostics. Each native viewer remains a separate process with its own
decoder, peer, HWND, pipe and bounded input/media queues. This isolates existing
process globals without rewriting the media core. Only selected authorized
session receives input; surfaces stay alive until their native process stops.

Owner IPC is bumped to v3 because `focusEpoch` is now mandatory on input; mixed
v2/v3 WPF/native pairs are rejected at initialization. Focus commands carry a
monotonic ID and receive `focus-result` AFTER native changes its gate and queues
a bounded release barrier. Managed routing waits for that ACK before granting
local focus to another tab. Late commands from a previous selection are rejected,
including after returning to the same tab. Authorization `inputEpoch` remains
separate and must also match. This is not a remote-controller handoff protocol.

Server sessions bind to connection objects rather than just device IDs. Quotas
default to legacy 1/1; explicit operator opt-in permits several viewer connections.
Current native Host still serves one participant. N:1 native participant state,
exclusive controller lease/epoch and shared encoding are future milestones.
No public server update or completed multi-session release is implied here.
See [audit and execution evidence](artifacts/multisession-m2-audit-report.md).

## Session chat milestone (preview.18)

Host approval carries an explicit `chatAllowed` boolean. Since preview.24 the
desktop's manual approval buttons include chat in their labels and always
request it on approval; a separate checkbox was removed at the user's request.
The native/server default remains false without approval. Signaling binds the
boolean into both authenticated grants and preserves it
only for the same unexpired resumed session. Text travels over a dedicated
reliable ordered libdatachannel SCTP stream 4, `3tview.chat.v1`, after the existing
SDP/DTLS fingerprint verification. Each message binds session ID, rotated nonce
and increasing sequence. A separate local chat epoch fences owner IPC commands
across peer generations; inputEpoch and input release barriers are unchanged.

ChatBridge also enforces the original monotonic authorization deadline at each
submit/send/receive/dequeue boundary, including text already queued before expiry.

SCTP callbacks enqueue at most 16 small messages; verification, validation and
delivery occur on the native session worker with bounded work per iteration.
WPF receives only text, never video frames. A separate chat window avoids HWND
video overlay/input focus conflicts. Chat transcripts are bounded to 200 messages
in memory and cleared on suspension/end. See CHAT_TESTING_VI.md. File transfer
is not implemented by this milestone.

## Phase 2A adapter (current)

Reliability update: `network/recovery.h` inserts a bounded 512-packet/2 MiB ordering and NACK-feedback adapter ahead of the existing library reassembly. It uses public library RTP metadata and RTCP serialization; no UDP, NAT, SRTP or H.264 implementation is replaced. `NackHistory` wraps the library's 2048-packet responder and routes retransmissions through the same test impairment/authorization gate as original RTP. The 100 ms no-progress repair deadline falls back to PLI and IDR dependency gating. Damaged timestamp tracking is bounded and wrap-safe. See [reliability evidence](artifacts/reliability-report.md).

`scheduler.h` uses a scoped Windows high-resolution waitable timer (normal timer fallback) and the network encoder advances absolute frame deadlines. This replaces measured 15 ms polling sleeps plus resetting the next deadline after each late wake. It does not change the Phase 1 loop or introduce a global timer-resolution change. Capture/codec ownership remains one frame in flight.

`session.h` controls Connecting → Authenticating → AwaitingApproval → Negotiating → Streaming and Suspended → Backoff recovery, with terminal revocation/expiry. A temporary signaling/peer loss pauses media, retires callbacks/peer/codec state and reauthenticates over verified TLS. The server preserves only the same approved grant for 20 seconds, requires both current device connections to request resume, rotates its nonce, clears the prior generation's SDP bindings, and authorizes fresh fingerprints/peers. Original authorization expiry is never extended. Six bounded backoffs share the original run deadline; explicit termination and protocol/security failures cannot resume. Server restart loses authorization state and safely prevents resumption.

Protocol v2 sends one-second heartbeat leases. A missing lease stops media after three seconds. Grant lifetime uses a conservative monotonic deadline anchored **before** the client's authorization request, so response delay or different UTC clocks cannot extend it. Delayed RTP/retransmissions also check this deadline. An ICE/DTLS close pauses immediately and gives authoritative signaling revocation 250 ms to arrive before attempting resume; this avoids the tested shutdown/resume race.

`native/network/main.cpp` owns only a visible consent/status/viewer window. The media worker and native Phase 1 components remain independent of WPF. `HostMedia` reuses DXGI, compositor, NV12 conversion and MF encoding; `ViewerMedia` feeds depacketized H.264 directly into the existing MF decoder and Direct3D renderer. There is no decode/re-encode bridge or managed pixel path. Additions to the original Codec expose real IDR/bitrate control and H.264 type creation; Phase 1 behavior is preserved.

`transport.cpp` adapts compressed access units to pinned libdatachannel 0.24.6. The library owns SDP/ICE, libjuice STUN/TURN, DTLS with fingerprint verification, libSRTP, H.264 RTP packetization/depacketization, RTCP and encrypted diagnostics SCTP. Mbed TLS 3.6.7 uses the shared `MBEDTLS_SSL_DTLS_SRTP` build configuration. Its built-in WebSocket support is disabled; Windows signaling uses WinHTTP with explicit certificate authentication. See [dependencies](THIRD_PARTY_NOTICES.md).

The server sends a pending request to the authenticated host. Only a locally confirmed approval authorizes the view-only session and creates HostMedia. A real primer frame obtains SPS/PPS/profile before negotiation; it is not sent as fake acceptance video. The approved session ID, cryptographic nonce and participant identities bind format, one offer/answer and ICE. The service locks each participant's SHA-256 SDP fingerprint; libdatachannel checks the actual DTLS certificate against it before media is consumed. Signaling is a trusted identity/fingerprint authority and does not decode or relay video.

H.264 is normalized to four-byte Annex B start codes and uses payload type 96, 90 kHz clock, packetization-mode 1, actual SPS-derived profile and in-band SPS/PPS repeated with IDR. Sender RTCP handles PLI and retains a bounded NACK retransmission history. The receiver validates/observes RTP before depacketization: libdatachannel incoming chains execute **tail to head**, so the H.264 depacketizer is chained ahead of the receiving-session observer. This order was confirmed by real two-process testing. Unrepaired packet loss or queue overflow clears dependent access units and waits for a fresh IDR. The one-frame encoder pipeline is retained, complete-frame decode queue is three, signaling/diagnostic queues are 64, and receive assembly is guarded by packet/byte limits.

`server/ThreeTView.Signaling` is an ASP.NET Core .NET 10 HTTPS WebSocket service with provisioned device token hashes, host approval, view-only grants, session expiry/revocation, fixed fingerprints, and bounded/rate-limited signaling. WinHTTP performs normal OS chain/hostname checks plus a pin, or validates the full SSL chain policy against an explicitly provisioned private test CA plus pin; registration occurs only afterward. No OS trust store is modified by local test provisioning. Public signaling server trust and peer identity assumptions are in [SECURITY.md](SECURITY.md).

RTCP REMB updates MF bitrate when accepted; conservative receiver loss/backlog feedback is not libwebrtc GCC/TWCC. Diagnostics carry timestamp synchronization and capture metadata, never remote input. Hardware codec qualification, automatic ICE restart, pipeline rebuild after capture/device loss, dynamic resolution, physical LAN/TURN and Internet qualification remain open. [Windows network instructions](NETWORK_WINDOWS.md) define the measured vertical slice and its limits.

## Phase 1 implementation

`native/main.cpp` owns a minimal Win32 preview and message loop. The media worker initializes its own COM/MF apartment. Capture, processing, codec calls and Present all execute off the UI thread. No uncompressed frame crosses a managed/UI boundary.

`capture.*`: enumerates attached displays and uses their owning DXGI adapter. Acquires D3D11 textures, reads dirty/move metadata counts, retains/validates pointer metadata and releases acquired frames through RAII. Capture uses physical output dimensions and per-monitor-v2 DPI awareness. Full frames are encoded; metadata is not a replacement for codec dependencies. Pointer-only events are no longer discarded: their source timestamp is explicitly the mouse update, with `pointer_only` in CSV. One selected display is captured at a time; no virtual-desktop stitching is claimed.

`compositor.*` / `cursor.h`: a D3D11 Shader Model 4 pass normalizes 90/180/270-degree raw duplication surfaces and composes color, monochrome AND/XOR and masked-color cursors. DXGI top-left coordinates are used without subtracting the informational hotspot. Shape data is bounded and uploaded only when its revision changes. No separate pointer is drawn if DXGI reports it already embedded. Identity/no-pointer uses the original texture. For the common color cursor, one GPU background copy and scissored alpha draw replace a fullscreen shader pass; mono/masked cursors sample the original background for XOR. Desktop pixels stay on the GPU. Real captured-pixel rotation and actual color/mono pointer comparisons passed; physical monitor rotation and masked-color hardware cursor delivery remain unverified.

`graphics.*`: hardware D3D11 device, multithread protection for MF sharing, DXGI device manager, BGRA/NV12 video-processor conversion, range/BT.709 settings, and a two-buffer flip-model swap chain with maximum frame latency one. Decoded array-slice surfaces are handled. CPU-decoded fallback copies NV12 rows into a write-mapped staging texture using actual CPU/GPU pitches, then copies to the GPU render surface. The original NV12 UpdateSubresource path hung on the installed Intel driver and was removed. Visible output crops decoder alignment padding. Swap-chain resizing and aspect-preserving letterboxing execute on the media worker. Minimized and occluded frames are counted separately, never as presented frames. Content verification uses a full encoded-resolution offscreen target independent of preview size.

`codec.*`: enumerates registered NV12→H.264 hardware MFTs, tries actual negotiation, unlocks asynchronous MFTs and consumes NeedInput/HaveOutput events. Baseline, low latency, zero B-frame request, CBR and keyframe interval are requested; rejected settings are logged. Software fallback is opt-in. Microsoft H.264 decoder uses the D3D11 device manager when supported. DXGI output buffers are counted during actual processing. Decoder stream changes renegotiate NV12 output. Codec timing is correlated by sample timestamps and fails if reordered unexpectedly. MFT shutdown and event/sample ownership use COM RAII.

NeedInput credits are counted individually and reset on codec retries; stream IDs reset before trying another encoder. If an MFT can allocate output samples, its allocator is preferred so GPU-backed output is preserved. NO_SAMPLE/event-only results are not treated as encoded/decoded frames. GPU input buffers set their contiguous NV12 current length explicitly; the default zero length was reproduced and fixed in the GPU resource test. `--software-decoder` deliberately omits the D3D manager and requires CPU buffers, allowing the actual fallback path to be tested.

In-band MFT event collections are validated and released with COM ownership. Event failures now propagate instead of being discarded and later appearing as an unexplained timeout.

`pipeline.*`: at most one submitted desktop frame awaits encode/decode output. Pacing precedes capture; missed slots are skipped and the deadline is checked again after sleeping. Dependent compressed frames are not dropped. A codec unable to emit within the one-frame policy fails after a three-second polling timeout instead of accumulating a backlog; blocking driver calls remain subject to OS behavior. Hardware MFT compatibility needs testing. Surface-input encoders get a fresh owned NV12 texture so retained samples cannot be overwritten. CPU-input encoders reuse one conversion texture safely after copying into independently owned MF buffers. A tracked-sample GPU-input pool is deferred until hardware measurements justify it.

Access-lost/device-removed/device-reset errors rebuild the entire pipeline, including codecs/compositor, at most three times with separate recovery CSVs. Resolution/profile dimensions are re-resolved when duplication is rebuilt. A shared RunBudget prevents restarting the requested media duration after each recovery. Lock/secure desktop boundaries are not bypassed. Real monitor/GPU loss and topology changes remain untested.

`gpu_timer.h`: fixed eight-slot D3D timestamp/disjoint query ring, nonblocking reads. Missing/disjoint results are absent, never zeros. Legacy driver timestamp coverage of separate video engines is not verified.

Cancellation uses a distinct exception rather than swallowing every exception when a stop flag is set. Partial-frame cancellation retains completed-frame CSV/summary data, while genuine media errors still propagate. CPU/GPU CSV write failures and process-counter query failures are reported. Frame pacing checks cancellation at most every 10 ms outside blocking OS/driver calls. Native contract tests exercise event credit counting, output status/allocation decisions, percentile bounds, aspect rectangles and cancellation separation; real hardware MFT event ordering still requires hardware validation.

`profiles.h` / `options.h`: Balanced caps to 1080p/30 and 8 Mb/s targets; Low Latency to 720p/up to 60 and 6 Mb/s; High Quality prefers even native dimensions/30 and 16 Mb/s. Explicit CLI dimensions/FPS/bitrate override profile defaults independent of argument order. All keep one inflight frame, baseline H.264 and low-latency requests. This is local configuration, not network congestion adaptation.

`telemetry.h`: approximately one-second process CPU, private/working-set memory, handle/GDI/User counts, interval FPS/bitrate, bounded 120-frame rolling p95 and PDH process GPU engine counters. GPU utilization is the busiest valid process engine, not a sum and not hardware-codec proof. Missing samples stay empty/NaN and the title shows n/a. Timestamp and per-engine/resource CSVs retain measurement boundaries. A coalesced scalar-only title update posts at most one pending UI notification, replacing synchronous cross-thread SetWindowText. No video frame enters UI state.

## Planned product boundaries

1. C# .NET 10 WPF/MVVM shell: Vietnamese host/viewer controls, diagnostics, visible session status, consent, disconnect.
2. Managed session layer: explicit state machine, permission grants, expiration, reconnection, peer identity binding.
3. Native media core: capture, GPU processing, encode, transport adapter, decode/render, independent of WPF. Versioned narrow ABI, documented buffer/surface ownership and cancellation required before binding.
4. Mature native WebRTC integration: video RTP/RTCP, congestion control, ICE/STUN/TURN, DTLS-SRTP, authenticated session-bound signaling. No custom UDP/NAT traversal. No WebRTC dependency chosen or invented yet.
5. Separate authorized data channels: latest-position mouse movement and reliable ordered critical input; key-release cleanup on disconnect. Input is out of scope until host consent is implemented.
6. ASP.NET Core signaling/authorization: short-lived credentials, rate limits, bounded signaling and peer authentication; never a video decoder or relay by accident.
7. Telemetry: per-stage QPC, WebRTC stats and clock-uncertainty-aware cross-device measurements. A WPF overlay reads scalar aggregates only.

## API basis

- [Desktop Duplication API](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/desktop-dup-api)
- [MFTEnumEx](https://learn.microsoft.com/en-us/windows/win32/api/mfapi/nf-mfapi-mftenumex)
- [Asynchronous MFTs](https://learn.microsoft.com/en-us/windows/win32/medfound/asynchronous-mfts)
- [H.264 encoder](https://learn.microsoft.com/en-us/windows/win32/medfound/h-264-video-encoder)
- [H.264 decoder](https://learn.microsoft.com/en-us/windows/win32/medfound/h-264-video-decoder)
- [D3D11 decoding in Media Foundation](https://learn.microsoft.com/en-us/windows/win32/medfound/supporting-direct3d-11-video-decoding-in-media-foundation)
- [Codec low latency types](https://learn.microsoft.com/en-us/windows/win32/medfound/codecapi-avlowlatencymode): decoder uses VT_UI4; encoder uses VT_BOOL.

## Stabilization ownership and profiling

The explicitly launched network worker owns one same-thread COM/MF runtime across
peer attempts. Each attempt still owns and releases its capture, codec, D3D,
signaling, peer and transport resources. The runtime is released after the final
attempt; it is not an immortal global singleton. The 50-cycle isolation comparison
that justified this lifetime is in [the stabilization report](artifacts/stabilization-report.md).

Thread census runs on an owned collector thread, joined before state/file teardown.
Receiver parameter caching rejects IDRs without available SPS/PPS before MF and
requests a rate-limited urgent keyframe. Existing dependency-aware queue and RTP
repair limits remain in place. Optional GPU stage queries and self-process NT
ownership diagnostics are separate from normal throughput runs. See
[timing definitions](STABILIZATION_WINDOWS.md); send callbacks are not wire latency,
Map wait is not isolated bus transfer, and Present return is not visible scanout.


## Desktop input stability (2026-11-04 working milestone)

Local owner IPC is now version **2**, independently of signaling protocol v2.
The WPF application and its bundled native engine must be deployed together;
old owner-IPC versions are rejected. Each native viewer approval receives a new
`inputEpoch`. WPF captures it before waiting for its serialized pipe writer;
native checks it under the same lock used to reset viewer permission/queues.
A queued command from a retired peer cannot acquire a new peer's generation.
This generation is only a stale-command fence, never a substitute for host
consent, authenticated DTLS fingerprint binding or an unexpired control grant.

Input queues hold at most 256 validated messages. Adjacent mouse moves coalesce;
key/button transitions remain ordered. A critical overflow, explicit release or
oldest queued message older than 500 ms replaces pending work with a release
barrier. The 500 ms queue policy is not an end-to-end latency guarantee. Owned
key/button releases bypass down/repeat rate limits. A blocked sender retires its
peer instead of silently discarding a popped transition. libdatachannel's
`send(false)` indicates accepted buffered data, so it must not trigger resending.
Host callbacks use weak peer state and only enqueue after peer authentication.
The worker rechecks authorization/expiry before applying each event.

An input-session scope releases owned keys/buttons on normal return and exception,
before expensive media/peer destruction. Failed OS releases remain tracked for
bounded cleanup retries; a new attempt fails closed if prior cleanup still fails.
UI permission is disabled during suspension/backoff/termination. Owner-pipe input
failure stops the engine and reports a clear error instead of being swallowed.
See [executed tests and limitations](artifacts/input-stability-report.md).
