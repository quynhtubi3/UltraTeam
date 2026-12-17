# Taskbar identity and Settings-only theme — preview.14

Requested 2026-11-05: combine the application-lifetime PIN, corrected taskbar icon
and relocation of theme controls into one update. Recovery checkpoint:
`3tview-before-shell-theme-645e033`.

## Evidence and change

The installed shortcut targets on A pointed to the per-user installed preview.12
executable. Their IconLocation was empty (`,0`). No matching pinned taskbar link
was found in the inspected current-user pinned directory and no product process
was running during inspection, so the exact cached taskbar state in the supplied
screenshot was not reproduced at that point. The earlier preview.12 PE icons had
already matched the supplied logo. Do not label the historical screenshot's
cause as conclusively established from these facts alone.

The application now sets the stable process AppUserModelID `ThreeTView.Desktop`
before creating windows. The installer uses the same ID for Start Menu/Desktop
shortcuts. Those shortcuts and the uninstall entry reference a real, versioned
ICO in the installed Assets directory, rather than relying on a cached implicit
executable icon. This uses existing Win32/Inno APIs, with no new framework,
Explorer restart, global icon-cache deletion, pinning/unpinning or changes to
other applications' shortcuts. Existing legacy pins on other computers still
require visual qualification; a fresh matching shortcut is not evidence that
every historical Shell cache has been refreshed.

References:
- https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-setcurrentprocessexplicitappusermodelid
- https://jrsoftware.org/is6help/topic_iconssection.htm

The main toolbar no longer has a theme button. Existing dark/light controls
remain exclusively in Settings, with automation IDs and immediate persistent
application. The dialog title is now simply Settings. Selecting a theme does
not save or change signaling configuration or disconnect a session.

Application-lifetime PIN behavior from preview.13 is preserved unchanged. The
combined release still requires a matching upgraded server for application PINs;
it does not silently disable server authorization expiry or Host approval.

## Verification

Pre-version desktop suite: **55/55 PASS**, including an actual shell32
Set/GetCurrentProcessExplicitAppUserModelID round trip and real WPF Settings
theme-click events. The WPF fixture also constructs the real main window without
showing it and checks the duplicate toolbar button is absent. No enrollment,
capture or remote input occurs in that fixture. An initial fixture failure was
caused by its missing BooleanToVisibilityConverter resource; adding the real
required converter fixed the fixture and the suite passed.

## Final release and actual Windows checks

Clean release source `2a16235`: native Release build PASS, **122/122 signaling,
55/55 desktop, 12/12 CTest PASS**. Self-contained desktop/server publication and
the unsigned Preview installer compiled successfully. The published payload
contains `Assets/3TView-1.0.0.13.ico`; manifest hashes/public-only configuration
were independently verified before handoff.

The real published preview.14 EXE was launched in an isolated diagnostic profile
on A. UI Automation confirmed the toolbar toggle absent, opened Settings, invoked
the actual dark-theme control and verified `theme.txt` persisted. Closing and
reopening the same profile retained the preference; both fixture processes
exited normally. A taskbar-only capture was visually inspected: the preview.14
button showed the red 3TSoft logo while the separately running installed
preview.12 retained the old green group icon. Raw ignored evidence is under
`artifacts/desktop/shell-ui14-c4ad115fa6f44ec08d10dcdfffa4a99f/taskbar.png`.
This is direct local taskbar evidence, not physical remote-video acceptance.

The first UI automation attempt failed to discover the owned modal Settings
window through RootElement children. Enumerating the verified fixture's HWNDs
found it and the actual UI checks then completed; no Host approval was performed.
The installed user process was not closed or replaced.

A shortcut-only installer wiring smoke used the production Inno script, a real
apphost/icon subset and a separate random installer AppId. Its first attempt
incorrectly relied on `/GROUP` despite the disabled group-selection page; Inno
used the default product group and overwrote the two normal Start Menu links.
Qualification uninstall removed those links. The application link was restored
from the matching existing Desktop link; the uninstall link was recreated for
the unchanged installed uninstaller. The normal installed preview.12 EXE still
matched its release manifest and the normal uninstall registration remained.
No application/profile files, device identities or server configuration were
changed. This was a test-harness mistake, not a release-installer defect.

The corrected qualification installer used a distinct compiled ProductName as
well as a separate AppId. Installation verified the actual shortcut target,
versioned icon path, icon bytes, `System.AppUserModel.ID=ThreeTView.Desktop`, and
uninstall icon entry. Qualification uninstall completed and both restored normal
Start Menu link hashes were unchanged across that second test. This is a
shortcut-wiring smoke, not a full customer installation test; the separate real
EXE launch above used the complete self-contained customer payload.

## Combined handoff

- `3TView-Setup-preview14.exe`: customer installer on Desktop.
- `3TView-CaiDat-preview14.zip`: 46,252,916 bytes; SHA256
  `A59CD8902055AEFA7AEF565019630EAE748E388166590C42A44F9CC296356B2D`.
- `3TView-Server166-preview14.zip`: 50,277,706 bytes; SHA256
  `FDE03CDA9F9A55CC67DE9941123057601C88DB6AD3C8479F0452BF9610E45A0C`.
- `3TView-CapNhat-TronBo-preview14.zip`: 97,082,642 bytes; SHA256
  `800F093E3513B075FEE4EE3FDD97B60ABCF893F4E6510219512D2BCD3974A3C5`.
  Contains the client installer/guide and a separate server ZIP, scoped updater,
  operator launcher and checksums. Reopened and every entry verified.

The operator updater is syntax-checked only, not executed. It verifies the
server ZIP before optional fresh extraction, requires the existing private
configuration and confirmed preview.12 PID 42720, verifies package hashes and
ownership, takes a protected stopped-state backup and requests `UPDATE-ALL`
confirmation before switching the loopback backend. The launcher does not use
ExecutionPolicy Bypass. Script SHA256:
`452AF8EEDFDFB284D31DE07C17784A367018EBE8A80C25AF1AF88EAE83E8F51E`.
No remote server, firewall, IIS, certificate store or TURN setting was changed.
PowerShell effective policy remains Restricted on A. Production preview.14
rollout, other machines' legacy pins, physical sessions and commercial gates
remain UNVERIFIED; no new video-performance claim is made.
