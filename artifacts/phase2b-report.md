# Phase 2B — secure LAN deployment preparation

Date: 2026-10-27. Recovery source: `31cc2d8`, preserved as
`phase2a-verified-31cc2d8`. **Physical two-computer acceptance: UNVERIFIED.**
This session controls one Windows computer; no second physical machine was
available through the session. No other LAN hosts were scanned or contacted.
No Phase 3, remote input, file transfer or product UI work was started.

## Implemented

- Real LAN provisioner: `--provision-lan directory serverIPv4 viewerIPv4 port [dns]`.
  Explicit distinct RFC1918 IPv4 addresses, configurable signaling port/hostname,
  seven-day server certificate with IP SAN and optional DNS SAN. CA key is discarded.
- Kestrel LAN binding uses the designated private interface. Legacy local setups
  bind IPv4/IPv6 loopback, rather than every interface. Public/wildcard development
  bind addresses are rejected. This workflow is IPv4-only.
- ACL protection before writing credentials. Viewer export allowlists its own
  token and public root/server certificates; no PFX, server password or host token.
- Viewer importer verifies independently supplied root/leaf SHA256, verifies the
  copied certificates again, restricts destination ACLs and relocates CA trust.
  No OS trust store is modified. Native chain/EKU/validity/hostname plus pin checks
  still occur before token registration; encryption/peer/session binding is unchanged.
- Native adapter configures the installed libdatachannel `bindAddress`,
  `portRangeBegin` and `portRangeEnd` APIs. LAN config uses UDP 50000–50009; optional
  ranges must contain 1–32 ports, 1024–65535. No custom networking protocol.
- Selected ICE logs include actual addresses and ports, including unavailable
  values explicitly. External STUN/TURN is not required for this direct LAN baseline.
- Role launchers validate assigned private interfaces, private IPv4 DNS results,
  WSS URL and direct-ICE settings. They collect OS/CPU/GPU/NIC/link inventory,
  test notes, source/dirty state, native binary hash, real native logs and existing
  pipeline/resource CSVs. Native diagnostic windows remain visible; no service or
  unattended access is installed. Runtime/cleanup budgets are bounded.
- Firewall helper defaults to plan-only. Applying/removing exact program/IP/peer/
  Private-profile rules requires explicit `-Apply` and operator confirmation/admin.
  It was **not applied** in this session. No router/public exposure is configured.
- Controlled local desktop window movement/document-scrolling fixtures, plus
  counter-rate summaries for capture/encode/decode/presentation/RTP by attempt.
  They operate on the local desktop, never replace the capture/video source.
- Complete Vietnamese operator guide: [LAN_TESTING_VI.md](../LAN_TESTING_VI.md).

Core DXGI/cursor/H.264 encode/decode/D3D rendering algorithms and validated bounded
queues were preserved. Dependencies/licenses and DTLS-SRTP configuration are unchanged.

## Actual local validation

All address tests below ran on **one physical Windows machine**, using its assigned
address **172.16.5.116**. Same-host routing can bypass the physical NIC/firewall
ingress. These are native TLS/ICE/deployment checks, **not real two-computer LAN
or Internet performance results**. The harness generates a planned peer config,
then deliberately binds both local processes to the current machine. The planned
other IP is never contacted. H.264 still encodes actual DXGI desktop pixels.

| Check | Executed result |
| --- | --- |
| Release native/dependency and managed server build | PASS |
| Final CTest suite | **11/11 PASS**, including 43 native and 38 network contracts, real GPU resource/pixel tests and upstream SRTP tests |
| Managed suite | **33/33 PASS**, no skips; existing 26 retained plus seven LAN provision/address tests |
| Phase 1 suite | PASS: direct/CMake builds, 2/2 CTest, content/padding/decode paths, rotation/cursor, negative CLI, cancellation, three profiles, 15-second stability smoke |
| TLS/credential negative suite | **5/5 PASS**: pin, chain, hostname, private root, token |
| Reliability suite | **13/13 PASS**: 0/1/3/5% loss, bursts, jitter/delay, blackout, three signaling reconnects, expiry, cancellation, server loss |
| Non-loopback IP-SAN 720p check | **238 frames / 8.01864 s = 29.6809 FPS**, zero decoder errors/drops, queue peak 1 |
| Non-loopback IP-SAN 1080p check | **218 frames / 8.03189 s = 27.1418 FPS**, zero decoder errors/drops, queue peak 1 |
| Non-loopback three-cut reconnect | **4 authenticated connections per peer**; host/viewer aggregate media counts 464/460, final revoked state |
| Server/Host/Viewer launcher integration | PASS with actual approved H.264; viewer **236 frames**, zero decoder errors/drops, queue peak 3/3 |
| Provision/import/firewall-plan helper checks | PASS: SANs, credential separation, correct/wrong fingerprint, allowlist, relocated trust, private-only plans, script parsing |
| Local window movement/document-scrolling fixtures | Both executed for 10 seconds and exited successfully; no remote input |
| Trust-store and firewall mutation | **NOT PERFORMED**, intentionally requires operator approval |
| Positive hardware encoder execution | **BLOCKED**: zero hardware H.264 encoder MFTs on this machine; strict-mode rejection passed |
| Silicon hardware decode execution | **UNVERIFIED**; actual DXGI decoded surfaces alone do not establish this |

Short validation FPS above is not a sustained benchmark or evidence that 1080p/30
is achieved. The existing stabilization report remains the measured longer local
baseline. No physical LAN capture/pacing/RTT/jitter/bitrate/CPU/RAM measurements
are asserted here. The new tools retain the raw fields needed to collect them
separately on A and B, with clock uncertainty preserved per sample.

Final reconnect selected local ports were within **50000–50009** (viewer
50008/50009/50000/50001; host 50003/50004/50005/50006). Both selected addresses were
172.16.5.116, as expected for this local-only test. One host observed a peer-reflexive
candidate; it remained a direct private-address path, not TURN. ICE connectivity
checks use standard STUN messages between peers, without an external STUN server.

## Resource observations and remaining gates

On the non-loopback three-reconnect run, host post-attempt Event counts were
**137, 138, 138, 141** with **683, 684, 683, 688** total handles while the owned
MF runtime remained active. After full worker/MF cleanup: **122 Events / 646
handles**, tracked WinHTTP **16 opened / 16 closed**, zero reported close failures.
These snapshots include caches and active UI timing; they do not establish a
bound or prove leak freedom. No undocumented OS handles were closed. The previous
WinHTTP/WebIO retention finding remains open and is a **commercial release gate
until resolved or bounded by evidence**. Newer maintained Windows comparison,
longer soak and heap/internal-handle attribution are UNVERIFIED.

| Physical acceptance criterion | Status |
| --- | --- |
| Two distinct physical Windows computers, authenticated actual LAN session | UNVERIFIED |
| Human host approval and real desktop presentation on the other computer | UNVERIFIED |
| 720p/1080p × static/window movement/document scrolling performance on both | UNVERIFIED |
| Physical LAN disconnect/revocation stops new media | UNVERIFIED |
| Physical link interruption safely resumes or terminates | UNVERIFIED |
| Bounded queue/resource behavior on that pair and newer Windows | UNVERIFIED |
| Modern GPU hardware encoder/decoder qualification | UNVERIFIED |

**Phase 2B is not complete.** No LAN latency target, visible-display latency,
hardware-acceleration or Internet-performance claim is made. The signaling server
is still trusted to bind peer identities to consent; TLS/DTLS alone is insufficient.
Enrollment, secure updates, signing and commercial hardening remain deferred.

## Errors found and corrected

1. Tightening local server bind to IPv4 alone caused five existing .NET WebSocket
   tests to time out while connecting to localhost. Local mode now uses Kestrel's
   dual-loopback listener; LAN mode still binds its exact designated IPv4. The
   complete final 33-test managed suite passed; verification was not weakened.
2. The existing smoke harness tried to add `diagnosticOwnership` when LAN provision
   had already supplied it. It now explicitly replaces test-owned diagnostic
   properties; both address checks/reconnect then passed.
3. An initial direct workload invocation was blocked by the machine's script
   execution policy. The guide now documents reviewed, per-process execution-policy
   invocation, without changing machine policy. Both workloads subsequently ran.

## Reproduction and second-computer work

Builds and media checks were serialized. Local executed entry points:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-lan-tools.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 8 -LanLocalAddress 172.16.5.116 -ResourceDiagnostics -Workload WindowDrag -OutputDirectory artifacts/network/phase2b/address-720
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 8 -Width 1920 -Height 1080 -LanLocalAddress 172.16.5.116 -Workload WindowDrag -OutputDirectory artifacts/network/phase2b/address-1080
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 20 -ReconnectCuts 3 -LanLocalAddress 172.16.5.116 -ResourceDiagnostics -Workload WindowDrag -OutputDirectory artifacts/network/phase2b/address-reconnect
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/lan-launcher-smoke.ps1 -LocalAddress 172.16.5.116
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1 -OutputDirectory artifacts/network/phase2b/security
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-reliability.ps1 -Seconds 8 -SkipBaseline -OutputDirectory artifacts/network/phase2b/regression
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -StabilitySeconds 15 -ProfileSeconds 3 -OutputDirectory artifacts/engine/phase2b
python scripts/profile-network.py artifacts/network/phase2b/address-720 artifacts/network/phase2b/address-1080 artifacts/network/phase2b/address-reconnect
```

Use your own assigned IP and fresh output directories. Local fixture commands use
`powershell -NoProfile -STA -ExecutionPolicy Bypass -File scripts/lan-workload.ps1`
with `-Workload WindowDrag` / `DocumentScroll`, `-Seconds 10`.

On actual B, the authorized operator must build the same source, securely import
only its viewer package after independent fingerprint comparison, approve scoped
firewall rules if necessary, launch Viewer and confirm real A content. On A,
launch server/host and manually approve that person. Run the six physical workload
cells, record paired inventories and conditions, verify revocation/expiry/link
loss and repeat lifecycle tests. Save operator-attested outcomes with raw logs;
do not change UNVERIFIED fields automatically based on hostname/ICE alone. Exact
commands, firewall removal and troubleshooting are in the Vietnamese guide.

Raw tests remain ignored under `artifacts/network/phase2b` and `artifacts/engine/phase2b`.
Provisioned credentials/PFX remain protected under ignored `.tools`. They are not
source deliverables. No automatic upload of desktop images, logs or credentials.

## Source changes

Server: `Program.cs`, `Protocol.cs`, `Provision.cs`, new `LanAddress.cs` under
`server/NovaRemote.Signaling`; new `LanProvisionTests.cs` under its test project.
Native: only `native/network/transport.cpp` (real library range configuration and
candidate telemetry). Tools: modified `scripts/network-smoke.ps1`,
`scripts/profile-network.py`; new `import-lan-viewer.ps1`, `run-lan.ps1`,
`lan-firewall.ps1`, `lan-workload.ps1`, `test-lan-tools.ps1`, `lan-launcher-smoke.ps1`
under `scripts`. Documentation: `LAN_TESTING_VI.md`, `AGENTS.md`, README,
`NETWORK_WINDOWS.md`, `SECURITY.md`, `PLANS.md`, and this report.

References: [Kestrel endpoints](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints),
[Windows firewall rule API](https://learn.microsoft.com/en-us/powershell/module/netsecurity/new-netfirewallrule).
libdatachannel APIs were checked against the installed pinned
`.tools/deps/libdatachannel/include/rtc/configuration.hpp` and `candidate.hpp`.
