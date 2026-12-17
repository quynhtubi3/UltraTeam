# Server .166 ? operator runtime/network findings

Date: 2026-11-04. Deployment source/package checkpoint: 44ccd45.
No remote administration or IIS/firewall changes were executed by the agent.
Operator pasted command output; distinguish it from agent-run tests below.

## Confirmed operator evidence

- Protected preparation completed after correcting password entry; PREPARATION_OK
  and expected public pin printed. The new deployment PFX has a random password.
  No passwords or private files are retained in this report.
- Actual self-contained application launched on Windows Server 2019 x64.
  Enrollment=true, persistent state, ICE disabled, proxy=false; direct TLS
  listening on 123.30.158.166:8443 (observed PID 31724).
- Operator curl using --resolve for 3tview.ezsoft.vn, direct/no proxy and normal
  certificate verification returned HTTP 200 with service=ThreeTView signaling,
  status=ok, protocol=2 at 05:29:17 GMT. This is server-local HTTPS, not public
  reachability, pin validation in a client, WebSocket negotiation or video.
- Both assigned interface aliases are Public. ActiveStore firewall: Public=false,
  Private=false, Domain=true; inbound default Block, local/inbound rules allowed.
  Thus the earlier PersistentStore output alone was not sufficient evidence;
  effective Public=false is now separately confirmed. Third-party WFP/IPsec or
  upstream controls and return routing have not been eliminated.

## Agent-executed connectivity checks from A

- DNS: 3tview.ezsoft.vn resolves to 123.30.158.166; PTR static.vnpt.vn.
  APNIC RDAP network name VNPT-VN (range 123.16.0.0..123.31.255.255). This identifies
  the network allocation, not the retail VPS vendor or its administration portal.
- TCP 80 and 443 connected; 8443 timed out. Three 8443 probes at
  05:20:02..05:20:20 UTC each timed out after approximately 6 seconds.
- Paired 80/8443 probes at 05:23:02..05:23:18 UTC: port 80 succeeded 3/3
  (44,24,5 ms connect time); port 8443 timed out 3/3 (5006,5009,5015 ms).
  These are TCP connect observations, not video latency or packet-loss measures.
- Independent Check-Host TCP probes requested through its documented API:
  Israel and Turkey connected to 80 but timed out on 8443. Romania timed out
  on both ports and does not provide a positive control. The 8443 failure is
  therefore not unique to A; the precise filtering/routing point remains unknown.
  Reports: https://check-host.net/check-report/55707bd4k376 (80),
  https://check-host.net/check-report/55707bc4k50c (8443).
  Raw results are ignored artifacts/desktop/public-server-20261104/external-*.json.
- A browser-fetch tool could not accept the custom-port URL; its tool error is
  not treated as a failed network or TLS test.

## Operator packet diagnostics

- PktMon version 10.0.17763.1852. Before diagnostic: no filters, not running.
- First trace: NICs only, TCP 8443/public-IP filter; counters zero.
- Second trace: all components, SYN filters for 80 OR 8443/public IP. VirtIO upper
  Rx=11/Tx=11; other components observe some of the same packets. Never sum these
  component counters as unique network packets or attribute them to a port.
- Conversion reported only two events, both SystemTrace header metadata. No
  decodable packet records were supplied. No events lost does not prove that
  requested packets were captured or explain their absence. The cause of absent
  packet records is UNRESOLVED. Do not infer provider filtering from this ETL.
- Both captures were stopped and their added filters removed by the operator.
  Logs remain on the server under C:\3TView-Tools\NetDiag-* and Probe-*.
  No trace driver unloading or undocumented handle/adapter manipulation occurred.

## IIS readiness and next controlled change

Existing sites: Default Web Site (ezsoft.vn/www on 80/443 and legacy bindings),
3TInvoice:99, 3TSupport:81, S3TInvoice:98, QLVC:84; all reported Started.
No Rewrite/ARR module was reported. UrlRoutingModule-4.0 is ASP.NET routing,
not URL Rewrite. AspNetCoreModuleV2 exists, file/product version 13.1.20074.3.
Web-WebSockets state is Available, not Installed.

The published app already contains generated web.config with self-contained
ThreeTView.Signaling.exe and hostingModel=inprocess. IIS in-process is a supported
ASP.NET Core hosting model and does not require ARR. Its actual operation with
this app/server remains UNVERIFIED. Module 13.1 is not qualified for this .NET10
package; do not claim a confirmed incompatibility from the version alone.

A supported Hosting Bundle update plus IIS WebSocket feature is the proposed
prerequisite step. Official metadata currently lists 10.0.14 (2026-10-25), matching
A's deployed self-contained ASP.NET runtime; corresponding ANCM is 20.0.26296.14.
The installer is to be downloaded and hash/signature checked only, NOT executed.
Installation can affect shared IIS and may need a service restart per Microsoft.
A maintenance window and explicit operator approval are required before actual
installation/restart/certificate-store/site changes. Do not use iisreset or stop
WAS/W3SVC automatically. Configuration backup alone cannot roll back native
module binaries; review rollback before changing a shared server.

Proposed site isolation after prerequisites: dedicated site/app pool and public
SNI hostname 3tview.ezsoft.vn:443, current leaf certificate, narrowly scoped file
permissions, private config/state outside its web root, no catch-all binding.
Validate WebSocket, certificate chain/hostname/pin, authorization and old-site
behavior before acceptance. Do not run two signaling processes concurrently
writing the same desktop state file. Existing 8443 console remains diagnostic
only until a controlled transition or separate state location is approved.
This report authorizes none of these machine changes.

## Open gates

Public signaling/WSS remains BLOCKED by unresolved 8443 reachability; alternative
IIS 443 deployment is only preparation. TURN is absent, so Internet video, relay,
NAT traversal, physical two-network desktop/control, code signing, renewal and
long-term WinHTTP/WebIO resource retention remain UNVERIFIED. No new FPS/latency
benchmark and no new media-engine build/test was run during these operator steps.

Official references:
https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/aspnet-core-module?view=aspnetcore-10.0
https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/hosting-bundle?view=aspnetcore-10.0
https://learn.microsoft.com/en-us/aspnet/core/fundamentals/websockets?view=aspnetcore-10.0
https://learn.microsoft.com/en-us/powershell/module/netsecurity/get-netfirewallprofile
https://check-host.net/about/api
https://rdap.apnic.net/ip/123.30.158.166


## Prepared installer verification (A only)

Downloaded the official Hosting Bundle 10.0.14 (ANCM 20.0.26296.14) from the URL
in Microsoft's release metadata. SHA512 matches that metadata; Authenticode
status Valid, signer CN=.NET, O=Microsoft Corporation. Installer was NOT executed.
SHA256: 582F73CC22CBB548ED35A5E029C6025785AC56AB8A06FCF9A951788B8806D4EC.
Source: https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/10.0.14/dotnet-hosting-10.0.14-win.exe
Metadata: https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json
Before approving a shared-module upgrade, audit whether existing applications use
ASP.NET Core handlers/runtimes. No compatibility claim for existing old apps is
made solely from the installer signature or successful self-contained execution.


## Follow-up: QLVC isolation and final port-only counter test

Operator audit: only QLVC's root application has an ASP.NET Core handler among
the five reported IIS applications. Its root Ticket.runtimeconfig.json reports
netcoreapp3.1 and Microsoft.AspNetCore.App 3.1.0. This is the declared framework
reference, not a measurement of the exact selected patch/runtime in its running
worker process. No old runtime, module, site, app pool or binding was changed.
The agent selected preservation of this shared service over an unqualified
shared ANCM upgrade. No Hosting Bundle installer was executed.

Operator then started an isolated PktMon counter-only run, all components,
TCP port 8443 with NO IP or SYN-only filter. This removes the mixed-port
attribution and address/flag filter ambiguities of the earlier traces.
A attempted three TCP connects to 123.30.158.166:8443 at
2026-11-04T07:19:10.9060384Z..07:19:25.9777827Z. All timed out:
5043, 5015 and 5005 ms. Operator counter output: All counters are zero;
stop also printed zero. Operator removed the diagnostic filter and status
confirmed Packet Monitor is not running. No payload trace was requested.

This supports failure of ingress visibility at the instrumented components
for this test window; it does not identify an exact dropping device/rule or
prove that every driver/WFP layer is observable. Combined with prior external
positive-control TCP 80 and failed TCP 8443 probes, further code/IIS changes
are not justified to fix the unresolved reachability issue. Ask the network
owner to inspect ingress security groups/ACL, host/hypervisor filtering,
NAT mappings and return routing. A retail VPS provider is still unidentified;
APNIC network allocation alone is not provider-account authorization.

Prepared a sanitized operator support request on A's Desktop. It contains
public endpoint, observations and timestamps only; no password, account name,
private key, private config or customer application/runtime inventory. It has
NOT been sent to a provider by the agent. Public signaling and Internet video
remain UNVERIFIED/BLOCKED pending a network-owner action or separately reviewed
alternative deployment. Existing application source and tested media engine
were unchanged; no build/tests rerun for this documentation-only checkpoint.
