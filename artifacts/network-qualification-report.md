# Network qualification restart — LAN first, Internet second

Date: 2026-10-28, Asia/Bangkok. Base recovery commit:
`627e53f20374522a68b780aceca8bbba61c8cfa0`.
The user requested review and a clean source checkpoint before further physical
testing. No media redesign or Phase 3 work is included.

## Current operator availability

The user confirmed that B currently has no operator available. Only A preparation
is possible now. Do not launch a waiting capture/session in place of a real peer.
Physical qualification pauses here; localhost processes are not a substitute.

## A preflight actually executed

- ABC-PC: assigned IPv4 172.16.5.116/24, Preferred, Private network profile.
- Native Release incremental build: PASS. Final CTest rerun: 11/11 PASS, 17.65 s.
- Managed tests rerun: 33/33 PASS, no failures/skips.
- Prior offline Internet results were read from the raw results JSON: 17 PASS.
  They were not rerun using the previous one-process Bypass authorization.
- Native executable SHA256 still matches the tested working-tree build:
  `6BD03102F123223F038A3DA0C0A6FC4A53FFAE99A320F61244AFC0F4663C1199`.
- Protected existing Host config: host role, wss://172.16.5.116:8443/ws,
  bindAddress 172.16.5.116, UDP ICE 50000..50009, no external ICE servers.
  Configured pin matches the provisioned public leaf.
- Leaf SAN/subject provisioning remains for 172.16.5.116; current certificate
  validity check PASS. Expiry UTC 2026-11-04T02:12:26Z. No renewal was performed.
- No listening TCP 8443 socket was found at the designated A address at preflight.
  The signaling server must be started when both operators are ready.
- Firewall queries explicitly returned **Access is denied** in this agent's
  process. Rule existence and filters are UNVERIFIED here, not proven missing.
  No rule was added/removed and no firewall or trust-store setting changed.

## Evidence and acceptance status

| Criterion | Current status / evidence |
| --- | --- |
| B current source/build/config/interface | UNVERIFIED now; prior operator deployment and 11/11 + 33/33 results exist at the old source baseline |
| Initial physical 720p transport | Partial evidence: A raw logs plus B console supplied by operator; 953 presented frames / 60.002 s, 15.8828 FPS |
| Paired raw 720p artifacts and independent live-content/manual-approval witness | UNVERIFIED; B original CSVs/inventory and explicit operator record still needed |
| Controlled-motion 720p repeat on the checkpoint | UNVERIFIED; later waiting host attempts had no approved B session |
| Physical 1080p video/performance | UNVERIFIED; no physical run executed |
| Manual Esc revocation and disconnect | UNVERIFIED; first Viewer stopped at its configured 60-second duration, not a demonstrated manual revoke |
| Physical interruption/reconnect | UNVERIFIED |
| Queue bound during first short run | Viewer log reported peak 1, limit 3, zero overflow; longer repeated-session qualification remains UNVERIFIED |
| Repeated-session handle retention | UNVERIFIED on this pair; WinHTTP/WebIO retained Events remain a commercial release gate |
| Internet direct / TURN relay | BLOCKED pending completed LAN review, a real peer, and verified infrastructure configuration |

Initial candidate tuple was B 172.16.5.185:50008 to A 172.16.5.116:50003.
B saw host/host; A saw host/prflx. Diagnostic RTT 23.89 ms, jitter 0.582759 ms,
reported packet loss 0, no decode errors. Estimated capture-to-Present-return p95
43.7365 ms had 11.945 ms clock uncertainty. There were 46 presentation intervals
above 250 ms, maximum 573.693 ms. Uncontrolled source inactivity can create gaps;
this is not a proved network/decoder bottleneck or a visible-display measurement.

Raw historical A evidence remains in `artifacts/network/physical-720-01-host/`.
The reports `lan-optimization-report.md` and `internet-preparation-report.md`
retain the exact measured scope. No old result was replaced with an Internet claim.

## Next operator steps, in order

Use LAN_TESTING_VI.md with actual A 172.16.5.116 and B 172.16.5.185, not its
example addresses. Do one action at a time and review the output.

1. B operator confirms DESKTOP-1SB5KJD, actual Ethernet IPv4/prefix and Private
   profile. Verify existing repository path, native hash and protected Viewer
   config existence without printing its content. B currently has the old source
   archive; update to the new reviewed checkpoint before paired comparisons.
2. Transfer only audited source/update material, with independently compared
   SHA256. Preserve B's .tools/lan-B, dependencies and old artifacts. Never unzip
   over an unknown working directory blindly. A source-only Git archive excludes
   credentials/builds/.git; a reviewed patch from 627e53f can avoid downloading
   native dependencies again. Run git apply --check before any actual application.
3. Rebuild/test on B using its installed VS 2022 toolchain, the current build
   instructions and explicit operator authorization if a script requires a
   process-scoped execution-policy override. Record exact source/binary provenance.
4. Recheck root/leaf fingerprints independently. Existing B import need not be
   replaced if it is the correct protected package and certificates remain valid.
   Re-provision only if expiry/IP/SAN actually requires it, with operator approval.
5. On each machine, review existing exact firewall rules using an Administrator
   read-only PowerShell. Plan helper remains plan-only. Any new/changed rule needs
   explicit operator approval; never duplicate or expand rules blindly.
6. With B ready, start foreground signaling on A at the exact private interface;
   verify its listener. Launch Host and Viewer through scripts/run-lan.ps1 with
   fresh output directories, matching TestId, 720p Balanced, Host 120 s / Viewer
   60 s. Start the peers promptly; do not consume the bounded approval/startup
   budget while waiting for an absent operator.
7. A human approves view-only. B independently confirms true A desktop updates.
   Keep source/content/workload/DPI/link conditions recorded; collect both
   inventories and all raw log/CSV files. No auto-approval.
8. In a separate fresh 720p session, A presses Esc before Viewer auto-timeout.
   Verify no new B frames after revocation and no old grant resumption. New
   sessions always need fresh explicit consent.
9. Only after reviewed 720p success run 1080p with the same controls. Then follow
   the guide's static/window movement/document scrolling repetitions and safe
   interruption/reconnect/resource-retention checks. Keep missing metrics blank.
10. Only after LAN findings are reviewed proceed to INTERNET_TESTING_VI.md.
    Require the real NovaRemote WSS endpoint, valid public certificate plus pin,
    authenticated short-lived TURN UDP credentials and paired physical evidence.
    Do not port-forward the existing A LAN development server to the Internet.

## Performance comparison record

| Condition | Measured data available | Qualification |
| --- | --- | --- |
| LAN direct, old initial uncontrolled 720p | 15.8828 FPS, details above | Incomplete paired acceptance |
| LAN direct, new checkpoint 720p/1080p | None yet | UNVERIFIED |
| Internet direct P2P | None | BLOCKED |
| Internet TURN UDP relay | None | BLOCKED |

Record actual FPS and frame gaps p50/95/99, diagnostic RTT/loss/jitter, bitrate,
startup/reconnect, CPU/private bytes/working set, queue depth/drops/freezes and
resource cleanup separately by condition. Include clock uncertainty for estimated
cross-computer delay. Never interpret Present return as actual visible scanout.

This report records readiness and remaining work; it is not a physical acceptance
certificate. No public deployment, remote input, silent trust installation or
automatic firewall application was performed.
