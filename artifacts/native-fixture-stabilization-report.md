# Native focus and stop-notice stabilization — 2026-11-19

Recovery: `3tview-before-native-fixture-stabilization-cc4d865`.
Preserved unrelated `scripts/desktop-local-e2e.ps1` and `artifacts/release40/`.
No deployment on 166, installer, real Host setting, trust/firewall modification,
actual desktop capture or SendInput in this work.

## Focus fixture

The failing fixture created its owner pipe with default requested buffer sizes
of zero, unlike the existing production NativeEngine, which requests one maximum
framed message per direction (16,388 bytes). Native writes have a one-second
deadline. Its fixture loop also returned success even if DesktopPipe stopped
with an I/O failure. This hid the native reason behind a managed EndOfStream.

Deterministic Windows reproduction now withholds all owner reads on the old
pipe: native terminates with code 2 and `FOCUS_PIPE_FIXTURE_FAILED code=268436916`
(0x10000000 | ERROR_TIMEOUT). A production-sized pipe tolerates a 1.5-second owner
read delay, then completes the real ready/focus/text-denial/focus-off handshake.
The fixture reports native failure codes after flush, with pipe threads joined
before destroying its message-only HWND. No input injector is called.

Three test cases: buffered normal, buffered slow reader, and expected failure of
the old zero-requested-buffer setup. All three must pass. This reproduces the
failure mechanism; the original historical crash discarded native stderr, so its
exact scheduling delay cannot be recovered retrospectively. Production buffers
and native I/O timeouts were already correct and have not been enlarged here.

Buffer sizing is advisory and Windows may allocate quota; it is not a universal
claim that every OS creates literally zero storage for a zero request. Microsoft
documents how buffer quota can make writes depend on readers:
[CreateNamedPipe remarks](https://learn.microsoft.com/en-us/windows/win32/api/namedpipeapi/nf-namedpipeapi-createnamedpipew).

## Stop notification: two distinct conditions

1. A real ordering bug: LocalStopNotice tested `signal.open` before popping its
   queue. The receive thread may enqueue a complete authenticated `ended`, then
   observe EOF. The notifier consequently missed a valid queued confirmation.
   It now checks queued messages before treating an empty, closed connection as
   unconfirmed. Tests cover direct ended+EOF, unrelated record then ended+EOF,
   wrong session+EOF and normal cancellation/nonce/cleanup ordering.
2. The original test required a server ACK within a fixed 250-ms best-effort
   budget on every run, regardless of scheduling/network delay. The earlier
   269.442-ms total stop measurement was consistent with exhausting that budget;
   old evidence cannot establish the exact reason for its slow response.

The production confirmation budget remains **250 ms**. The receipt explicitly
records confirmed, timeout or closed-without-confirmation, plus monotonic wait
time. It never turns an EOF or timeout into confirmation. Input cleanup still
precedes notification; server confirmation still does not prove OS key-up.
Network interruption remains resumable and does not invoke explicit-stop notice.

The real TLS probe now also has a deterministic 400-ms ACK-delay case. It checks
three correctly bound disconnect messages actually observed by the fixture,
bounded teardown, balanced owned HTTP handles and zero live callback contexts.
Normal local-stop may confirm or explicitly time out; delayed local-stop must
time out without claiming confirmation. Negative TLS pin/root/token cases still
must reject. This corrects the test's response-time assumption; it does not
declare an unconfirmed stop a passed physical revocation test. Evidence is
saved before assertions, including failed runs, without config/credentials.

## Actual results

* Native Release targets NetworkTests, LocalStopTests, SignalingStopProbe and
  Network: build PASS. Existing scheduler C4244 warnings remain.
* Focus reproduction: 3/3 PASS; three further sequential repeats: 9/9 PASS.
  This includes expected native failure with the old pipe setup; it is not
  counted as a successful media connection.
* TLS stop reproduction: 7/7 PASS; three further repeats: 21/21 PASS.
* Full Desktop suite: **207/207 PASS**, 37 seconds. Existing test-project
  FocusBurstTests.cs:69 CS4014 warning remains.
* Full server suite: **241/241 PASS**, 41 seconds.
* Non-interactive native CTest: **23/23 PASS**, 28.36 seconds. Two interactive
  desktop tests excluded. The final three full suites total 471 passed checks.
* Across initial, repeated and full-suite TLS runs: normal local-stop confirmed
  15/15, maximum observed wait 21.952 ms; synthetic 400-ms delayed ACK confirmed
  0/15 and explicitly timed out 15/15, maximum observed wait 264.884 ms. This
  slight wall-time overshoot reflects polling/scheduling; no global timer change
  or hard-real-time timing claim. Raw bounded scalar summary: receipt-summary.json.

This resolves the two identified test reliability issues within the measured
scope, not physical network, long-soak or commercial acceptance.

## Commands to reproduce

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --target ThreeTView.NetworkTests ThreeTView.LocalStopTests ThreeTView.SignalingStopProbe ThreeTView.Network --parallel 2
& .\build\network\bin\Release\3TView.LocalStopTests.exe
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --filter 'FullyQualifiedName~NativeFocusPipeTests'
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --filter 'FullyQualifiedName~NativeSignalingStopTests'
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure -LE interactive-desktop
```

Raw TRX: `artifacts/desktop/native-stabilization-tests/`.
Sanitized TLS-probe observations: `artifacts/network/signaling-stop-*/result.json`.
Native output: `build/network/Testing/Temporary/LastTest.log`.
The two interactive-desktop CTests remain excluded; attended desktop E2E and
physical LAN/Internet/control/soak/resource-retention gates remain open.

## Scope

Changed: `native/network/local_stop_notice.h`, `tests/network_tests.cpp`,
`tests/local_stop_tests.cpp`, `tests/signaling_stop_probe.cpp`,
`desktop/ThreeTView.Desktop.Tests/NativeFocusPipeTests.cs`,
`server/ThreeTView.Signaling.Tests/NativeSignalingStopTests.cs`, this report and
the AGENTS.md continuation note. No codec, video queue, permission, encryption,
session duration, WinHTTP ownership/callback lifetime or UI design changes.

No claim that these fixes explain or resolve the historical physical Internet
black-screen/disconnect issue or the 26-minute interruption. Those require
paired real-machine evidence. Balanced owned HTTP handles and callback counts
are not proof that the known WinHTTP/WebIO retained Event issue is resolved.

## Attended test preparation on A

Operator confirmed availability of a second machine. Launched the rebuilt A
desktop in a fresh SID-restricted diagnostic profile, with PasswordAccessEnabled
explicitly false and the existing public, pinned service profile. Read-only UI
inspection confirms online/waiting; the installed app was left running untouched.
The test window is labeled `3TView — KIỂM THỬ A (hồ sơ riêng)` and still displays
the existing preview46 development version; no new installer/version is claimed.

Operator initially reported desktop video, but at that observation A's fresh
journals contained only the four initial listener states, without approval or
streaming. This report therefore does not attribute that observation to the new
build. The operator has been asked to use the specifically labeled window's ID.
Matched Host evidence plus Viewer confirmation are still required for physical
acceptance. No ID/PIN is collected in this report.
