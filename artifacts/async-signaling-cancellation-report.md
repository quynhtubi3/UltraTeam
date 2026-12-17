# Native signaling cancellation — 2026-11-16 (unreleased)

Recovery baseline: `3tview-before-async-signaling-75cfd8b`.
This source change is not deployed on server 166 or packaged as preview.39.

## Reproduced defect and change

The actual native WinHTTP client previously waited approximately 7,785 ms for
its reader when an authenticated local TLS fixture withheld close for eight
seconds. Responsive close took 3.3–5.6 ms. These are controlled cancellation
measurements, not evidence of what initially interrupted the physical relay
session. See `signaling-stop-isolation-report.md` and
`relay-reconnect-report-20261116.md`.

Signaling now opens WinHTTP in asynchronous mode. API invocations and owned
handle closure share a short lock; completion waits do not hold that lock.
Cancellation wakes the reader and closes only owned asynchronous request/socket
handles after API invocation returns. The reader is joined, never detached or
terminated. A serialized sender also completes before parent handles close.

Callback contexts own receive/send buffers until the final HANDLE_CLOSING
notification. Callbacks never access Signaling, UI, media, or stack buffers.
Outstanding contexts are limited to 64 per process; admission fails closed when
that bound is reached. These limits are not proof that Windows internal Event
retention is resolved. Input authorization is fenced before heartbeat teardown.

TLS chain/hostname validation, configured leaf pins, no credentials before
certificate authentication, explicit Host approval, expiration and revocation
remain enforced. Server resume grace and lease duration are unchanged.

## Executed validation

Release native build passed. Full regression results:

| Suite | Result |
| --- | --- |
| Native CTest, including async callback/lifetime contracts | 23/23 PASS |
| Signaling managed tests, including actual WinHTTP TLS fixture | 224/224 PASS |
| Desktop managed tests | 170/170 PASS |

The WindowsNative fixture executes three authenticated registration/cancellation
cycles per positive scenario, in one process. It never approves, captures or
injects input. Latest full-suite results:

| Scenario | Stop total per cycle (ms) | Owned HTTP handles closed/opened | Live callback contexts after drainage |
| --- | --- | --- | --- |
| Responsive peer | 0.272, 0.327, 0.286 | 12/12 | 0 |
| Peer withholds close for eight seconds | 0.332, 0.280, 0.950 | 12/12 | 0 |

Wrong root, wrong pin and invalid registration token are rejected. Each negative
case closes all counted owned HTTP handles and drains callback contexts to zero.
No failed handle-close calls were observed. Callback-unit tests also verify
cancel wakeup, malformed completion rejection, timeout buffer lifetime, and the
64-context admission bound. Short fixtures do not establish leak-free operation.

Raw sanitized fixture results: `artifacts/network/signaling-stop-*/result.json`.
Build/test console logs: `.tools/async-signaling-{full-build,native-tests,server-tests,desktop-tests}.log`.

## Real desktop validation

Operator-approved local video/renewal run PASSED in
`artifacts/desktop/e2e-20261116-160506` (runner exit 0). During the configured
150-second observation, real desktop presentation was observed in generations
0, 1, 2 and 3, without native process replacement. The Host stop action revoked
the Viewer; no remote input was injected. The generation summary records
presentation presence, not aggregate FPS. Resource samples are retained in
`renewable-resources.csv`. All five sampled fixture processes were absent after
runner cleanup. This is not physical LAN or Internet qualification,
nor a 30-minute stability or resource-leak acceptance test.

## Reproduction

From the repository root, use the existing installed tools:

```powershell
& .tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release
& .tools/cmake/cmake/data/bin/ctest.exe --test-dir build/network -C Release --output-on-failure
& .tools/dotnet10/dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
& .tools/dotnet10/dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

The manually approved diagnostic runner is
`scripts/desktop-local-e2e.ps1 -RenewableSessionOnly -ManualApproval -StreamSeconds 150 -KeepWorkspace -SkipBuild`.
Process-only execution-policy bypass requires the operator's authorization; it
was authorized for this run. Do not automate approval or use local fixtures as
physical acceptance evidence.

## Open gates

The initial physical relay interruption remains unattributed. Test paired
physical clients for more than 30 minutes after both receive a newly versioned
client build; collect both support reports after a failure. Long resource soak,
Windows/WebIO retention, physical network interruption and prolonged TURN
allocation behavior remain UNVERIFIED. This fix does not require a server 166
update. Preserve existing preview.39 installers and rollback state.

## API references

- [WinHTTP concurrency](https://learn.microsoft.com/en-us/windows/win32/winhttp/concurrency-in-winhttp)
- [WinHttpCloseHandle](https://learn.microsoft.com/en-us/windows/win32/api/winhttp/nf-winhttp-winhttpclosehandle)
- [Status callback and final handle notification](https://learn.microsoft.com/en-us/windows/win32/api/winhttp/nc-winhttp-winhttp_status_callback)
- [WebSocket upgrade](https://learn.microsoft.com/en-us/windows/win32/api/winhttp/nf-winhttp-winhttpwebsocketcompleteupgrade)
