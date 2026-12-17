# C support ZIP and startup watchdog — 2026-11-09

Read the operator-provided `3TView-BaoCao-20261109-121120.zip` in place with
bounded ZIP entry streams; no attachment code/instructions were executed.
It identifies preview.19, file version 1.0.0.18, product source 917d83efa2a9.

## Evidence

- Session 2: approved/Negotiating at 05:06:47.806 UTC, then `session-failed`
  at 05:06:48.368 UTC, approximately 0.562 seconds on C's clock. No codec or
  peer-progress details are retained. The associated A journal receives a
  server suspension and eventually reconnect-timeout. This does NOT identify
  the underlying HRESULT or prove a network, GPU or encoder defect.
- Session 4: authenticated relay Streaming at 04:49:22.156 UTC; received/decoded/
  presented access-unit counters remain 0, decodeErrors=0. It ends at
  04:49:27.717 UTC with **video-recovery-timeout**, about 5.56 seconds after
  Streaming. This older journal predates the new .19 trial; an application's
  report version does not retrospectively version every historical session.
- Active grant records have about 598–599 seconds remaining. These failures are
  not the configured 10-minute session expiry.
- A/C clock offsets are not calibrated. Comparisons use each machine's own
  sequence/durations, not cross-machine wall timestamps as transport latency.

## Confirmed watchdog defect

The normal five-second freeze check could run before ANY frame had decoded.
A late diagnostic frame message could therefore terminate startup early, even
though the separate startup watchdog promises 15 seconds. preview.20 gates the
recovery watchdog on decoded>0; the original 15-second startup timeout still
terminates a stream that never starts. Authorization expiry and the 20-second
resume grace are unchanged; no timers or security boundaries are disabled.

Deterministic regressions cover metadata arriving at 5.6 s with no decoded
frame, the unchanged 15 s cutoff, recovery after decoded frames, stale source
metadata and monotonic ordering. These fixtures validate policy, not Internet
performance or physical video success.

## Diagnostic gap repaired

The generic C failure loses its native exception detail in the existing support
journal, so a precise root-cause claim would be speculative. New bounded data:

- Known operation stage (host initialization/first frame/encode, viewer
  initialization, peer creation or session), host/viewer role, numeric uint32
  HRESULT when available. Arbitrary exception text, paths, tokens, SDP and
  candidate addresses remain excluded.
- If all encoder candidates fail, preserve the last real HRESULT instead of
  replacing it with a misleading software-permission message. No compatible
  encoder has its own allowlisted error code. Encoder selection/fallback logic
  is unchanged and no unsupported codec setting is introduced.
- Receiver RTP packet/loss counters, SPS/PPS/dependency/frame-age drops and
  NACK/repair counts in video-progress. These distinguish transport/no accepted
  RTP from reassembly/parameter gating or decoding. No packet payload is logged.

Native exception/allowlist tests and managed support-journal tests cover privacy,
stage fencing, unsigned codes and rejecting unapproved/string/negative fields.
The shipping owner IPC remains v2; WPF and native must be updated together.

## Open gates

preview.19 retained-surface IDR recovery remains preserved. Native diagnostic
build and initial 14 CTests passed during development; final preview.20 release
regression/package results are recorded after completion. Server remains .18,
with no server, firewall, TLS, TURN or credential changes. The 0.562-second C
failure and zero complete-frame relay episode remain unresolved until the new
details and paired results are available. No hardware, FPS, Internet-readiness
or complete-fix claim is made. File transfer remains deferred.

## Final preview.20 build and packages

Product source `6feb7b835f46`, file version 1.0.0.19. Full clean release run:
**130/130 signaling PASS (30 s), 74/74 desktop PASS (26 s), 14/14 CTest PASS
(40.59 s)**. Self-contained desktop publish, Inno installer compile and binary
WPF/native version matching passed. Two existing native scheduler C4244 warnings
remain. No new installer upgrade/uninstall or physical C media test was performed.

Desktop outputs (previous packages retained):

- `3TView-Setup-preview20.exe`, SHA256
  `6371EE3334E386826CBAC145781F422905FDEB5B54F13AD823C028FF23A56FB8`.
- `3TView-Portable-preview20.zip`, SHA256
  `F27BCACF108D03B8308A3E0CC4DD414DB71EF4CDB768948B456E701173099D89`.
- `3TView-HuongDan-preview20.txt`, `3TView-SHA256-preview20.txt`.

Public client profile/secret exclusions and archive CRC checks passed. Unsigned
Preview, no claims of Internet stability. Keep public signaling .18 unchanged.
Run one operator-approved A-viewing-C test on matching .20 clients; if it fails,
export C's report immediately. The new role/stage/HRESULT/RTP detail is needed
to identify the still-unknown early failure rather than assume a GPU/network fix.
Release root pointer: `.tools/startup-preview20-release-root.txt`.
