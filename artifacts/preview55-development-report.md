# Preview55 desktop recovery and UI review — 2026-11-25

Recovery: `3tview-before-desktop-recovery55-c16454a`. Preview54 packages and
source remain intact. No166, IIS, firewall, trust-store, execution-policy,
real password-access setting, approval, actual input or UAC action changed.
Unrelated local runner changes and release40/server artifacts remain untouched.

## Evidence and limits

The operator confirmed UAC ends the remote session, while3TView remains open.
The latest12 A journals were copied under a current-user restricted `.tools`
evidence directory before normal retention can remove them. Recent samples
ended with input-delivery-failed: owner-focus/cancelled after approximately12,
6 and30 seconds, readerCause=none; another owner-input cancellation occurred
after approximately51 seconds. Packets/presentations were still progressing.
These are not evidence of fixed authorization expiry or a proven network cause.
Existing records can lose the original observation callback error when its
cancellation also cancels pending focus/input. Root cause remains OPEN.

## Changes

- Hide only the main scrollbar, retaining scroll access on small work areas.
  Partner edit displays4+4 while the model sends the normalized ID. Preserve
  logical caret position, the binding, and PIN when only spacing changes.
  Paste/history still require a separate Enter/click; changing target clears PIN.
- Display the validated optional computer-name label in tabs, tiled headers,
  accessibility names and single-session window titles. Reset to ID when the
  authenticated attempt resets. Labels never become identity or authorization.
- Remove view-only choice from customer incoming consent. Keep control+chat and
  reject, existing local password-access opt-in, server proof, throttling,
  native grants/epochs and denial behavior. No automatic grant to legacy or
  view-only peers. View-only protocol/fixtures remain for compatibility.
- Network capture previously let DXGI access-lost/access-denied/desktop-session
  loss escape the existing reconnect loop. Retry only the four duplication
  operations, only for an approved Host with an unrevoked unexpired monotonic
  lease. Reuse the existing six-attempt budget, fresh authenticated resume,
  nonce rotation and full per-attempt capture/codec/peer RAII reconstruction.
  No new pool, timeout extension, secure-desktop access or silent elevation.
  Permission/TLS errors at other operations remain terminal. Input cleanup and
  poison rules remain: uncertain cleanup cannot be interpreted as successful
  key release. Long desktop unavailability may exceed resume grace.
- Record a bounded allowlisted callback exception kind, product class, event
  type and optional source line BEFORE cancellation. No exception message,
  path, argument, ID, PIN or key is recorded. Preserve it on the final failure
  even when another thread reports cancelled first. ACK processing remains on
  the pipe reader, separate from diagnostics/UI. No timeout or queue relaxation.

## Validation

Native Release build succeeded with existing scheduler int64→double warnings.
25/25 CTest passed (42.40s); the added63 checks cover capture error policy,
authorization/role/expiry/revocation and unrelated-error rejection. They do not
switch desktop or call SendInput. Actual new network contract total is848.

Intermediate desktop build failed because a new test referenced an internal
diagnostic type; the test now uses the established reflection seam. The next
run passed233 and failed1 because the new test attempted to clear a validated
name through a setter that correctly rejects empty names. The test now uses
the real session reset. These failures are retained in local test output;
neither was used as an acceptance pass.

Desktop additions include safe-cause retention under callback cancellation,
malicious diagnostic-field filtering, real ID TextBox formatting/PIN retention,
single control-consent choice, computer-name fallback, and20 cycles of two WPF
surfaces switching columns/tabs with200 synthetic metrics callbacks. No real
capture, approval or input is driven by these fixtures. Final clean-package
test counts and artifact hashes belong in the delivery report.

Physical UAC recovery, elevated-app input, two-session >30-minute stability,
LAN/Internet latency and WinHTTP/WebIO retention remain UNVERIFIED/OPEN. No
performance improvement or fix of the initial physical interruption is claimed.

The first clean packaging run stopped at a WindowsNative local-stop fixture
failure. Windows PowerShell interpreted xUnit stderr as a terminating error,
so the old packaging helper lost the complete summary. The helper now retains
native stdout/stderr under a scoped Continue preference, then requires the exit
code and passing parsed summary as before. No test failure becomes a pass.
The isolated seven-case WinHTTP suite subsequently passed (25s); this does not
explain the first failure. Its native artifact failed during tls-constructor,
with all three opened HTTP handles closed and zero callback contexts. Keep the
unreproduced fixture failure visible; the final package needs a full fresh run.

The second full run reproduced the same single failure (241/242 PASS): fixture
stage=waiting, native stage=tls-constructor, HRESULT0x80072EE2 (12002 timeout).
The endpoint had not upgraded the socket. Since all seven isolated cases pass,
the fixed-budget native timing collection is now explicitly nonparallel with
unrelated server suites, like the existing desktop focus timing collection.
Assertions, native TLS validation, production timeouts and test count are
unchanged. This is fixture scheduling isolation, NOT a diagnosis or fix of the
operator's physical interruption. Final clean delivery results are recorded
separately; both earlier packaging attempts remain unexported.

## Reproduce

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 4
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```

Run suites serially. Full clean packaging command is in the
delivery report. Physical operator steps: `docs/preview55-guide.txt`.

Microsoft documents loss/inaccessibility of duplication across desktop changes:
[DuplicateOutput](https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/nf-dxgi1_2-idxgioutput1-duplicateoutput).
Normal processes cannot capture the secure desktop. Documented input restrictions:
[SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput).
Do not attribute the current cancellation to pipe flush blocking: documented
[PipeStream.Flush](https://learn.microsoft.com/en-us/dotnet/api/system.io.pipes.pipestream.flush?view=net-10.0)
does not establish that theory. The original callback fault still needs evidence.
