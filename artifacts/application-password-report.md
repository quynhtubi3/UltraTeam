# Application-lifetime PIN — preview.13

Requested 2026-11-05: keep one PIN per application run instead of expiring it
after ten minutes. Recovery tag: `3tview-before-app-password-9d69620`.

## Behavior

The new desktop requests an application-scoped PIN when completing the existing
P-256 enrollment proof. The server issues the same numeric PIN and strong
role-scoped tokens as before, with a 90-second authenticated device lease. The
desktop renews that lease before expiry while running. Renewal returns only
expiry metadata; it never returns, persists in plaintext or changes the PIN.
The UI displays an application-lifetime explanation instead of a countdown.

Renewal uses the current 256-bit Host token over verified HTTPS. Viewer tokens,
PINs, expired leases, old rotated tokens and ended applications cannot renew or
end a newer generation. The end endpoint is serialized with enrollment/rotation
and revokes approved sessions. Renewal never extends an approved media-session
authorization or bypasses fresh Host approval. All existing session expiration,
permission and fingerprint controls remain in place.

Closing the application performs bounded best-effort authenticated revocation
after native session cleanup. If the application crashes or cannot reach the
server, the lease expires within 90 seconds of its last valid renewal (the PIN
deadline is one second earlier). Long outages/sleep can end the application
lease; the UI then clears the PIN, closes media and requests explicit
reactivation. It does not silently re-enroll and rotate the displayed password.
Explicit New Password still rotates credentials and revokes old sessions.
Five wrong attempts remain a per-PIN lockout and cannot be cleared by renewal.

Renewal HTTP requests remain bounded by timeout and rate limits. Successful
renewals avoid state writes if more than 60 seconds remain; ordinary clients
renew about every 30 seconds. The server persists lease metadata for normal
restart recovery. High-density renewal/state-file I/O load has not been measured.

## Compatibility and operational scope

No global server configuration change disables expiry. Timed enrollments and
older clients retain their existing behavior. New clients connecting to older
servers continue displaying the server's timed credentials, including the
countdown; they do not falsely present those credentials as application-scoped.
Both the server backend and desktop application must be upgraded to preview.13
to activate this feature. The approved-session lifetime is independent.

The operator previously reported preview.12 backend PID 42720 ready on
127.0.0.1:18081 and a protected backup under
`C:\3TView-IIS443\private\before-preview12-64576c21f727477982d3f6217c079678`.
This implementation does not itself modify that running server, IIS, TURN,
certificate stores or firewall rules.

## Tests and limits

Server tests use a controllable clock to exercise an hour of renewals with one
unchanged PIN, expired/stale/wrong-token rejection, application end, restart and
retained lockout. The hour test is a logical clock test, not an hour-long
stability benchmark. Desktop integration uses a real local TLS server and
WebSockets to verify renewal and revocation of an approved protocol session;
it does not capture or automatically approve a real desktop-sharing session.
The WPF fixture checks the no-countdown message and four-character mask without
starting the media engine. No performance improvement or physical network
acceptance is claimed.

Final clean release source `d288da0`: native Release build PASS, **122/122 server,
54/54 desktop, 12/12 CTest PASS**. Self-contained desktop and Windows x64 server
publication PASS. Unsigned Preview installer compilation PASS.

An additional real WPF/native-waiting-host lifecycle check used an isolated local
TLS signaling server with the legacy password duration set to five seconds.
The actual MainWindow stayed online for **100 real seconds**, beyond its initial
89-second PIN lease; the exact PIN stayed unchanged, credential expiry advanced,
and no countdown appeared. Closing the real window completed native cleanup and
authenticated application-end; the persisted device array was empty afterward.
Raw ignored log: `.tools/app-password-ui-check.log`. The native journal contained
Connecting, Authenticating, AwaitingApproval and Terminated only. No real Host
consent, input injection or desktop capture occurred. This is not a long-duration
or physical remote-video benchmark.

Desktop handoff (ZIPs reopened and contents verified):

- `3TView-Setup-preview13.exe`, directly runnable installer.
- `3TView-CaiDat-preview13.zip`, 46,239,464 bytes; SHA256
  `B7AA278E8435EB3822F09EC9AE659578FA28EBE5ED6E8E07D80729332CA08E00`.
- `3TView-Server166-preview13.zip`, 50,277,703 bytes; SHA256
  `09ADCE19404BCA4F3AB1B55CBE2EBD0ECE31C9AA8FEE9F7AC8B8BCED63D2E5B6`.
- Separate operator script `3TView-CapNhat-MatKhau-preview13.ps1`, syntax checked
  only, not executed; SHA256
  `878F657DC7B5F945D6E3DF367619BB28F55A1B6719DBEE5480FBA0ECCAC23093`.
  It requires confirmed old PID 42720 and the preview.12 executable path, verifies
  the preview.13 manifest, takes a protected stopped-state backup, and requests
  explicit `UPDATE-PASSWORD` approval before replacing the loopback backend.
  It retains old binaries and does not modify IIS, TLS, TURN, firewall or trust.

Client payload hashes/public-only configuration were verified. No server config,
PFX, TURN token, device state or raw desktop artifacts are in the transfer ZIPs.
Application/server upgrades were not performed by this local implementation;
physical sessions and production server rollout remain UNVERIFIED. The effective
PowerShell policy remains Restricted after the already authorized process-scoped
packaging workflow. Existing resource-retention and UDP-only limitations remain.
