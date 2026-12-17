# Tiled remote viewer — preview.47, 2026-11-19

Recovery: `3tview-before-tiled-view-b492bee`. Existing installed app untouched;
the owned idle diagnostic app was closed gracefully before rebuilding. Preserve
the unrelated E2E-runner edit and release40 artifacts.

Implemented four viewer layouts: tabs, automatic tiling (two side-by-side;
three/four in 2×2), one horizontal row, and one vertical column. Existing limit
of four outgoing sessions and server quotas remain unchanged. Each visible tile
has a selectable title/permission header; selected state is explicit. Fullscreen
retains layout. Closing a participant rearranges remaining tiles.

NativeSurface HWNDs stay attached to the same WPF parent for their whole native
worker lifetime. Grid row/column positioning changes only; no reparent, duplicate
decoder, capture/encoder changes or WPF video processing. Layout definitions are
cached across selection changes. Native client-rectangle sizing and aspect-ratio
mapping remain the existing implementation.

Selecting a tile goes through MainViewModel's existing bounded OFF/ACK/ON focus
router. The native activation click is consumed, never forwarded as control.
Inactive/closed/hidden session activation is ignored. The layout picker and
other local controls suppress remote keyboard input; clicking the selected video
can restore WPF root focus. Permission, inputEpoch, focusEpoch and cleanup fences
are unchanged. Chat selection remains independent. Tile event handlers detach on
session removal/window close. No mouse/keyboard broadcast was added.

Tests add eight layout cases, two invalid-capacity cases, and extend the existing
STA fixture with real native HWND retention/parent checks across layouts,
two/four visible tiles, selectable headers, inactive-native activation,
view-only rejection, minimize/restore, participant removal and final cleanup.
Snapshots under `artifacts/desktop/tiled-view/` use synthetic named sessions and
blank native surfaces; they are not actual multi-computer video acceptance.

An initial run passed 216/217: the new fixture incorrectly cast a void reflection
call to Task. Corrected the fixture. Subsequent complete Desktop run: 217/217
PASS. Application Release build: zero warnings/errors. Existing test-project
FocusBurstTests.cs:69 CS4014 warning remains. Final release tests are recorded in
the release manifest and delivery report.

Physical multi-machine tiled video/input, mixed-DPI, throughput and long soak
remain UNVERIFIED. Rendering four streams raises decode/render/bandwidth demand;
no FPS/latency improvement or shared encoding is claimed. Ordinary tab mode is
available for one large view. Packaging is an unsigned Preview for operator tests,
not public/commercial release qualification. No server166 change is performed.

Main changed files: ViewerWindow.xaml/.xaml.cs, new Views/ViewerLayout.cs,
ViewerLayoutTests.cs, TiledViewerChecks.cs, SharingWindowTests.cs,
ViewerTabMouseChecks.cs, version.props, docs/preview47-guide.txt, release exporter,
this report and AGENTS.md continuation note. See guide for end-user steps.
