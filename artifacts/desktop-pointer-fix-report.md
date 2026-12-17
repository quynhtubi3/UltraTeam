# Embedded viewer pointer correction — 2026-11-02

User reported being unable to click remote applications/taskbar. No active paired
session was available during diagnosis, so this report does not attribute every
reported failure to a single cause or claim physical A/B retest success.

## Confirmed code defects

`forwardViewerMouse` performed viewport hit testing before checking the Windows
message type. Once `view-control` was granted, unrelated window messages whose
LPARAM did not map into the video were consumed with a zero return value. For
`WM_NCHITTEST`, zero means `HTNOWHERE`, preventing normal mouse targeting of the
embedded video. Rendering, destruction and sizing messages could also be swallowed.

A button-up outside the video rectangle was discarded before releasing capture
or forwarding the up transition. This could leave a drag/button held until later
cleanup. A count also did not identify individual held buttons.

## Focused change

- Admit only supported mouse messages before any coordinate interpretation.
- Preserve `DefWindowProcW` handling of hit testing and other window messages.
- Track individual mouse buttons with `ViewerPointer`.
- Deliver an owned button release outside the image using clamped image coordinates.
- Release held remote input when Windows capture is unexpectedly lost.
- Preserve explicit host `view-control` approval, view-only rejection, authenticated
  session/data channel, OS SendInput restrictions and existing media pipeline.

Files: `native/network/input.h`, `native/network/main.cpp`,
`tests/network_tests.cpp`, `.gitignore` (exclude generated release), this report.
No firewall or trust-store changes.

## Executed verification

- Release native build: PASS after fixing a namespace qualification in the new
  test. Initial build failed on that test; no failing binary was packaged.
- CTest: 11/11 PASS, including real GPU resource regression.
- Network contracts: 106 checks PASS. New fixtures cover window-message filtering,
  letterbox rejection, bottom-edge clicks, out-of-viewport release and multi-button
  ownership. Fixtures are not proof of real remote input delivery.
- Signaling managed tests: 65/65 PASS.
- Desktop managed tests: 29/29 PASS.
- `git diff --check`: PASS (Git reports normal LF/CRLF conversion notices).

Commands (repository root):

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 2
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test server/NovaRemote.Signaling.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test desktop/NovaRemote.Desktop.Tests -c Release --nologo
```

## Required manual verification — UNVERIFIED

Update the viewer engine, reconnect, and have the host explicitly select
**Chấp thuận điều khiển**. Confirm the viewer says **ĐIỀU KHIỂN**, then click a
normal, non-elevated application and taskbar target. Test a drag outside the video,
release, resize/fullscreen, then disconnect. A view-only session must remain inert.
Never approve automatically or bypass UAC/UIPI. No physical-computer performance
or Internet readiness claim is made by these regressions.

## Packaged update

Self-contained publish and Inno Setup compilation completed successfully using
the existing project and installer definition. Package metadata explicitly records
the parent revision plus `sourceDirty=true`, patch `embedded-pointer-20261102`,
unsigned Preview and physical-pointer-retest `UNVERIFIED`. No public service
configuration or machine-specific credentials were bundled. The packaged engine
SHA256 matches the native engine built and tested above.

Desktop handoff: `NovaRemote-SuaLoi-Chuot-20261102.zip`, containing only the
installer and Vietnamese update instructions. The installer SHA256 is
`611612180AFDA88334E08C51174A263D5826877816BE113CEA6E28D0E0FDEF7C`;
the copy inside the ZIP was rehashed and matched. The existing installed runtime
is not replaced until the operator runs the update. No installer upgrade or
physical remote click after this update has been claimed as tested.
