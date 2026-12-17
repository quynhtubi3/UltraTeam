# Preview53: recent partners and multi-session credential isolation

Recovery: `3tview-before-recent-multisession-ac0ff85`. This release is a focused
UI/credential fix and diagnostic candidate, not a verified physical long-session
interruption fix. No166 deployment, trust/firewall change, real capture, real
Host approval, password-access enablement or OS input was performed here.

## Evidence and limits

A's preview52 journals were snapshotted into the protected ignored directory
`.tools/multisession-evidence-b941643e02804ee5bfd66dc7aa8cd9c3` before journal
rotation. Times below are local UTC+7 on A, not synchronized remote clocks.

- First session streamed at09:39:27. A second failed attempt at09:44:58 has a
  generic session-failed, insufficient to attribute it to PIN, quota or lock.
- Second successful session streamed at09:47:10. Both connections recorded
  signaling-lease/closed around09:48:05.164..165 and subsequently resumed.
- First session renewed to generation1 at09:49:02 and presented real video.
- At09:52:52.563 that session reported input-delivery-failed, stage owner-focus.
  Its preceding media samples continued to progress:6019 frames at230.504s,
 207648 RTP packets and1 reported lost packet. This is not a demonstrated
  20/30-minute fixed expiry or a video-recovery-timeout.

Initial shared signaling interruption and exact cause of the focus failure
remain OPEN. Matching Host C/D and166 evidence is still needed. Do not infer
TURN credential expiry, wrong password or repaired physical networking.

## Changes

- Bound recent partners to10 and place the selector at the partner ID input.
  Store the entered numeric ID with its canonical identity after presentation;
  migrate legacy canonical rows after successful numeric reconnect. DPAPI
  remains CurrentUser; no PIN is accepted by the history store. Choosing an
  existing session restores it; a new choice fills ID and clears the PIN.
  No authenticated machine name is available, so use an honest fallback label.
- Changing target clears the previous PIN. Finishing C startup clears the
  submitted credential only if the currently edited ID/PIN pair still matches;
  preserve newly entered D credentials. Combined paste sets ID before PIN.
- Identify the failed tab in the main-window error. Put the existing explicit
  local password-access switch near the top of Settings and correct misleading
  always-manual text. Default/manual and trusted server proof remain unchanged.
- Record bounded, allowlisted input-failure detection cause, reader state and
  original detection timestamp before waiting for teardown. Start input fencing
  first. No exception text, PIN, peer identity, input content or journal I/O on
  the pipe ACK reader. No focus timeout/epoch/cleanup changes.

## Validation notes

Desktop223 passed in `timing-collection.trx`. New cases cover credential editing,
combined paste, actual dropdown selection,10-item history/migration, independent
failure routing, safe diagnostics and blocked-teardown evidence. Server's new
synthetic directory/hub case opens C and D with unchanged Host passwords.
Native owner IPC adds500 focus ON/OFF cycles without authorization/media/input.

Keep the failed stress evidence: `full-repeat.trx` passed222/223 with a native
pipe EOF in the500-cycle case. An earlier mixed run had ACK and framing timeouts.
The isolated five pipe cases passed. These fixed-deadline native tests now run
in an xUnit nonparallel collection, avoiding unrelated UI/crypto fixture load;
all production deadlines and the negative unbuffered withheld-read case remain.
That isolation is test scheduling, NOT a product fix or proof of low latency
under contention. FocusBurst still tests concurrent requests inside its cases.
Final release counts and hashes are recorded separately after clean packaging.

## Reproduction

```powershell
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
```

Physical A→C + A→D, PIN retry reason, approved/no-prompt mode on actual targets,
30+ minute dual-session soak, CPU/latency under actual traffic and original
network interruption are UNVERIFIED. Preserve both Host and Viewer reports.
