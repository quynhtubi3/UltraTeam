# Renewable session development — 2026-11-12

Recovery: `3tview-before-renewable-leases-9145698`. Source preview.38;
server 166 and delivered preview.37 packages are unchanged.

Implemented opt-in `renewableSessions` for persistent product enrollment,
without legacy tokens. Both endpoints advertise `sessionLeaseProtocol=1`.
The Host must explicitly select the unchecked renewable-duration checkbox.
Default sessions remain finite. Each authorization lease is 60–3600 seconds;
zero expiry is rejected. A Host renewal request alone does not extend access.
Both endpoints must freshly authenticate and resume before the old lease
expires. New generation/nonce, SDP/DTLS binding and input/chat/file epochs are
required. Ordinary reconnect cannot extend expiry. Revocation is terminal.

Native deadlines use a monotonic clock and a nonce-bound server confirmation
anchored conservatively to request-send time. Replay, generation skips and
expired grants are rejected. A bounded 132-message queue holds negotiation
messages racing that confirmation. Peer recreation obtains fresh TURN settings;
no unsupported in-place TURN credential replacement is attempted. Video may
pause, held input is released and an ongoing file transfer may be cancelled.
Recent media telemetry, event journals and optional ownership output are bounded.

Executed validation:

- Native CTest: 20/20 passed (`.tools/renewable-native-final.log`).
- Server: 172/172 passed (`.tools/renewable-server-final.log`).
- Desktop: 155/155 passed (`.tools/renewable-validation.log`).
- Additional checkbox binding fixture: 1/1 passed after adding bidirectional
  assertions; no approval command, capture or SendInput invoked.
- First attended real desktop attempt: **FAILED renewable qualification**.
  Operator reports checking renewable consent, but both grants were finite.
  Runner stopped rather than changing consent. Evidence:
  `artifacts/desktop/e2e-20261112-155500`; private raw journals stay ignored.
  Exact cause is under investigation; this is not attributed to operator error.
- Second attended attempt (`e2e-20261112-222922`) reproduced a finite grant;
  new `consent-progress` diagnostics prove `renewable=false` already at native
  IPC acceptance, before signaling approval. Operator reports checking the box.
- Third attempt (`e2e-20261112-223144`) added read-only UI Automation observation:
  checkbox was visible/enabled and observed Off; no subsequent selection or
  approval was observed before the 115-second wait expired. Fixture cleanup ran.
  It does not establish why the first two approvals submitted false.

Renewable real-video qualification remains OPEN. Unit tests advance logical
clocks; they do not establish hours of stable video. Real 10/60-minute sessions,
4–8-hour resource soak, physical LAN/Internet/TURN credential turnover and
control/file behavior across renewal are UNVERIFIED. Known WinHTTP/WebIO Event
retention remains a release gate. No unlimited-session release claim is made.

Manual runner (requires operator checkbox selection and view-only approval):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/desktop-local-e2e.ps1 -RenewableSessionOnly -ManualApproval -StreamSeconds 150 -KeepWorkspace
```

Bypass applies only to the specifically authorized diagnostic process. The
runner uses a separate localhost server and scoped development certificate;
it does not modify server 166, firewall, trust store or persistent policy.
