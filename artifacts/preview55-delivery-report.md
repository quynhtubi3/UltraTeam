# Preview55 delivery — 2026-11-25

Shipping source: `6026c0cf06152b053b33634d91ed3518790976e6`, tag
`3tview-preview55-delivery-source`. Recovery:
`3tview-before-desktop-recovery55-c16454a`. Detached clean worktree:
`.tools/release55-delivery`; application1.0.0-preview.55, file1.0.0.55,
sourceDirty=false. Preview54 artifacts and the unrelated local runner changes
are preserved. No server166 deployment or OS security-setting change occurred.

## Desktop artifacts

|File|Bytes|SHA256|
|---|---:|---|
|3TView-Setup-preview55.exe|45907010|773B5D01F555022E6E7A35EF723B38CE6C362AB9C5524A1735DD6FAD45426C49|
|3TView-Portable-preview55.zip|61442206|25631C221812AC2F6F432ED4868ADD36874BC036B34BB727DA0EA6664DD98F72|
|3TView-HuongDan-preview55.txt|3534|C6EB553073F733EBD3C16F6838901736A8377EFB1D4CDD982F721B41E176EEDB|

Also `3TView-SHA256-preview55.txt`. Public production WSS profile only; no
private certificate, token, host credential, remembered PIN vault or PDB is
included.257 payload sizes/hashes, every ZIP member hash and ZIP integrity
verified by `scripts/package-desktop-recovery55.py`. Native engine exactly
matches the tested build: `D6B7C9DE4FF7CC9F786BC1F098652A9153240D0C5CE696A297E2BC38942A4BE7`.
Self-contained win-x64 publish and Inno installer compilation PASS. Unsigned
preview; installer execution on another physical computer remains UNVERIFIED.

## Final results

- Server242/242 PASS (1m10s), desktop234/234 PASS (51s), native25/25 PASS
  (35.19s), zero skips in the final clean packaging run.
- Native network contracts848 PASS, including63 capture-retry policy checks.
- Real WPF ID textbox formats4+4 without clearing the same target's PIN;
  target changes still clear it. Main scrollbar hidden, scrolling retained.
- Peer computer name updates tab/tile/single-window title and resets to ID;
  names remain advisory.20 columns/tabs cycles and200 synthetic metrics
  callbacks pass without ending the two fixture sessions. No real input/media
  acceptance is implied by this fixture.
- Only the control+chat and reject buttons remain in customer consent. Manual
  default, local password-access opt-in and authenticated server proof remain.
- Callback exception cause survives later input cancellation in the regression;
  exported diagnostic scalars strip arbitrary exception text/fields.
- Packaging helper fixture rejects native exit7, retains stdout AND stderr and
  restores ErrorActionPreference. The exit-code/summary release gates remain.

Earlier internal candidates at a5b09be and9befaf8 were NOT exported. Their
packaging runs hit one native localhost TLS timeout (full second run241/242).
All seven cases passed in isolation. The final source runs the fixed-budget
native timing collection nonparallel with unrelated server tests, preserving
TLS validation, native timeouts and every assertion. This does not prove a
production-network cause or resolve the reported physical interruption.
See [development report](preview55-development-report.md) for retained failures.

## Implementation files

- `native/network/desktop_recovery.h`, `native/network/transport.cpp`,
  `tests/network_tests.cpp`: approved unexpired Host duplication loss uses
  existing bounded authenticated resume and RAII reconstruction.
- `desktop/ThreeTView.Desktop/MainWindow.xaml`, `.xaml.cs`,
  `ViewModels/MainViewModel.cs`: scrollbar and editable ID grouping.
- `ViewModels/RemoteSession.cs`, `Views/ViewerWindow.xaml`, `.xaml.cs`:
  advisory computer-name titles; `Views/IncomingWindow.xaml`: consent choices.
- `Services/NativeEngine.cs`, `OwnerCallbackFault.cs`, `SessionDiagnostics.cs`:
  privacy-safe original observation-fault evidence before cancellation.
- Desktop UI/input diagnostics regressions; `NativeSignalingStopTests.cs`
  collection scheduling only; `scripts/build-release.ps1` failure-log retention;
  version metadata, guide, export checks and engineering reports.

## Physical acceptance still open

|Criterion|Status|
|---|---|
|UAC/desktop switch recovers actual remote video|UNVERIFIED|
|Controlling an elevated application|UNVERIFIED; documented integrity restrictions apply|
|Two physical tiled sessions beyond30 minutes|UNVERIFIED|
|Root cause of original owner-focus/input cancellation|OPEN|
|No long-term WinHTTP/WebIO retention|UNVERIFIED / known issue OPEN|
|New FPS/latency improvement|NOT MEASURED|

Do not claim all disconnects are fixed. The missing DXGI recovery path was
identified in code; paired evidence has not established it as the sole cause
of the operator's UAC failure. Secure desktop is not captured or controlled.
Existing resume grace/retry budget, finite leases, nonce/epoch validation,
terminal revocation, key-up cleanup and sticky poison remain. No inferred OS
release or silent elevation. Operator agreed to update both ends and test
UAC/tiled sessions manually. Collect A AND affected Host reports immediately
if it recurs, with approximate local time; never send PIN/private166 files.

## Exact reproduction commands

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 4
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```

Clean release (the worktree's `.tools` and `build` are junctions to the verified
local toolchain and native build; do not overwrite an existing release root):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .tools/release55-delivery/scripts/build-release.ps1 -ReleaseRoot C:/Users/ABC/Desktop/UltraTeam/artifacts/release/preview55-delivery-20261125 -ServiceProfile C:/Users/ABC/Desktop/UltraTeam/.tools/service-profile-preview42.json -SkipNativeBuild
& C:\Python314\python.exe scripts/package-desktop-recovery55.py artifacts/release/preview55-delivery-20261125/3TView-1.0.0-preview.55
```

The listed root is the actual completed run; choose a NEW root/output names
for another run. Process-only packaging Bypass was previously authorized;
no persistent policy changed. Install/update without commands using the
[operator guide](../docs/preview55-guide.txt). No166 update required for55.
