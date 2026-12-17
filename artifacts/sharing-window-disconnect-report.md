# Sharing window and disconnect diagnostics — preview.5

Recovery baseline: 0904d35 (preview.4 client handoff). Changes are limited to
sharing-window behavior, bounded end-reason diagnostics and release versioning.
The media engine, authorization expiry, transport and server configuration are
preserved.

## Observed evidence

The A-side existing journals show a relay connection and H.264 transmission.
One session streamed from 17:26:23.628 to peer closure at 17:32:00.558 UTC;
resume ended at 17:32:21.483. Another streamed from 17:34:00.723 to termination
at 17:35:38.175 UTC. Old journals did not record session-ended reasons, so the
original trigger (remote exit, expiration, network interruption or local stop)
cannot be conclusively determined. This is not evidence of a universal 60-second
cutoff. A-side encoded/sent frame counts are not B presentation benchmarks.

Confirmed code behavior: closing the sharing banner used to call
DisconnectAsync. This can terminate an otherwise healthy session when the host
tries to dismiss the indicator; it is not proof the operator did that during
either observed session.

## Changes

- X/Alt+F4 and Thu gọn minimize only the sharing indicator to the Windows taskbar.
  It remains discoverable/restorable, and the main-window title identifies sharing.
  Streaming/reconnect state updates do not repeatedly restore the banner.
- Dừng chia sẻ remains the explicit immediate disconnect action. Engine/session
  termination still closes the indicator; no unattended/hidden access is added.
- Record allowlisted session-ended reasons, failed flag and remaining approved
  authorization duration. Native emits explicit expiry, local-owner stop and
  diagnostic run-duration end reasons. No IDs, passwords, SDP or keys are added
  to the journal. Existing record and file-size limits remain.
- Native owner stop denotes an owner IPC request, not proof of a human button
  click. A peer-disconnected reason alone does not prove why the remote app left.

## Verification

Desktop tests executed: 41/41 PASS, including a real STA WPF window close,
minimize/restore and engine-close regression with no native capture/input/session.
Diagnostic allowlist tests include secret omission and invalid duration rejection.
Final packaged native/server test results are recorded in the release manifest.

Final Release build and package PASS: server 115/115, desktop 41/41, native
CTest 12/12. Self-contained WPF/native payload and unsigned internal-test Inno
installer compiled from clean source 5011cbe5abbb. Assembly version remains
1.0.0.0; file version 1.0.0.4; application version 1.0.0-preview.5.
Desktop handoff: `3TView-CaiDat-preview5.zip`, 46,143,079 bytes,
SHA256 `97891F1C5FFA6BF995AC64751B80C8F4E42962DBD161F7A49FB6F44CEF3C3586`.
Archive extracted into a fresh directory and all bundled SHA256SUMS entries
verified. No private profile/credential/key/PFX is bundled. Existing process,
firewall, trust store and server were not changed; process policy remains
Restricted. Install the update before expecting new sharing-window behavior.

Not re-executed here: paired physical-machine disconnect reproduction, TURN
video presentation on B, revocation/reconnect acceptance and long-duration
resource checks. These remain UNVERIFIED for this revision. WinHTTP/WebIO event
retention and the previously observed idle application shutdown hang remain open.
No claim is made that all spontaneous disconnects are fixed.

Reproduce builds/tests from repository root:

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 2
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```

For a manually approved live session, minimize/close ONLY the sharing banner,
verify the viewer continues, restore the indicator from the taskbar, then test
Dừng chia sẻ. If a spontaneous end recurs, retain paired session-events.jsonl
and media.csv in each role's diagnostics directory. Do not send credentials or
raw desktop captures. No new host approval or remote input was automated.
