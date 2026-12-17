# Preview51 review of Qoder preview50

Recovery: `3tview-before-preview51-input-cursor` / `a97a3a0` preserves the
previously uncommitted manual-window and Qoder cursor work. This is a source
checkpoint, not certification of preview50. Unrelated local runner edits and
release40 artifacts were excluded.

## Input investigation

The existing preview50 desktop suite passed 218/218. Its UI fixture did not
exercise returning from toolbar focus to video in the first newly opened window.
An added synthetic-session assertion reproduced input remaining disabled after
focusing LayoutSelector and delivering the native activation notification
(`focus-recovery3.trx`, ManualWindowChecks line27). No SendInput, real enrollment,
Host approval, or capture was performed by that fixture.

Window-level keyboard focus is insufficient: focus can remain on local chrome,
which correctly gates remote input OFF. A dedicated focusable SurfaceHost now
receives keyboard focus at first load, restore, and video activation. Activation
can also recover when the native foreground root has activated before WPF's
Activated notification. Background requests, hidden surfaces and closed sessions
remain fenced. The activation click is never forwarded to the Host. Native
focus ACK, inputEpoch/focusEpoch and the bounded OFF/ACK/ON router are retained.

The fixture now verifies first-window input intent, local-toolbar suppression,
video recovery, stable native parent handles, per-window closure, independent
selection and splitter ratios. Activation checks await actual WPF activation
rather than assuming a single dispatcher pump synchronously activates a window.
An earlier attempted unconditional Win32 foreground guard rejected synthetic
header activations and was corrected; an intermediate run also exposed the
fixture's asynchronous activation assumption. These failed runs are retained.

This establishes one reproducible local focus failure, not proof that every
physical first-session failure has this cause. Paired human input remains open.

## Cursor findings and changes

- Qoder's AND=1/XOR=1 monochrome conversion painted opaque white. Thin text
  cursors can disappear on white backgrounds. Use a black core and one-pixel
  white halo inside the original bounds. Keep original hotspot and size.
  Alpha-only wire format cannot reproduce desktop-dependent XOR exactly;
  this is explicitly a contrast approximation.
- Correct GetDIBits usage: do not select the source bitmap into its DC.
- Include width/height in cache identity in addition to pixels/hotspot.
- The previous cache capped dictionary entries but still allocated uncached
  HCURSOR handles forever after filling. Cap creation at64 and use a shared OS
  arrow on overflow. No in-use handle is destroyed. This trades rare custom
  shapes after saturation for bounded process-lifetime retention.
- Reject reserved wire flags and oversized cursor messages; cap retries even
  when a failed capture marks the sampler dirty.
- Apply asynchronous cursor updates only while WindowFromPoint identifies the
  actual video HWND. They must not replace the cursor over chat/toolbars/other
  windows. Do not modify global ShowCursor state.

Native tests cover real standard cursor capture/wire/icon round trips, original
hotspots, light/dark contrast pixels, reserved flags, dimension identity, send
retry and cache overflow with more than1000 updates. These are local API/contract
checks, not physical multi-DPI display acceptance.

The first packaging run was stopped by chat_local_sctp. Its cursor fixture
sent 256x256 BGRA plus a12-byte header (262156 bytes), exceeding the production
200000-byte cap, and used the old pixel/hotspot-only hash. With receiver byte
validation enabled this caused a15-second wait, reproduced in a targeted rerun.
The fixture now sends256x195 (199692 bytes), verifies current frame identity and
matching hotspots, and keeps actual ICE/DTLS/SCTP delivery. An intermediate
assertion still expected the old hotspot and was corrected. A separate negative
case verifies that valid per-axis dimensions cannot bypass the total byte cap.
No network timeout or permission limits were relaxed to make the test pass.

## Reproduction

```powershell
.tools/dotnet10/dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release --parallel 2
.tools/cmake/cmake/data/bin/ctest.exe --test-dir build/network -C Release --output-on-failure
.tools/dotnet10/dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```

Final package results and hashes are recorded separately in the delivery report.
No server166, TLS, firewall, TURN, approval/password policy, session-duration or
authorization changes. No claim of improved measured FPS/latency, complete leak
freedom, or physical Internet qualification. Existing WinHTTP/WebIO retention,
multi-monitor DPI, long soak and real concurrent input gates remain open.
