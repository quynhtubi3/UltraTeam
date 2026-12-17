# Internet qualification preparation — 2026-10-28

Base source: `627e53f20374522a68b780aceca8bbba61c8cfa0`, preserved. Existing
bitrate de-duplication changes and LAN evidence were retained. User explicitly
requested different-network preparation while physical computer B is unavailable.
Infrastructure endpoints/credentials were deferred by the user; none were guessed.
This is a tested configuration/qualification milestone, not Internet media acceptance.

## Implemented

- Existing H.264, WebRTC, authenticated signaling, manual view-only consent and
  session-bound SDP/DTLS fingerprint path are preserved.
- Native `configuredIceServers` validates before signaling or capture, then
  supplies actual `rtc::IceServer` objects to the existing peer connection.
- Installed libdatachannel/libjuice source was inspected. This build supports
  TURN UDP; unsupported TCP/TLS TURN must no longer disappear into an upstream
  warning. Counts are bounded to one STUN and two TURN entries.
- Authenticated TURN is required; relay-only without a TURN entry is rejected.
  Port zero, overflow and malformed endpoints fail before the library uint16 cast.
  Legacy inline credential URLs remain compatible in native configuration, but
  errors omit their content. The new launcher requires separate credential fields.
- A `turns:` URL whose query would override TLS to plain UDP/TCP is rejected.
  This is configuration downgrade prevention, not newly implemented TURN TLS.
- Build flags report the configured ICE backend; selecting another backend is
  still a separate qualification task, not a claimed TLS fallback implementation.
- `run-internet.ps1` validates WSS endpoint, independent expected pin, role/token,
  private CA path, source ACL, assigned bind address, ICE limits, optional TURN
  expiry and relay-only qualification. Offline mode performs no DNS/network/media.
- Media launch mode uses the existing native executable, bounded startup/run/
  cleanup, fresh protected diagnostics, hardware/binary inventory and existing
  CSVs. `RequireRelay` requires a selected local relay candidate in the actual log.
  This launch/relay branch has not been executed against real infrastructure.
- Placeholder-only Host/Viewer templates and Vietnamese deployment/testing guide.
  No server private key or TURN issuer shared secret is placed in client templates.
- Repeatable offline tests in `test-internet-config.ps1`.

No new third-party dependencies, custom network protocols, media rewrites,
automatic public server exposure, firewall/router changes or OS trust installs.
No real Internet credentials were generated, transferred or printed.

## Actual execution on computer A

Windows x64, Visual Studio 2019/MSVC 14.29 build cache, SDK 10.0.19041,
CMake 3.31.6, .NET 10.0.403. Pinned dependencies unchanged:
libdatachannel commit `6b1e2e620f1e37f0eafeee702eaea0043cb305fd`,
Mbed TLS commit `068ff080b369adfac81509f9b57b2afabaf82dc5`.
`USE_NICE=OFF` in the actual cache, hence libjuice.

| Check | Executed result |
| --- | --- |
| Final native Release build | PASS |
| Native network contracts | **70 checks PASS**, constructor/elementary/library fixtures only |
| Final CTest | **11/11 PASS**, 17.60 s, includes real desktop GPU resource test |
| Managed build/test | **33/33 PASS**, zero failures/skips, reported test duration 10 s |
| Native rejection processes | **6/6 PASS**, each exit 2 before signaling/capture |
| Internet launcher offline validation | **11/11 PASS**, includes valid and invalid inputs |
| PowerShell AST / template JSON syntax | **2 scripts / 2 templates PASS** |
| git diff --check | PASS; only line-ending normalization notices |
| Operating-system execution policy | Restricted before and after test execution |

Six native cases: TURN TCP, TURN TLS, turns-to-UDP override, anonymous TURN,
port overflow, relay policy without TURN. Assertions require the specific error,
no logged fixture password, and no authentication/capture/encoder markers.

Eleven offline launcher cases: valid protected viewer configuration; wrong pin;
insecure signaling; URL-embedded credential; wrong role; placeholder device token;
expired TURN credential; non-relay policy under RequireRelay; string-valued
relayOnly; TCP TURN; no TURN. No diagnostics/media output directory may be created
by ValidateOnly. Synthetic fixtures use reserved example.invalid endpoints and
are not evidence of TURN connectivity or production credential validity.

The user expressly approved **one process-scoped ExecutionPolicy Bypass** for
this offline test helper and its ValidateOnly launcher calls. No Set-ExecutionPolicy
or persistent policy change was made. Other script executions do not inherit that
authorization. Final command actually executed:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-internet-config.ps1 -OutputDirectory artifacts/network/internet-config-final-20261028
```

Raw final results: ignored `artifacts/network/internet-config-final-20261028/`.
Synthetic protected configurations: ignored `.tools/internet-config-tests/`.
Initial direct native preflights are preserved in
`artifacts/network/internet-preflight-20261028/` and `...-rerun/`.
The first direct harness falsely classified the words "Authenticated TURN" in
the intended rejection as successful authentication. Anchoring the marker to
`AUTHENTICATED device=` corrected the assertion; all six processes were rerun.
Native correctly rejected the anonymous configuration in both runs.

Other actual commands:

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 4
.\build\network\bin\Release\NovaRemote.NetworkTests.exe
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test server/NovaRemote.Signaling.Tests -c Release --nologo
git diff --check
```

Native binary SHA256 after final build:
`6BD03102F123223F038A3DA0C0A6FC4A53FFAE99A320F61244AFC0F4663C1199`.
This is a working-tree build, not a new verified source commit or deployment on B.

## Open gates / no performance assertion

| Gate | Status / reason |
| --- | --- |
| Real signaling endpoint certificate/hostname/chain/pin | UNVERIFIED; actual public endpoint was not supplied |
| Actual TURN authentication/allocation and selected relay path | UNVERIFIED; no approved real TURN endpoint/credentials |
| Internet media launcher branch | UNVERIFIED; no real endpoint/session was launched |
| Two physical Windows devices on different networks | UNVERIFIED; B unavailable |
| Real Internet desktop/H.264/render, FPS/RTT/loss/jitter | UNVERIFIED; no Internet benchmark executed |
| Physical Internet host consent/revocation/interruption | UNVERIFIED |
| UDP-blocked TCP/TLS TURN fallback | UNSUPPORTED in the qualified libjuice build |
| TURN credential issuance/refresh | NOT IMPLEMENTED; external issuer/admin supplies credentials |
| Full extended Phase 1 / loss/reconnect/security scripts this milestone | NOT EXECUTED; existing suites preserved; final CTest/managed checks ran |
| Long-duration resource retention | OPEN commercial gate; no leak-free claim |
| Hardware encoder / silicon decoder qualification | OPEN, unchanged |

The pending LAN baseline host was closed gracefully without a B session; its
supervisor restored the optimized binary before the new build. The unperformed
baseline is not a measured performance comparison. No active capture remains.
Local foreground signaling may remain on A's designated private address; it was
not exposed publicly by this work.

Next task when actual infrastructure and a physical peer are available: use
INTERNET_TESTING_VI.md, validate fresh role-specific configs, manually approve a
single real 720p relay-only session, collect paired inventories/raw logs, verify
actual local relay candidates and manual revocation, then assess all-policy ICE
and interruptions. Do not infer Internet qualification from the offline checks.

## Source files

New: `native/network/ice.h`, `scripts/run-internet.ps1`,
`scripts/test-internet-config.ps1`, `examples/internet/host.template.json`,
`examples/internet/viewer.template.json`, `INTERNET_TESTING_VI.md`, this report.

Updated: `native/network/transport.cpp`, `cmake/Network.cmake`,
`tests/network_tests.cpp`, `AGENTS.md`, `NETWORK_WINDOWS.md`, `PLANS.md`,
`README.md`, `SECURITY.md`.

Earlier, preserved optimization changes remain in `native/network/media.cpp`,
`native/network/media.h`, the host counters in transport.cpp, and
`artifacts/lan-optimization-report.md`.

API evidence: pinned checkout `src/impl/icetransport.cpp`, `src/configuration.cpp`,
`include/rtc/configuration.hpp`, and
[upstream reference](https://libdatachannel.org/pages/reference.html).
TURN operation remains owned by that established stack; deployment options are
documented by [coturn](https://github.com/coturn/coturn/blob/master/README.turnserver).
