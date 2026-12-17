# preview.18 — two-machine test packages, 2026-11-09

Product source checkpoint: `263394975be5` (full commit in release-manifest.json).
Clean source at the start of release build. Version `1.0.0-preview.18`, Windows
file version `1.0.0.17`. The Inno bootstrapper uses the numeric file version;
the application, engine and server advertise the semantic preview version.

## Executed

- Existing `build-release.ps1` with the previously authorized process-only
  ExecutionPolicy Bypass. No permanent policy, firewall or trust-store change.
- Native Release build, signaling **130/130**, desktop **72/72**, CTest **13/13**
  all PASS in this packaging run. Desktop tests include actual chat controls
  exchanging fixture text over real native ICE/DTLS/SCTP; not production video
  approval or two physical machines.
- Self-contained Windows x64 desktop and server publish; Inno installer compile.
- Client public profile validated: `wss://3tview.ezsoft.vn/ws`, public TLS pin,
  development=false, no custom root file. Client trees contain no PFX/private
  key/identity/host/server credentials or test executable.
- Desktop/native/server product versions and installer numeric version checked.
- New ZIP entries reopened and every expected entry's SHA256 compared.
- Anonymous LIVE HTTPS `/health`: **200 / status ok** from A, with default TLS
  chain and hostname checking, revocation checking enabled and exact leaf pin
  `EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A`.
  No credentials sent. This does not test WSS registration, TURN allocation or video.
- Server updater PowerShell AST syntax PASS. It was NOT executed against 166.

## Files on Desktop

| File | SHA256 |
|---|---|
| 3TView-Setup-preview18.exe | BA5BACECB6E332C71570506A3D63C9B21BA484FDC55F12A74CEFB0FDBCEC6C96 |
| 3TView-Portable-preview18.zip | E06037EC91C7932B7B782436FF3520DC5916A01AAC5E6202021B5CEA8C073B32 |
| 3TView-Server166-preview18.zip | 5040B312C181F1A847CDFBCE6A9E6F5282EAB7FF5069DF42634A4A53615DF225 |

Also: `3TView-HuongDan-ThuHaiMay-preview18.txt`, `3TView-SHA256-preview18.txt`.
No existing Desktop releases or customer data were deleted or overwritten.

Server ZIP is separate from client distribution. It contains only self-contained
server binaries, licenses, manifest, operator scripts and instructions. It has
no existing private config/token/PFX/state. Internal server manifest SHA256:
`B13079281F1A2DE2434CE6F6417048B6C245E45C39BF561549ACD6F907AB04C0`.
Updater SHA256: `63920A80416A66E72B534070D42DA64B35743D6D101715F25FC8836A46BCDFC7`.

## Operator gate on 166

Extract server ZIP into NEW `C:\3TView-Server166-preview18`. First run
`1-KIEM-TRA.cmd` as Administrator: default is read-only, validates hashes, private
ACL, no reparse points, current listener/PID/executable and config; prints only
safe version/path/session-duration metadata. Unknown paths or mismatched owners
stop without killing a process. Review actual output before applying anything.

`2-CAP-NHAT.cmd` additionally requires manual `UPDATE-CHAT`. It revalidates PID,
creation time, listener and config hash, holds an updater lock, backs up config
and quiesced state, then starts the new side-by-side binary and updates backend.pid
only after readiness ownership/persistence/Cloudflare mode checks. It changes
neither session duration nor IIS/TLS/firewall/trust/token/service/autostart.
On failure after stop, it retains backups and does not restart an old binary
against potentially newer state. Actual preflight/apply on 166: **UNVERIFIED**.

After server readiness, close old clients and install the same preview.18 on
both machines. Existing manual endpoint preferences remain preserved; the user
can explicitly select **Dùng máy chủ mặc định của bản cài** in Settings if an old
LAN profile is still selected. Every desktop session and chat permission still
requires Host consent. File transfer is not implemented.

Unsigned controlled Preview (Authenticode NotSigned); not commercially qualified.
No new installer upgrade/uninstall qualification was performed in this run.
Physical two-machine video/chat, Internet/TURN chat, prolonged stability and
WinHTTP/WebIO handle retention remain **UNVERIFIED**. No uptime or FPS guarantee.

## Reproduction

Use the existing release script with a fresh release root and public service
profile. Record that root in `.tools/chat-preview18-release-root.txt`; publish
signaling self-contained to `<root>/3TView-1.0.0-preview.18/server-app` using the
same full product Git commit. Then `python scripts/package-chat-preview18.py`.
This versioned helper refuses to replace existing Desktop outputs. Target-server
operator validation is a separate required step.
