# Session dock, integrated chat and single video cursor — preview.23

User requested one cursor in the remote video and a Messenger-style collapsible
session/chat panel on **both Host and Viewer**. Recovery tag:
`3tview-before-session-dock-c1308e3`. Existing encoder .22 fixes are preserved.

## Product behavior

- Host sharing indicator becomes a small, visible bottom-right 3TView bar.
  It stays topmost while sharing; the disconnect action remains available when
  collapsed. Expand for session status, explicit permissions and inline chat.
  Closing/collapsing the panel does not end or approve the session.
- Viewer gets the same panel. Its toolbar's Thu gọn minimizes the large video
  window while retaining the small bar. Clicking the title restores the video,
  including the prior maximized/fullscreen state. Chat can expand without
  restoring the large viewer. Viewer dock follows the viewer monitor/work area;
  it is topmost while the viewer/dock is active or video is minimized, not
  permanently above unrelated apps when the video is in the background.
- Actual video remains in native Direct3D HWNDs, not WPF bitmaps. A separate
  lightweight WPF window avoids HwndHost airspace overlap problems and keeps
  chat keyboard routing outside the viewer's remote-key event route. Opening
  chat/minimizing releases remote input through the existing fenced release path.
  Explicit restore/collapse returns focus to WPF; user-click WM_MOUSEACTIVATE
  activates the WPF root without transferring keyboard focus to the native child.
  Message arrival, reconnect and programmatic collapse do not activate the viewer.
- Reuse ChatViewModel and native session-authorized SCTP channel. ChatPanel is
  shared with the existing separate ChatWindow. No permission is inferred from
  view/control. Drafts/history still clear on revocation/disconnect, history and
  unread counts are bounded at 200, new messages never force focus/opening.
- WM_SETCURSOR hides only the local cursor inside the letterboxed video area,
  after an actual frame was presented. Keep the host cursor composed into the
  stream. Loading, letterbox, toolbar/chat and reconnect/reset use the local
  cursor. Captured mouse drags also reevaluate the viewport. No process/global
  ShowCursor counter changes, capture rewrite or new remote input protocol.
  The embedded viewer class cursor is NULL so the class cannot overwrite the
  chosen cursor on mouse movement. See Microsoft's [SetCursor](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setcursor)
  and [WM_SETCURSOR](https://learn.microsoft.com/en-us/windows/win32/menurc/wm-setcursor)
  contracts. [MonitorFromWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-monitorfromwindow)
  uses the restore rectangle when the viewer is minimized.
- Dock placement clamps to monitor work area in physical pixels, scales for DPI
  and supports negative monitor coordinates. Physical mixed-DPI qualification
  still requires operator testing.

## Checks

Expanded desktop fixture exercises host collapse/close without disconnect,
locked chat, viewer minimize/restore/fullscreen restore, repeated viewer/dock
closure and subscriber cleanup. Existing Chat UI integration now runs against
both separate and docked chat controls through real local ICE/DTLS/SCTP, with
Vietnamese/emoji, keyboard Enter, oversize rejection and disconnect cleanup.
It never approves an IncomingWindow, captures a desktop or calls actual SendInput.

The fixture loads shipping App.xaml resources as a ResourceDictionary, never
instantiates the production App or invokes enrollment. PNG previews render only
fixture UI controls with no real screen/private content. Placement/unread tests
cover negative/small work areas, bounded counters and permission revocation.
Native input fixtures cover cursor viewport/readiness/client-hit/reset policy
without manipulating the OS cursor or injecting input.

Release build, full regression and packaging results are recorded below.
Physical single-cursor behavior, A/C video/chat, real operator permission/input
and physical mixed-DPI/multi-monitor behavior remain **UNVERIFIED** this round.
No automatic approval or server/TLS/firewall/trust/credential change is made.
Known WinHTTP/WebIO Event retention and UDP-only TURN limitations remain.

Build/test: `scripts/build-release.ps1` (no SkipTests), or native CTest and
`dotnet test desktop/ThreeTView.Desktop.Tests -c Release` / signaling tests.
Raw release pointer: `.tools/session-preview23-release-root.txt`.
Rendered fixture previews: `.tools/session-dock-preview-root.txt`.

## Final release execution

Product source `b82816c623150626f2ba2fa501dd4929faf964a1`, clean at release start,
application 1.0.0-preview.23, file version 1.0.0.22. Final native/managed Release
build, self-contained WPF publish and Inno compilation succeeded. The two
existing native scheduler C4244 warnings remain; managed build had no warnings.
Final tests: **130/130 signaling (19 s), 76/76 desktop (15 s), 15/15 CTest
(20.46 s), none skipped**. The final release includes the explicit focus return
and NULL class-cursor refinement, followed by the full regression rerun.

Native CTest retained the actual local desktop/H264/decode/Direct3D recovery
regression: 3 real recovered IDRs presented, software encoder and software
decoder requested. Local SCTP fixture passed three cycles with bidirectional
Unicode, replay rejection and permission gating. Desktop fixtures passed both
separate and integrated chat over the real local SCTP fixture, collapse/restore,
fullscreen restoration and 12 viewer/dock cleanup cycles with no retained
model/chat subscriptions observed. These checks are not a process-wide leak
test or a physical remote-control session. No new FPS benchmark was run for
this UI change.

The resource-style UI fixture initially needed an idle dispatcher pass before
checking bound controls. Loading App BAML into a test subclass also failed;
the final fixture parses only the shipping resource dictionary into a plain
Application, never starts the product App or enrollment. Both test-harness
issues were corrected before the final full PASS above.

Final Desktop artifacts:

- `3TView-Setup-preview23.exe`, SHA256
  `A2E3CABFB36D17288BEB35900D0CFE43B8581EEC304B2D82F9B3B2BFF2587744`.
- `3TView-Portable-preview23.zip`, SHA256
  `2072B2AD994E5E1849B6A11AF710294DCA937F64A3E041FCE0DA9641DB4844DB`.
- `3TView-HuongDan-preview23.txt`, `3TView-SHA256-preview23.txt`.

WPF/native binary versions, public endpoint profile, secret-file exclusions,
copied output hashes and ZIP CRC passed. The earlier internal preflight exports
were preserved inside their original release directory (desktop-preflight),
not shipped as the final Desktop export. Previous public preview versions were
not removed. No installer install/upgrade/uninstall exercise was performed in
this round; unsigned Preview and commercial release gates remain open.

Changed source areas: MainWindow chat routing; ViewerWindow minimize/focus/
restore lifecycle; SharingWindow dock XAML/code; shared ChatPanel and ChatWindow;
ChatViewModel unread notifications; DockPlacement; native input cursor policy,
window procedure and presented-state signaling; input/desktop/chat fixtures;
version.props, README, packaging helper and this report. Media codec/capture/
compositor, WebRTC packetization, server authorization and IPC v2 were preserved.

Operator next step: close old clients, install matching .23 on both computers,
manually approve a view-only session first. Verify one cursor inside video and
the local cursor over toolbar/chat/letterbox. Minimize/restore video, expand/
collapse chat; approve chat/control separately only when needed. Type in chat,
return to video, and verify input focus and held-key release. End through Ngắt
on either dock and confirm media/chat stop. Mixed DPI and an actual physical
two-computer run remain UNVERIFIED until that evidence exists. Server166 .18
does not need an update for this client milestone.
