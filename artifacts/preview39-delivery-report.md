# Preview.39 continuous-session delivery

2026-11-16. Runtime/package source checkpoint:
`a28383f18c2e5ff04c1d73cf49867a32ca514d4a`.

Built from a clean detached worktree at `.tools/release39-clean`. The original
working tree's pre-existing local E2E edits were preserved, not included. Tool
directories and the already-built native output are referenced through local
junctions; none of those junctions or dependencies are shipped. Native Release
was rebuilt from the same checkpoint before packaging. Release manifest reports
`sourceDirty=false`, application version 1.0.0-preview.39, file version 1.0.0.39.

## Actual results

- Full native Release build: PASS.
- Packaging regression suites: server 219/219, desktop 167/167, native 22/22 PASS.
- Updater AST/config transformation: 14/14 PASS, plus actual .NET Framework
  File.Replace with an explicit backup path. No updater entry point executed.
- Self-contained server publish: PASS, packaged executable version verified.
- Published server CLI: 4/4 expected outcomes. Accepts continuous product config;
  rejects handoff+renewal, zero lease interval and legacy credential enablement.
  The first negative-test wrapper encountered PowerShell's stderr-as-error
  behavior; rerun with explicit process stdout/stderr capture passed all cases.
- Installer compilation, binary metadata, portable payload hashes, delivery
  copies, server ZIP CRC/byte checks and secret/private-file exclusion: PASS.
- Public HTTPS health returned status=ok. A separate SslStream handshake with
  normal chain/hostname/revocation validation matched the existing public leaf
  SHA256 EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A.
  No application credentials were sent in this check.
- Installer signature is NotSigned; this is an unsigned Preview.

The earlier attended local real-desktop test passed three renewals and Host
revocation; see continuous-session-default-report.md. Packaging is not a new
physical/Internet/10-minute or long-duration video acceptance test.

## Desktop delivery files

| File | Bytes | SHA256 |
|---|---:|---|
| 3TView-Setup-preview39.exe | 45860343 | 8006594F7DB213548B825907980CFCAC5C7E77819FF84919010CB94CE494C0DE |
| 3TView-Portable-preview39.zip | 61377662 | 14D46DBE7CAF31C68609F91D3C1AA4646908A7F10D5AC1FFFD8A64F3303343D2 |
| 3TView-CapNhat-DuyTri-preview39.zip | 50309358 | 73D5AC8AD7A11867E7ABE2C0EB09A9B67ACB4233BD47C033C1431A98B6FC5CDA |

Also delivered 3TView-HuongDan-preview39.txt and 3TView-SHA256-preview39.txt.
Artifacts live in the user's Desktop, without removing older packages.

## Reviewed server workflow, not deployed

The server ZIP contains two directories: 3TView-Server166-preview39 and
3TView-UpdateContinuous-preview39. First verify the ZIP hash and extract to C:\
without overwriting either directory. Run 1-KIEM-TRA.cmd and review the safe plan.
Only then does 2-CAP-NHAT.cmd accept the operator's UPDATE-CONTINUOUS confirmation.

The updater verifies payload/metadata/private ACL/reparse points, recorded PID,
process path/start time and sole loopback listener. It validates the candidate
before stopping, then backs up config and quiesced state, preserves quotas and
lease interval, and changes only renewableSessions=true. It keeps the current
TLS, TURN credentials, IIS, firewall, trust stores, services and tasks intact.
It refuses liveControlHandoff=true. Startup/readiness must belong to the new PID.

Failures after stopping require review of preserved private evidence; do not
blindly replay old state or restart an old helper. Rollback guidance explains
why restoring state after new revocations can revive credentials. No automatic
data rollback or service/autostart installation is included.

Actual 166 switch/backup/recovery and >10-minute physical Internet sessions are
UNVERIFIED until operator execution. Server 166 has not been changed by this
work. Both clients must also be updated. Legacy peers remain finite; UI warns.
Known WinHTTP/WebIO Event retention, long-duration resource growth, TURN turnover,
N:1/control/file renewal and code signing remain separate release gates.

## Reproduction

Use the recorded source checkpoint and tools listed in the release's
TOOL-VERSIONS.txt. Build native first, then run sequentially:

```powershell
powershell -NoProfile -File scripts/test-continuous-updater.ps1
powershell -NoProfile -File scripts/build-release.ps1 -SkipNativeBuild -ReleaseRoot <new-release-root> -ServiceProfile <verified-public-profile>
.\.tools\dotnet10\dotnet.exe publish server/ThreeTView.Signaling -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o <release-directory>\server-app
python scripts/package-continuous39.py --release <release-directory> --output <new-delivery-directory>
```

Only the previously authorized packaging process used ExecutionPolicy Bypass;
no persistent execution policy changed. No remote execution on 166 occurred.
Raw ignored logs: .tools/preview39-native-build.log,
.tools/preview39-release-build.log, .tools/preview39-server-publish.log and
.tools/preview39-delivery.log. Full test logs and manifests are in
artifacts/release/3TView-1.0.0-preview.39.
