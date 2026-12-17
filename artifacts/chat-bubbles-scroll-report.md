# Chat bubbles and layout-safe tail scrolling — preview.25

Recovery baseline `45dbad1`, tag `3tview-before-chat-bubbles-45dbad1`.
Scope is the existing WPF chat presentation, not a media/transport rewrite.

## Reproduced cause

The previous ChatPanel scrolled only when UnreadCount changed. Outgoing messages
do not increment that counter, so they did not trigger any scroll. Immediate
ScrollIntoView also ran before wrapping/container layout completed and could
show the beginning, rather than the final line, of a tall message.

A new real-WPF regression populated 60 outgoing messages and failed against
the old control with **offset=0, end=58** (old logical item scroll units).
This is a reproduced UI defect, not a conjectured network failure. Raw initial
failure: `.tools/chat-scroll-before.log`. It passed after the collection/layout fix.

## Changes

- Sender origin is an immutable IsLocal flag from the existing trusted native
  local/remote event, not inferred from a localized sender string. Local bubbles
  align right in Accent colors; remote bubbles align left in PanelAlt colors.
  Both light/dark themes use existing dynamic brushes, rounded vector borders,
  readable wrapped text and concise labels. No avatars, fabricated identities,
  read receipts or new network metadata are added. Each UI message has distinct
  reference identity, including identical repeated text.
- Subscribe to the message collection, not just unread notifications. Coalesce
  one pending scroll operation and finish after layout/container realization,
  then scroll to the true end in pixel units. Keep recycling virtualization and
  the existing 200-message bound. Long messages taller than the viewport have
  their last line visible at the tail. No animation/timer/global timer change.
- Incoming messages follow the tail when already there. Scrolling up preserves
  the reading position, shows a latest/new-message action and preserves unread
  status. Explicit sending jumps to the tail. Clicking a bubble or scrolling down
  while already at the bottom does not disable tail following. Opening a collapsed
  panel shows the latest messages without activating on message arrival.
- Reset, rebind and unload detach collection/property/scroll callbacks and abort
  pending dispatcher work with a generation fence, preventing stale conversation
  scrolls after disconnect. No chat transcript enters support logs or history.
- The accessible list item name includes sender and text; no selection-row fill
  overrides bubble styling. Chat controls remain outside the native video HWND.
  Host consent, Ready, chatEpoch, expiry, replay and remote-input gates are unchanged.

## Verification scope

Expanded UI regression runs inside the existing single STA fixture for both
ChatWindow and the dock. It covers actual left/right geometry and theme colors,
outgoing bursts, repeated equal text, a multiline message taller than the
viewport (including visible last-container bottom), incoming tail follow,
reading-history position preservation, jump-to-latest, outgoing while browsing,
click/wheel edge cases, hide/reopen, 220 arrivals with a 200-message cap,
clear/new-session with queued callbacks, and DataContext rebinding.
Both directions of the existing real local ICE/DTLS/SCTP UI test now assert
sender origin. No test approves a real Host, captures a desktop for these UI
fixtures or invokes SendInput. Preview PNGs contain fixture-only message text,
not customer chat/screens. They do not establish physical network acceptance.

Development desktop suite passed 82/82. Final release results are below.
Physical two-computer .25 behavior, Internet/hardware/performance
and known WinHTTP/WebIO retention remain separate open gates. No server,
TLS, trust, firewall, protocol or credentials are changed.

Raw release pointer: `.tools/bubbles-preview25-release-root.txt`.
UI-only light/dark preview pointer: `.tools/chat-bubbles-preview-root.txt`.

## Final executed release results

Clean product source `171e31be5fc72e02d6891403aef9d4b5f27e1d5c`, application
1.0.0-preview.25 / file version 1.0.0.24. Native/managed Release builds,
self-contained publish and Inno compile succeeded. Final tests: **130/130
signaling (17 s), 82/82 desktop (11 s), 15/15 CTest (18.57 s)**; none skipped.
The two existing native scheduler C4244 warnings remain. WPF/native binary
version pairing, public endpoint profile, secret-file exclusions, copied hashes
and portable ZIP CRC passed.

The expanded UI regression passed in both the standalone chat window and dock,
with geometry/color assertions in light/dark, local/remote origin assertions
over real local SCTP, long final-line visibility, reading-position preservation,
repeated messages, reset/rebind and existing cleanup checks. Native CTest also
retains its real local desktop/H264/decode/Present regression. UI previews use
fixture text only and were visually inspected. No throughput improvement or
physical Internet acceptance is inferred from these results.

Final Desktop files:

- `3TView-Setup-preview25.exe`, SHA256
  `A40A39FD3B557BAF064AC19472540EE51CECE428454CF0B3F092AA4DE5683AF9`.
- `3TView-Portable-preview25.zip`, SHA256
  `56B44AF7415043180066EEF441FE67403301892BDD2926C0E7614E96AFC5D3C5`.
- `3TView-HuongDan-preview25.txt`, `3TView-SHA256-preview25.txt`.

No install/upgrade/uninstall execution was performed this round; Preview is
unsigned and prior packages remain preserved. Server166 .18 stays unchanged.
Install .25 clients on both sides, manually approve viewing plus chat, exchange
enough messages for a scrollbar and a long multiline message, verify both
directions/last lines, then browse old messages and use the latest button.
Physical input/wheel/touchpad, mixed-DPI and Internet checks remain UNVERIFIED
until operator evidence is collected. Existing authorization/epoch/expiry and
WinHTTP/WebIO resource gates are unchanged.

Changed product/test files: ChatViewModel.cs, ChatPanel.xaml/.xaml.cs,
ChatPresentationChecks.cs, ChatUiIntegration.cs, SharingWindowTests.cs,
version.props. Documentation/packaging: README.md, this report,
docs/preview25-guide.txt, scripts/package-bubbles25.py.
