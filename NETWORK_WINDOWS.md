# Phase 2A: native network video on Windows

For user-requested preparation of different-network sessions, see
[INTERNET_TESTING_VI.md](INTERNET_TESTING_VI.md). The qualified libjuice backend
supports authenticated TURN UDP, not TURN TCP/TLS. Native configuration checks
reject unsupported transports/server counts and unsafe ports before signaling or
capture; the Internet launcher supports offline validation and relay-only result
checking. Actual TURN allocation and two-network performance remain UNVERIFIED.

For secure two-computer setup use [LAN_TESTING_VI.md](LAN_TESTING_VI.md).
`--provision-lan` creates LAN IP/DNS SAN certificates and separate viewer-only
delivery material. Signaling now defaults to dual loopback locally and binds a
single explicit RFC1918 address for LAN; it no longer defaults to ListenAnyIP.
Optional native `icePortBegin`/`icePortEnd` configure the installed library's actual
UDP port-range API (1–32 ports, 1024–65535). No STUN/TURN is required for direct LAN.

For current ownership/pacing measurements and the final stabilization workflow,
read [artifacts/stabilization-report.md](artifacts/stabilization-report.md) and
[STABILIZATION_WINDOWS.md](STABILIZATION_WINDOWS.md). The latter adds serial
resource probes, paired preserved-binary comparisons, profile/workload benchmarks
and longer local runs. These supplement the manual host/viewer and LAN commands
below; physical-computer/Internet tests remain unverified until actually executed.

This is a view-only engineering slice, preserving the Phase 1 engine. Two independent Windows processes exchange **actual DXGI desktop → MF H.264 → libdatachannel DTLS-SRTP → MF decoder → Direct3D Present**. Software encoding is explicit. No remote input or unattended access exists.

## Build

Requirements: Windows 10/11 x64, interactive unlocked desktop, a D3D11-capable adapter, MSVC C++ tools, Windows SDK, Git, CMake 3.24+, .NET 10 SDK. This machine uses VS 2019/MSVC 14.29, SDK 10.0.19041, CMake 3.31.6 and local .NET SDK 10.0.403. The scripts prefer `.tools` installations and otherwise search PATH. VS 2022 users can pass `-Generator 'Visual Studio 17 2022'` in a fresh build directory (do not mix generators in an existing cache).

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -FetchDependencies -Test
```

Dependencies are pinned by commit, fetched into ignored `.tools/deps`, and built as static Release libraries with `/MT`. Existing modified or mismatched dependency checkouts are rejected and preserved. `cmake/mbedtls-user.h` enables `MBEDTLS_SSL_DTLS_SRTP` in **both** Mbed TLS and its consumers. Never enable it only in the consumer headers against an incompatible prebuilt binary. The Mbed TLS install uses an absolute, workspace-local `--prefix`.

The network build includes Phase 1 contracts/GPU tests, H.264/queue contracts, actual library FU-A/MTU/reassembly contracts, and eight upstream libSRTP tests. Managed tests include contracts plus a real TLS Kestrel process rejecting pre-approval negotiation, wrong session nonce and expired credentials. Run Phase 1's additional real-media regression suite separately:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -StabilitySeconds 15 -ProfileSeconds 3
```

## Repeatable local tests

Port 8443 must be free. These scripts provision fresh random device credentials, a short-lived local CA and localhost server certificate in an ACL-restricted, Git-ignored directory. They do not change OS trust stores. Native windows explicitly show themselves even though helper processes launch hidden. The harness presses the **visible local host approval button**; the application contains no automatic approval mode. Run only when ready to share the visible desktop with the local viewer process.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Mode Basic -Seconds 60 -Workload WindowDrag
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Mode Loss -Seconds 12 -Workload WindowDrag
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Mode Interruption -Seconds 10
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Mode Expiry -Seconds 8
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1
```

The Basic test checks that capture is not initialized before approval, both real processes exit successfully, and the viewer presents decoded frames. `WindowDrag` deliberately moves the actual local host window about every 33 ms while keeping both diagnostic windows visible; this creates a repeatable real desktop workload, not an injected video source. `Static` (the default) leaves the desktop alone; DXGI emits only actual updates, so static FPS is naturally lower. The harness moves only its own local window and adds no remote input channel. Loss now discards configured percentages of outbound RTP **before SRTP**, including retransmissions, while leaving RTCP/diagnostics unimpaired. The old post-decryption injection was unsuitable for validating NACK because SRTP had already recorded those sequence numbers. Tests require successful NACK repairs and fresh presentations through the end of the loss run. This is a recovery test, not a real WAN loss benchmark. Interruption terminates signaling and checks both peers stop and clean up. Expiry uses a three-second server-authorized session. Security tests exercise the actual WinHTTP client against wrong pin, untrusted chain, wrong hostname, wrong private CA and invalid token. Managed tests cover nonce, membership, approval, expiration and fingerprint immutability independently.

Logs and CSVs: `artifacts/network/{basic,loss,interruption,expiry,security}`. Scripts overwrite the corresponding raw run directory; published report numbers describe a specific completed run. Credentials stay under `.tools/network-tests`, protected and ignored; remove old test credential directories when no longer needed. No actual credentials appear in command arguments or reports.

## Manual host and viewer

Provision once into a new empty directory; the provisioner restricts Windows ACL inheritance **before writing secrets**. The following examples use the local SDK; substitute `dotnet` if installed on PATH.

```powershell
.tools/dotnet10/dotnet.exe server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll --provision .tools/network-local
$env:NOVA_SIGNAL_CONFIG=(Resolve-Path .tools/network-local/server.json).Path
.tools/dotnet10/dotnet.exe server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll
```

In a second terminal:

```powershell
build/network/bin/Release/3TView.Network.exe --config .tools/network-local/host.json --allow-software --seconds 60 --csv artifacts/network/manual-host.csv
```

In a third terminal:

```powershell
build/network/bin/Release/3TView.Network.exe --config .tools/network-local/viewer.json --allow-software --seconds 60 --csv artifacts/network/manual-viewer.csv
```

Press **Approve view-only** in the host window within the pending approval timeout (default 30 seconds). Before that action, no HostMedia/DXGI capture or WebRTC negotiation starts. Decline rejects the request. Esc or closing either window disconnects; active authorization expires after 300 seconds by default. The diagnostic duration can end earlier. Remove `--allow-software` to require a hardware encoder; unavailable hardware causes an error. `--software-decoder --allow-software` explicitly exercises CPU decoding. The initial network slice uses the existing Low Latency profile at 720p/30 targets; there is no network profile UI or dynamic resolution renegotiation yet.

## Two-computer LAN (UNVERIFIED on physical computers)

1. Build for each Windows computer. Put the signaling service on a reachable machine with an HTTPS certificate valid for its actual DNS name/IP. Open the configured TCP signaling port and allow the application through the Windows firewall for the intended network. Do not disable TLS validation or expose credential files.
2. Update each device's `url` to `wss://your-signaling-name:8443/ws`, and `certificateSha256` to the leaf certificate's SHA-256. For normal OS-trusted certificates, omit `trustedRootFile`. For a private CA, securely provision its public DER certificate and set `trustedRootFile` to the local path on each client; hostname, validity, EKU, complete chain and pin checks still apply.
3. Distribute only each device's own token/configuration. The server retains token hashes and its private PFX; never copy the server PFX/password or another device's token to a client. Protect configuration ACLs and authenticate the configuration transfer independently.
4. Run host and viewer commands above on the separate machines; approve locally on the host. Confirm `PEER_AUTHENTICATED`, `ICE_SELECTED` and actual increasing decoded/presented counters. A local two-process test is not this test.
5. Capture peer logs and CSVs for a defined desktop workload; test denial, disconnect, expiration and network interruption again. Use independent physical display instrumentation before claiming capture-to-visible latency.

## STUN, TURN and Internet prerequisites (UNVERIFIED)

Provision established STUN/TURN infrastructure; no custom server is included. Native `iceServers` accepts libdatachannel-compatible URL strings or objects with `url`, `username`, `password`. For example, edit a private device configuration:

```json
"iceServers": [
  "stun:stun.your-domain.example:3478",
  {"url":"turn:turn.your-domain.example:3478", "username":"PROVISIONED_SHORT_LIVED_USER", "password":"PROVISIONED_SHORT_LIVED_SECRET"}
],
"relayOnly": false
```

Use `relayOnly: true` to require a relay for a dedicated TURN test; verify `ICE_SELECTED` reports `relay`. Obtain temporary TURN credentials through your deployment tooling; the current signaling slice does not mint them. Restrict TURN access/quotas and review its TLS, port-range and firewall deployment. Do not mistake host-candidate localhost connectivity for a tested STUN/TURN path. Public/enterprise NAT, relay interoperability, bandwidth limits, path migration and real Internet performance require separate tests.

## Measurement interpretation and remaining limits

`*.csv` reports cumulative encoded/received/decoded/presented frames, queue drops, RTP received/lost, observed RFC3550-style interarrival jitter, diagnostic RTT, clock uncertainty, encoded H.264 payload rate, PLI count and encoder target. `*.resources.csv` adds interval FPS, process CPU as percent of machine, private/working-set memory, handle/GDI/User counts and available GPU-engine samples. Host resource frame counts represent **encoded**, viewer counts represent **presented**, despite the reused Phase 1 CSV column name. Missing GPU data stays empty/n/a.

`*.delay.csv` estimates desktop-update-to-**Present return**, using four-timestamp synchronization messages over the encrypted diagnostics channel. Clock offset is estimated, uncertainty is at least half the diagnostic round trip and asymmetric path/scheduling bias remains. Samples require a clock update less than three seconds old. The diagnostics RTT includes application scheduling and reliable channel delays; it is not pure media-path RTT or the SCTP-only `PeerConnection::rtt()` statistic. Presentation scan-out/visible photons are not measured. Local peers share a machine clock, but that does not verify cross-machine synchronization accuracy. Negative estimates are retained for analysis, not clamped into fabricated zero latency.

The viewer queue is three complete access units; overflow clears dependent frames and waits for IDR. Receive assembly has packet/byte guards. An unrepaired sequence gap spanning a frame boundary invalidates both adjacent access units to avoid decoding a partially reconstructed IDR. Sender uses libdatachannel's bounded 2048-packet NACK responder. The receiver emits library-serialized RTCP NACK and holds at most 512 packets / 2 MiB for up to 100 ms without repair progress; unrepaired gaps trigger dependency invalidation and PLI. A single bounded repair attempt may span more than 100 ms while making progress; frame buffers and diagnostic deadlines remain bounded. H.264 fragment payload is explicitly bounded to 1124 bytes, reserving headers/SRTP tag within a 1200-byte IPv6 datagram budget. SPS/PPS are repeated with IDR; negotiated `profile-level-id` comes from the real encoder SPS. PLI requests force and verify actual IDR output; periodic IDR also bounds recovery. REMB requests adjust MF bitrate where accepted. This conservative loss/backlog response is not libwebrtc GCC/TWCC, and there is no automatic frame-rate/resolution adaptation.

Signaling/peer loss pauses media. Protocol v2 can resume the same approved, unexpired session within a 20-second server grace period after both devices reauthenticate and confirm its credentials. Credentials rotate and fresh peer connections/fingerprints are negotiated before capture resumes. Six retries use 250/500/1000/2000/4000/4000 ms backoff. Explicit revocation, expiry, protocol violations and lost server authorization state cannot resume; a new session requires fresh host approval. Device/codec failures still terminate. The network wrapper does not yet rebuild the Phase 1 pipeline after capture/device loss. Long-duration leak freedom, hostile-media fuzzing, broad hardware codec qualification, TURN and physical-computer/Internet acceptance remain open. See [the measured report](artifacts/phase2a-report.md) and [security model](SECURITY.md).


## Reliability profiling and impairment suite

Build server and client together; protocol v2 adds heartbeat leases, conservative authorization lifetimes and resumed credential generations. Older signaling binaries are incompatible.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-reliability.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/summarize-network.ps1
```

The reliability runner executes moving-window baselines, 0/1/3/5% deterministic RTP loss, three-packet bursts at 1/3/5%, 20 ms forward delay with alternating +/-10 ms jitter, a 1000 ms RTP blackout, three signaling reconnections, expiration, cancellation and complete server loss. These are in-process pre-SRTP impairments on one machine; feedback/control and actual Internet behavior are not emulated. Run GPU/media regressions and builds **separately** from performance baselines.

Individual examples:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Mode Loss -Seconds 12 -Workload WindowDrag -LossPercent 5 -BurstLength 3 -OutputDirectory artifacts/network/reliability/manual-burst
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 18 -Workload WindowDrag -ReconnectCuts 3 -OutputDirectory artifacts/network/reliability/manual-resume
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds 60 -Workload WindowDrag -Width 1920 -Height 1080 -OutputDirectory artifacts/network/reliability/manual-1080
```

Additional telemetry: `*.stages.csv` records actual capture intervals, capture/convert/input/encode processing and pacing lateness; `*.presentations.csv` records presentation gaps, decode/render calls and queue age; `*.threads.csv` records thread count and per-core busiest/media-worker CPU. Main CSV adds capture attempts/frames, encoder inputs, RTP counters, NACK repairs and queue occupancy. Summary counters include maximum queues, repaired/unrecoverable gaps and NACK-to-gap-fill time. A 250 ms presentation gap is a workload-specific freeze proxy, not a visible-display measurement; static desktops legitimately have gaps. Attempt files use `.attemptN` suffixes, preserve prior diagnostics and include reconnection gaps in the first subsequent presentation. Reordering can solicit redundant retransmissions; duplicate SRTP replay rejection is expected and remains enabled.

See [the reliability report](artifacts/reliability-report.md) for measured comparisons, limitations and the reason the original 1% test is not a directly comparable wire-loss benchmark.
