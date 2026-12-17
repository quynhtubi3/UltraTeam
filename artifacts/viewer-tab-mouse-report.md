# Viewer mouse tab selection fix — 2026-11-11

Operator reported that clicking a remote-session tab did not switch desktops
after server 166 was upgraded to preview.35 with quotas 4/1. The client style
in ViewerWindow.xaml explicitly set ListBoxItem.Focusable=False. WPF selects a
clicked ListBoxItem only after its Focus() succeeds; see the primary
[WPF source](https://source.dot.net/PresentationFramework/System/Windows/Controls/ListBoxItem.cs.html),
HandleMouseButtonDown. Setting the item to Focusable=True restores standard
mouse selection. No server, media engine, focusEpoch/inputEpoch fences or
authorization behavior changes are required.

The previous local video runner used UI Automation SelectionItemPattern.Select,
which bypassed the mouse/focus path. That evidence was valid for programmatic
selection and video presentation but insufficient for user mouse interaction.

Added ViewerTabMouseChecks to the existing STA SharingWindowTests integration
fixture. It creates the actual ViewerWindow, two RemoteSession objects, their
real WPF containers and separate native parent HWNDs, routes MouseDown from the
actual title TextBlock, and asserts list/model selection and surface visibility
for eight alternating selections. HWND identities must stay unchanged. No
session is enrolled, no engine is started, no Host is approved, no screen is
captured and no SendInput occurs. Explicit fixture teardown respects the
production requirement to retire sessions before removing live surfaces.

Before fix: actual mouse-selection assertion failed (old session remained
selected), `.tools/tab-mouse-before.log`. After fix: targeted SharingWindowTests
1/1 PASS, six seconds, `.tools/tab-mouse-after.log`. An initial test-fixture
cleanup omission left a dock open; the fixture now closes both sessions/removes
their surfaces before closing the window. This required no production change.

Release preview.36 ships matching WPF/native binaries with normal build-time
version metadata. Server 166 remains preview.35; no further server deployment
is needed for this client fix. Session duration stays unchanged. Physical video,
control isolation and mouse switching between distinct Hosts with preview.36
remain UNVERIFIED until the operator repeats the paired test. No performance
gain or real input injection is claimed from this WPF fixture.

Release completion checked 2026-11-12: build-release completed successfully
from clean source `cb6f6fd`, no skip/dirty flags; repeated desktop 137/137,
signaling 150/150 and native 17/17 PASS. Installer compilation succeeded.
`scripts/package-tab36.py` validated the public profile, clean manifest, test
counts, excluded private-key/config/test payloads, verified copied hashes and
portable ZIP CRC, and placed separate preview.36 installer/portable/guide/hash
files on Desktop. Neither server 166 nor the running client was changed.

- Installer SHA256: `AC085926A3FA4EF5E7B1DCC2E6B51EC54404DFE176B321B5C83D7607FD11DF3F`
- Portable SHA256: `CB49F312C4B1D6CAD1ACBE0BAB3D930D8D7A7AD2DC3B0CAA82C0DFDEF10C0008`

Raw build/tests/manifest remain in
`artifacts/release-tab36-a2af81fa6796494a80ea525ff0b90f64/` and
`.tools/tab-preview36-release.log`. Unsigned Preview; physical multi-Host
mouse switching/control acceptance still requires operator confirmation.
