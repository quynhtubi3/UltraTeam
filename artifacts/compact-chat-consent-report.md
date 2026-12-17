# Compact session bar and chat in each approved session — preview.24

Recovery baseline `ce31107`, tag `3tview-before-chat-consent-ce31107`.
Operator clarified that the reported inability to chat was caused by not
selecting the .23 Host chat checkbox. No new transport failure is established
by that observation. The user explicitly requested removal of this checkbox.

## Behavior and security

- Remove the checkbox and the mutable AllowChat UI flag. Approval buttons now
  explicitly disclose viewing plus chat, or control plus chat. SessionConsent
  serializes chatAllowed=true only for approval; rejection is false. No real
  Host decision is invoked by tests. No pre-approval messaging or unattended
  approval is added. Native/server defaults and capability gates remain.
- Both updated clients in an approved, compatible session can chat once the
  authenticated SCTP channel opens. Permission alone never sets Chat.Ready.
  The existing grant expiry, identity/nonce, sequence and chatEpoch fences,
  bounded queues and revocation cleanup remain intact. View-only does not grant
  input. Server166 .18 can already process this explicit grant; no server update.
- Permission IPC adds an optional chatAllowed scalar to describe the actual
  negotiated grant, allowing the UI to show connecting versus unsupported/
  missing permission. Owner IPC remains v2 and WPF/native ship together.
- Compact bar reduced from 330x56 DIP to **200x38 DIP**; expanded panel 330x400.
  Header uses 3TView, unread count, +/minus toggle and a red multiplication-sign
  disconnect action. Tooltips and automation names disclose the actions.
  Title still restores viewer video; explicit collapse restores focus when
  appropriate. No automatic focus/opening on message arrival.
- Remove verbose path and redundant collapse text from the expanded panel;
  keep session/permission status. Send is a right-arrow glyph with Enter support
  and an accessible Send label. Transcript is ephemeral, plain text, bounded
  and excluded from support logs. No database or file transfer is added.

## Validation

Initial expanded desktop suite: **82/82 PASS**. Added serialization-only combined
consent tests for both approved and rejected viewing/control decisions, rejected
invalid consent, and permission-not-ready gating. Actual production binding to
MainViewModel.Chat is checked through disabled -> ready -> disabled, without
starting enrollment/native capture. Incoming UI has no checkbox and both
approval labels disclose chat; the fixture never invokes those buttons.
Existing separate/docked chat UI still exchanges Vietnamese through real local
ICE/DTLS/SCTP. Final release regression/package results are below.

Physical two-computer .24 chat, actual control/input and Internet performance
remain UNVERIFIED until operators install both clients and manually approve.
Existing WinHTTP/WebIO Event retention and UDP-only TURN limitations remain.
No TLS/firewall/trust, credential or server configuration changes are made.

Raw release pointer: `.tools/compact-preview24-release-root.txt`.
Fixture-only UI previews: `.tools/session-dock-preview-root.txt`.

## Final execution and artifacts

Clean release source `0b38031c489b45504778ce856465fc93bd37f506`, application
1.0.0-preview.24 / file version 1.0.0.23. Native and managed Release builds,
self-contained publish and Inno compile succeeded. Final regression passed
**130/130 signaling (33 s), 82/82 desktop (21 s), 15/15 CTest (28.38 s)**;
none skipped. Two existing scheduler C4244 conversion warnings remain.

Desktop fixtures cover both separate and docked chat via real local SCTP,
production MainViewModel.Chat bindings, consent labels without a checkbox,
symbol actions/accessibility labels and compact width, as well as existing
minimize/restore/fullscreen and repeated cleanup checks. Native CTest retains
real local desktop H264 recovery/presentation and chat/input security contracts.
No automated real Host approval or actual SendInput is performed. No new FPS,
two-machine success or leak-free claim is made.

Self-contained WPF/native version matching, public service profile, secret-file
exclusions, Desktop copy hashes and portable ZIP CRC passed. Final files:

- `3TView-Setup-preview24.exe`: SHA256
  `B912649406F440D8C06D2068984541A866F09573CC0229E74EE5735C8967FDCC`.
- `3TView-Portable-preview24.zip`: SHA256
  `56DBC7D013783B3789A75842CFC8F536ACBD7C577D1B7A956D801C4D0FD3413D`.
- `3TView-HuongDan-preview24.txt`, `3TView-SHA256-preview24.txt`.

Previous releases remain preserved. No installer upgrade/uninstall run was
performed this round. Preview is unsigned; physical chat, Internet and mixed-DPI
qualification remain open. Install matching .24 clients on both test machines,
create a fresh request, let the Host choose viewing plus chat, then send Vietnamese
both directions and end via ×. No .24 server deployment is necessary on 166.

Changed areas: SessionConsent command serialization; NativeEngine and
MainViewModel decision handling; ChatViewModel permission status; native
permission metadata; IncomingWindow, dock and chat glyph layouts; desktop
regressions; version metadata, packaging helper/guide and current engineering,
security, architecture and testing docs. Media core and transport are preserved.
