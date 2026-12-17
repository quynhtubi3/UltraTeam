# Second outgoing Viewer investigation — 2026-11-16

Operator reports preview.37 on all endpoints: one outgoing session works;
requesting a second remote computer flashes the window and does not remain open.
This is 1:N, not four incoming Viewers on one Host (N:1).

Recovery tag: `3tview-before-second-viewer-audit-86a59a8`. The pre-existing
uncommitted changes in `scripts/desktop-local-e2e.ps1` were inspected and left
untouched. Renewable authorization work and server 166 were not changed.

Local existing customer journals were read through scalar status fields only.
Their latest entries are dated November 13; they do not establish the cause of
the November 16 second-session failure. Earlier generic failure records belong
to Host workers and must not be attributed to the reported second Viewer.
A fresh operator-created support report and whether the second Host receives
an approval request are still required to distinguish connection admission,
authorization, native bootstrap, ICE and video errors.

Changes:

- Regression exercises two actual native child HWNDs in one Viewer window,
  adding the second after minimizing/restoring the first. Switches both tabs,
  verifies distinct stable HWNDs, and removes the second without replacing the
  first. No native engine, real approval, capture or SendInput is invoked.
- A connection error remains visible in the Viewer tab header when another
  session is still open. Previously native failure removed the new tab and its
  message remained only on the obscured main window, making the attempt appear
  as an unexplained flash. This is error visibility, not a proven network fix.
- Existing multi-session fixture now asserts the error banner while preserving
  sibling sessions and the local Host. Startup clears the previous error.

Execution:

- Focused SharingWindow fixture: PASS after correcting test-owned HWND cleanup.
  The first fixture revision left its own window attached and failed a later
  single-window assertion; this was a test cleanup error, not a product failure.
- Full desktop regression: **155/155 PASS**, 0 failed, 0 skipped, reported test
  duration 38 seconds; `.tools/second-viewer-desktop-regression.log`.
  Build succeeded with existing CS4014 warning in FocusBurstTests.cs:69.
  No physical acceptance is claimed.
- Native media and signaling source unchanged; those suites were not rerun for
  this desktop-only change. Historical results are not represented as new runs.

```powershell
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

Physical preview.37 second-session root cause and repair: **UNVERIFIED / OPEN**.
No server quota, firewall, trust store, credential or deployment change was made.
No replacement installer has been published from this investigation.
