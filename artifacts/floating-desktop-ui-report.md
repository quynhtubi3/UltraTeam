# Independent Desktop panel and partner history — 2026-11-19

## Checkpoints and preserved work

Recovery checkpoint: `401078c` / tag `3tview-before-independent-dock-preview46`.
This preserves the previously uncommitted preview43–46 work; it is not a release
qualification. The pre-existing `scripts/desktop-local-e2e.ps1` edit and
`artifacts/release40/` have been left untouched. No server166 deployment,
installer installation, firewall, TLS, trust-store or network configuration changes.

## Implemented

* One independent `SharingWindow` shared by incoming/outgoing chat contexts.
  No Remote Viewer Owner, geometry/state/activation subscriptions, or position
  derived from its rectangle. Hiding, moving and minimizing Viewer leave the
  panel visible in its own desktop position. Only the explicit header action
  returns to video; collapsing/closing chat does not restore Viewer or end a session.
* Compact 34-DIP tab with the existing 3TView logo. Drag either the tab or header;
  captured non-modal positioning preserves the earlier DragMove crash fix.
  Right-click: left/right edge, free position, always-on-top and auto-collapse.
* Monitor work-area clamping in physical pixels, current per-monitor DPI for
  WPF dimensions, normalized saved position and nearest-monitor fallback.
  `dock-ui.json` stores UI preferences only: position, edge, height, expanded
  state, Topmost and auto-collapse. No session state is restored from it.
* Auto-collapse after 20 seconds without interaction, with a single timer;
  typing, drafts, pointer-over and modal dialogs suppress collapse. Timer stops
  and detaches on close. No viewer subscriptions to leak across reconnects.
* Rounded panel with 96% background alpha and fully opaque content. This is
  the lightweight fallback, not a claim of Acrylic/Mica support. No blur shader,
  backdrop API, global timer-resolution change or media rendering change.
  Opening uses an 80-ms content fade only when Windows client-area animations
  are enabled and High Contrast is off; no video/window geometry animation.
* Partner search next to the remote-ID input. Up to 100 recent successful video
  partners, ordered by last connection; individual delete and confirmed clear-all.
  IDs are DPAPI CurrentUser encrypted under the application's restricted local
  store. Only a presented video session creates a partner entry. Selecting an
  entry fills ID, clears the password and does not connect automatically.
* No PIN is stored. Consequently there is no stale saved credential to replay.
  UI explicitly requests the partner's current PIN rather than guessing validity.
  Hostnames are not supplied by the current authenticated protocol; this change
  does not invent or transmit them. Search supports names when available in the
  local model. Partner data is excluded from support exports.
* Copy ID/password use vector copy icons with independent templates, 32-DIP hit
  targets, Vietnamese tooltips/accessibility names and a copy feedback line.
  Existing copy commands and 30-second clipboard clearing remain in place.
* Removed the bottom MainWindow session-status card only. MainWindow remains
  700×500 with the same branding, two sections, themes and connection controls.
  Session/view-model state and Viewer/Host stop commands remain intact.

## Security discrepancy found during inspection

The uncommitted preview46 checkpoint had removed negotiated password-access
proof checks, enabled access by default/migration, and retained it after Stop-all.
These contradicted the replacement AGENTS.md supplied on 2026-11-19.
The earlier `b296b89` policy/owner fencing and regression checks were restored:
local explicit opt-in AND server capability AND per-request proof; default manual;
Stop-all disables policy. Settings notice matches these semantics. No signaling
protocol/server logic was changed by this UI task. The original changes remain
recoverable in `401078c` rather than being discarded.

## Verification and reproducibility

Commands run from the repository root:

```powershell
& .\.tools\dotnet10\dotnet.exe build desktop/ThreeTView.Desktop -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo --logger 'trx;LogFileName=floating-ui-final.trx' --results-directory artifacts/desktop/floating-ui-tests
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo --logger 'trx;LogFileName=floating-server.trx' --results-directory artifacts/desktop/floating-ui-tests
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure -LE interactive-desktop
```

Desktop Release build: PASS, zero errors/warnings in the application. Full
Desktop regression repeatedly reached **205/205 PASS**. The final run after the
resize/drag persistence optimization recorded **204/205 PASS, 1 FAIL**:
`NativeFocusPipeTests.ActualOwnerPipeAcknowledgesFocusWithoutGrantingControl`
received EndOfStream while waiting for the native fixture's rejected-text reply.
Isolated repeat: **1/1 PASS** in 641 ms. The new UI/DPAPI/panel lifecycle checks
passed in that final full run too. Native focus/pipe source was not changed here;
root cause of this intermittent native fixture exit remains OPEN. Retain
`floating-ui-007defd.trx` and `floating-focus-isolated.trx`, not only earlier green
runs. The existing FocusBurstTests.cs:69 CS4014 warning is still present in the
test project. No claim that every regression passed on the final run.

Full server regression: **239/240 PASS, 1 FAIL**. In the WindowsNative local-stop
case, one of three probe iterations recorded localStopSent=true but
localStopConfirmed=false (total stop time 269.442 ms). Isolated repeat of the
entire NativeSignalingStopTests group: **6/6 PASS**, with all three local-stop
confirmations true (total 16.536 ms). This is an intermittent confirmation
failure, not an established root cause or a UI fix. No signaling/server/native
source was changed during this UI milestone. It remains a qualification concern;
do not present the original full run as passing or ship based on the repeat.

Native CTest against the existing preview46 Release binaries: **23/23 PASS**, in
29.50 seconds, excluding **two** interactive-desktop tests. Raw CTest output is
retained in `build/network/Testing/Temporary/LastTest.log`. Desktop/server TRX
evidence is under `artifacts/desktop/floating-ui-tests/`, including the failed
full server run and successful isolated repeat.

Two intermediate UI runs had 201/202 passing: an over-strict assertion expected
a zero native owner HWND. WPF legitimately uses its hidden helper when
ShowInTaskbar=false. The final test checks both managed Owner=null and that the
native owner is not Viewer, plus real visibility/position across hide, move and
minimize. No unsupported native owner manipulation remains.

Existing Desktop tests include actual WPF chat controls exchanging messages
through the native ICE/DTLS/SCTP fixture, compact multi-chat/file fixtures,
authorization/epoch/cancellation and repeated native child-HWND lifecycles.
These fixtures do not enroll real devices, approve a real Host, capture desktop,
or inject actual mouse/keyboard input. New tests cover DPAPI bounds/deletion/
corruption, search/select-only UI, persistent panel preferences, negative-monitor
coordinates/oversized windows and idle interaction/draft suppression.

UI renders (synthetic fixture data, not remote desktop acceptance):

* [MainWindow before](desktop/floating-ui/main-before.png)
* [MainWindow after](desktop/floating-ui/main-after.png)
* [Expanded panel](desktop/floating-ui/dock-expanded.png)
* [Compact tab](desktop/floating-ui/dock-compact.png)

Before-render source is `401078c:desktop/ThreeTView.Desktop/MainWindow.xaml`, saved
locally as `.tools/floating-main-before.xaml`; the fixture strips event handlers
and never initializes/enrolls a Host. After uses the actual shipping XAML.

## Open gates and manual checks

UNVERIFIED: physical mixed-DPI monitors, hot unplug/RDP display changes, real
two-computer control/reconnection and long-run resource/performance impact.
No fresh FPS, latency or leak-free claims. The interactive desktop GPU CTest is
excluded from this UI-only regression run. The attended desktop E2E runner was
not launched: it needs operator consent and real desktop approval; native chat
fixture coverage does not replace it. Real clipboard integration is also a manual
check; UI binding/icon tests do not read or overwrite the operator's clipboard.

Manual sequence: start a real approved session; move/hide/minimize Viewer; drag
the tab across monitors; right-click edge/Topmost/auto-collapse; type a draft and
verify it stays open; reconnect and verify exactly one panel; close/reopen the app
and check position. Search/select history must fill ID only. Copy buttons must
copy the intended fields. Viewer disconnect and Host Stop-all must still end
their authorized sessions. Receiver file consent must still appear.

No new installer or public readiness claim is included in this UI milestone.
The two intermittent native integration failures above are additional release
qualification blockers; isolated green repeats do not close them.

## Changed files

* `AGENTS.md`
* `desktop/ThreeTView.Desktop/MainWindow.xaml` and `.xaml.cs`
* `desktop/ThreeTView.Desktop/Services/DockPreferences.cs`, `PartnerStore.cs`,
  `PasswordAccessPolicy.cs`
* `desktop/ThreeTView.Desktop/ViewModels/MainViewModel.cs`, `HostParticipant.cs`
* `desktop/ThreeTView.Desktop/Views/DockPlacement.cs`, `SharingWindow.xaml`,
  `SharingWindow.xaml.cs`, `PartnersWindow.xaml`, `PartnersWindow.xaml.cs`,
  `SettingsWindow.xaml`
* `desktop/ThreeTView.Desktop.Tests/DesktopPreferencesTests.cs`,
  `FloatingDesktopChecks.cs`, `SharingWindowTests.cs`,
  `PasswordAccessPolicyTests.cs`, `PasswordAccessOwnerChecks.cs`
* `artifacts/floating-desktop-ui-report.md`

Implementation source checkpoint: `007defdeff4c2ffa90fdbe2a8e194fbfe8051e14`,
tagged `3tview-independent-dock-ui`. This is not a passed release checkpoint.
No version increment or new installer was made as part of this UI-only work.
