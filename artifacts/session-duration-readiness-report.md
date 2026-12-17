# Session duration readiness — 2026-11-12

Recovery: `be3e6c3`, tag `3tview-before-session-duration-be3e6c3`.
Scope: first testable lifetime/security milestone, not an unlimited-session release.
Server 166, its 600-second configuration and Desktop preview.37 packages were
not changed. No Windows time, firewall, certificate store or policy changed.

## Implemented and executed

SessionHub accepts an optional server-owned .NET TimeProvider; production defaults
to TimeProvider.System, keeping existing UTC expiry behavior. Hub pending/grant
deadlines, reconnect grace and remaining-lifetime calculations use that same
dependency. The API was verified in the local .NET 10 reference assembly. No
package was added and clients cannot select this dependency through signaling.

Eight new protocol/configuration cases cover:
- Repeated resume rotates the nonce without extending original authorization.
- Exact expiry at 600 seconds, including a longer reconnect grace.
- Explicit disconnect and device revocation remain terminal after advancing the
  fixture clock by eight hours; a fresh request still needs fresh consent.
- Pending approval expires without issuing a grant.
- The 600-second configuration remains valid; 0, -1 and 3601 are rejected by
  lifetime validation rather than silently becoming unlimited.

Release build/tests actually executed:
- Server: **162/162 PASS**, 28 seconds.
- Desktop: **153/153 PASS**, 25 seconds; existing FocusBurstTests CS4014 warning.
- Logs: `.tools/session-duration-baseline.log` and
  `.tools/session-duration-desktop-regression.log`.

These fixtures use synthetic protocol sockets and a controlled clock. No actual
Host approval, desktop capture, media stream or SendInput was executed by the new
cases. Advancing eight hours is NOT eight hours of runtime or resource soak.
Native C++ was not changed; its preview.37 19/19 result is historical and was not
re-executed as part of this managed-only milestone.

Reproduce from repository root:

```powershell
.tools/dotnet10/dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.tools/dotnet10/dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

## Actual implementation constraints still open

- Server accepts SessionSeconds only in 1..3600. Session approval expiration is
  separate from enrollment/password presence renewal.
- Native transport rejects grants above 3,600,000 ms; the desktop also passes
  --seconds 3600. Input/chat/file and impairment pacing have deadline-bound state.
  Removing one timer would leave other channels expiring.
- Installed libjuice rejects adding a TURN server after gathering starts
  (`deps/libjuice/src/agent.c`, agent_add_turn_server). Configuration validation
  requires TURN credentials to cover the whole grant; there is no supported
  in-place credential replacement in the current native integration. Reuse the
  authenticated peer recreation/resume path with fresh credentials/binding.
  Seamless renewal has not been verified.
- Finite-mode resume must retain original expiry. Renewable operation needs an
  explicit negotiated mode and live Host-controlled short-lived authorization,
  with terminal revocation. Older peers must not silently gain indefinite access.
- Clock changes, TURN credential turnover, input release barriers, chat/file
  epochs, bounded logs and repeated cleanup need dedicated renewal coverage.
  Known WinHTTP/WebIO Event retention remains an open gate.

Unlimited mode, real video beyond 10/60 minutes, 4–8 hour media/resource soak,
repeated TURN credential turnover and physical-computer tests for the new mode
are **UNVERIFIED / NOT IMPLEMENTED YET**. Do not deploy a zero timeout or advertise
unlimited sessions from these contracts. Next milestone is server/native
negotiated renewable leases, followed by attended real view-only video testing.
