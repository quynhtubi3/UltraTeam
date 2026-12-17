# Continuous desktop session default

2026-11-16. Recovery tag: 3tview-before-default-continuous-f46c652.

The user explicitly removed the duration checkbox. Main and additional Host
approval dialogs now disclose continuous duration and select renewal on the
existing manual view/control approval when the server advertises support.
Neither approval nor remote input is automated. Unsupported deployments remain
finite with a visible warning; no server-side implicit upgrade of old approvals.

Both Host view models pass negotiated availability directly to the shared
IncomingDecision serializer, without a separate mutable checkbox state. Rejection
never sets renewable/chat grants. UI regression checks the real XAML contains no
duration CheckBox and updates its notice as support changes, without invoking
an approval command. The sample new-server configuration enables renewal; old
configuration defaults and protocol consent rules are unchanged for compatibility.

Release builds and tests:

- Desktop: 167/167 PASS, 0 failed/skipped, 23s test duration.
- Signaling: 219/219 PASS, 0 failed/skipped, 30s test duration.
- Added a 20-renewal logical-clock protocol regression: one approved session,
  fresh authenticated peers on both sides, rotated nonce/generation and terminal
  explicit disconnect. This is not elapsed video/network qualification.
- Native source unchanged in this milestone; previous checkpoint's 22/22 CTest
  result is historical and was not rerun. Native/WPF output engine SHA256 matched
  before the real desktop test. Existing CS4014 test warning remains.

The updated manual runner removes checkbox observation/instructions and still
requires -ManualApproval. Only that runner hunk belongs to this milestone;
pre-existing KillTree/N:1 workload changes remain unstaged and were preserved.

Local real-video evidence: artifacts/desktop/e2e-20261116-135302 (ignored raw
artifacts). Separate localhost server, 60-second leases, 150-second observation
window after initial presentation, one operator-approved view-only session.
The engine presented real desktop after generations 0, 1, 2 and 3 without further
approval. **PASS**, runner exit 0. Host explicit stop revoked/closed the Viewer;
all five sampled fixture desktop/native processes exited after cleanup. Resource
CSV contains 545 samples. This short check is not leak-free/soak evidence.

Executed test command (process-only policy bypass, previously authorized local
renewal test; no persistent policy change):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/desktop-local-e2e.ps1 -RenewableSessionOnly -ManualApproval -StreamSeconds 150 -KeepWorkspace -SkipBuild
```

No server 166, IIS, firewall, trust-store or public credentials changed. Public
166 remains last operator-confirmed preview.37/600s. No installer was generated
by this milestone. Deploy matched clients/server with renewableSessions=true
only after reviewed backup/update; never overwrite private configuration with
the example. LiveControlHandoff remains off and cannot be combined with renewal.

Real 10/60-minute sessions, 4–8-hour stability/resource soak, physical LAN/Internet,
TURN credential turnover and N:1/control/file behavior across renewal remain
UNVERIFIED. Renewal rebuilds the peer/media path, may pause video and releases
held input; ongoing file transfers can be cancelled. Do not claim uninterrupted
or literally unlimited service from this short localhost test.

See CONTINUOUS_SESSIONS_VI.md for behavior and reproduction commands. Ignored
build/test logs: .tools/continuous-default-desktop-tests.log,
.tools/continuous-default-server-tests.log and .tools/continuous-default-manual-run.log.
