# Live control handoff — milestone 1, 2026-11-16

User authorized Viewer requests and Host-initiated selection among up to four
already approved participants, with one controller at a time. Manual session
approval, four-digit passwords, video/chat isolation and native release barriers
are preserved. Recovery tag: `3tview-before-control-handoff-8db4b42`.

## Implemented and tested

`server/ThreeTView.Signaling/ControlHandoff.cs` is a per-Host policy state machine.
It supports bounded Viewer requests (notification only), Host selection without
a preceding request, and revocation to view-only without removing participants.
It admits at most four participants and one pending transition. A five-second
monotonic timeout, random transaction ID and increasing epoch reject concurrent,
replayed, wrong-target and stale completions. Requests are coalesced and have a
five-second cooldown; storage is bounded by approved participants.

Transitions are Stable -> Releasing -> Preparing -> Stable. No owner is exposed
during either barrier. The old Host worker must prove old-epoch fencing, key-up,
button-up and OS lease release; sending a command is insufficient. The new Host
worker must then confirm a fresh input epoch and acquired native lease. Only
that target can commit. Failed cleanup, timeout, expiration or disconnect blocks
promotion. A late successful cleanup clears the barrier but never replays an old
grant: fresh Host selection is required. Once target preparation starts, cleanup
ownership moves to the target; an old controller's repeated release ACK cannot
clear an uncertain target lease. Terminating a server session is not input-up
proof. Reads expose CleanupOwner for a future authenticated cleanup adapter.

## Scope and open integration

This component is **not yet connected to SessionHub routes, native owner IPC,
WebRTC control or WPF commands**. It cannot change current product permissions.
No endpoint advertises handoff capability and no new buttons are shipped yet.
All release/readiness proofs in these tests are policy fixtures, not evidence
that Windows keys/buttons were actually released. No actual Host approval,
screen capture or SendInput was automated.

Next milestone must bind operations to authenticated Host/Viewer peers, current
session nonce and original authorization expiry; a Viewer can only request,
never select/approve/provide cleanup proof. Native callbacks must supply real
release confirmation while preserving inputEpoch/focusEpoch fences, queue bounds,
owned-up bypass, poison lifetime and single OS lease. Suspended/old callbacks,
worker exit and reconnect must not bypass a pending cleanup barrier. Only after
that adapter and capability negotiation are tested should WPF expose the buttons.
Existing view-only sessions need a supported control-channel reauthorization
path; do not merely set CanControl=true in WPF or change a server permission.

Current public server 166 was operator-updated to preview.37 with quotas 4/4;
this milestone does not deploy or alter it. The pre-existing uncommitted manual
runner changes were preserved and excluded from this milestone checkpoint.
Renewable-session source work remains separate and unqualified for deployment.

## Validation

- Focused initial policy suite: 15/15 PASS.
- Expanded suite: 18 cases, including parallel Host selection and target cleanup.
- Full server regression initially: 190/190 PASS (172 existing + 18 new).
- Desktop regression: 155/155 PASS; no desktop changes in this milestone.
- Final server rerun after adding CleanupOwner: **190/190 PASS**, 0 failed,
  0 skipped, 21-second reported test duration;
  `.tools/control-handoff-server-final.log`.
- Native/GPU suites not rerun: native source unchanged. No physical control,
  LAN/Internet handoff or resource soak executed. These remain **UNVERIFIED**.

```powershell
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

Raw local logs: `.tools/control-handoff-contracts.log`,
`.tools/control-handoff-server-regression.log`,
`.tools/control-handoff-desktop-regression.log`. No new package is published.
