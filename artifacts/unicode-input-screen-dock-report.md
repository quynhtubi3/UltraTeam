# Unicode input and local-screen session dock — preview.26

Recovery: `28a3824`, tag `3tview-before-vietnamese-input-28a3824`.
The user explicitly chose four-digit passwords WITH manual approval. Approval,
view/control grants, TLS/pins, fingerprint authentication and server expiration
remain unchanged. No server166 configuration or deployment changes are needed.

## Cause and implementation

Code inspection found that ViewerWindow suppresses WPF composition by handling
PreviewKeyDown/Up as raw VK events. Its anti-loop hook also suppresses synthetic
IME keystrokes. This explains the missing text-composition route; it is not a
measured defect in a particular physical UniKey installation.

A separate local **Gõ tiếng Việt** composer preserves normal Windows/local IME
text editing. It commits text through the existing reliable ordered authenticated
control SCTP channel, after explicit view-control approval and an authenticated
peer capability exchange. Old peers never advertise support, so the button stays
disabled. Both WPF/native must ship together; server .18 is unchanged.

- Strict UTF-8, <=256 bytes / 128 UTF-16 units, no C0/C1 controls; <=5 commits/s
  at each end. Existing bounded input transition queues, 500 ms expiry and
  release barriers remain. Owner inputEpoch and per-peer monotonic request IDs
  reject stale owner commands and duplicate commits. Capability/result events
  also require the current owner epoch; suspension/termination cancels pending
  acknowledgements and removes UI permission.
- The host uses documented KEYEVENTF_UNICODE down/up pairs, releases remotely
  held modifiers/buttons first, checks authorization/cancellation between units,
  tracks a partial pair's owned key-up, and fails the peer on a failed release.
  No clipboard, keyboard-layout mutation, remote commands or privilege bypass.
- Remote injections carry an ExtraInfo echo marker. The raw viewer still rejects
  all injected events; ONLY the separate composer permits unmarked local IME
  events, while rejecting 3TView-marked events. The marker is not authentication.
  The composer refuses sending if its echo hooks cannot be installed.
- One commit in flight, acknowledgement reports OS stream insertion, NOT the
  application accepting/rendering the text. After 3 s without confirmation the
  draft remains and the user must inspect the target before retrying. No automatic
  resend after a possibly applied commit. Partial insertion also retains the draft.
  Text and acknowledgements are excluded from support journals/history.

The viewer dock previously intersected monitor work area with the viewer window
rectangle. Removing that intersection puts both roles at their local monitor's
bottom right, preserving taskbar/work-area and per-monitor DPI handling. The small
bar has only the title/unread/+ or − controls; no disconnect X. Explicit Stop
remains in the expanded dock, main window and viewer toolbar. Window close still
collapses the dock; only engine teardown closes it.

## Validation scope

Native contracts use mock injectors, NEVER actual SendInput. Cases cover Vietnamese,
combining text/surrogate representation, malformed UTF-8, controls/limits, deny,
rate limits, modifier cleanup, zero/partial insertion, owned Unicode-up retry,
per-unit cancellation, replay, expiry, capability and inputEpoch reset.
Managed tests cover strict text validation, unknown/old capability, stale results,
single-flight delivery, timeout without retry, revocation cancellation and echo
filter policy. The real WPF STA suite tests the unprivileged/disabled composer,
clearing its draft on close, dock location outside a small viewer, absence of X,
12 viewer lifecycles and existing bubble/scroll/SCTP chat regressions.

## Executed release validation — 2026-11-09

Source commit `3665d9e470d9205ba29ddd3ab7536619ce5aa0a3`, clean manifest
(`sourceDirty=false`). Full Release build/package completed, exit 0.

| Suite | Actual result |
| --- | --- |
| Signaling xUnit | 130 passed, 0 failed, 0 skipped; 24 s |
| WPF/managed xUnit | 93 passed, 0 failed, 0 skipped; 24 s |
| CTest | 15 passed, 0 failed; 22.90 s |
| Native input mock contracts | 1,222 checks; no actual SendInput |
| Self-contained WPF + native versions | Both 1.0.0-preview.26 |
| Installer + portable | Inno compile exit 0, matching copies, ZIP CRC PASS |

Native build retains existing C4244 scheduler conversion warnings. Managed build
reported zero warnings/errors. Existing CTest includes real local captured-desktop
IDR recovery and local ICE/DTLS/SCTP chat; those are not physical Unicode input
acceptance. No actual desktop approval or OS input was automated.

Release root: `artifacts/release-3tview/unicode-preview26-b106f63a5ce6410ca88845ca9078f4a7/3TView-1.0.0-preview.26`.
Raw `tests-server.log`, `tests-desktop.log`, `tests-native.log` and
`release-manifest.json` are retained there. Release console log:
`.tools/unicode26-release-build.log`. Real WPF dock images from the final test run
are indexed by `.tools/session-dock-preview-root.txt`; they contain fixture data.

Desktop outputs (unsigned Preview):

- `3TView-Setup-preview26.exe` — SHA256
  `838A24BAD0ECF38E156419E68C9AFB61A871732D036A53EFEB744AD33BDB71AF`
- `3TView-Portable-preview26.zip` — SHA256
  `362BB24097E3CD91A00551611BA4D72B737638BEE0206499BDED793482A5BA7D`
- `3TView-HuongDan-preview26.txt`, `3TView-SHA256-preview26.txt`.

`scripts/package-unicode26.py` checked the real release manifest/test counts,
public service profile, absence of private key/config/test executables, copy
hashes and archive CRC. Existing Desktop packages were not overwritten/deleted.

Changed implementation: `native/network/input.h`, `desktop_pipe.h`, `transport.cpp`;
managed `Services/TextInputDelivery.cs`, `NativeEngine.cs`, `MainViewModel.cs`;
`ViewerWindow`, `SharingWindow`, `InjectedInputFilter`, new `TextInputWindow`;
`tests/input_tests.cpp`, managed `TextInputTests.cs`, `SharingWindowTests.cs`;
version.props, release copy helper, guide, README and engineering rules.

## Open gates and limitations

This is compose-then-send, NOT transparent IME forwarding in the raw viewer.
Physical two-computer Unicode input, UniKey/Windows IME behavior, mixed-DPI
monitors and app-specific handling remain **UNVERIFIED**. UIPI/UAC restrictions
apply; some raw-input applications do not support Unicode packets. Acknowledged
SendInput can still be ignored by an application; it is not visible-text proof.
Existing physical LAN/Internet/hardware/performance and WinHTTP/WebIO retention
release gates remain open. No new FPS, latency or leak-free claims.

Microsoft API reference: [SendInput](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput),
[KEYBDINPUT](https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-keybdinput).

Reproduce locally (Windows, toolchains/dependencies already provisioned):

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 2
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```
