# Session interruption investigation — 2026-11-25

Recovery checkpoint: `3tview-before-idle-video-watchdog-4c1670b`.
User confirms A is the Viewer/controller and both endpoints use preview51.
Installed A product metadata independently reads1.0.0-preview.51.
Only read-only inspection was performed on the active application's profile;
no active connection was stopped, no approval/input/capture was automated, and
no166/configuration/policy change was made.

## Actual A-side evidence

The latest completed relevant session began negotiating08:47:34 local time
(UTC+7), streamed08:47:35, resumed after an interruption08:53:10, and was granted
renewable generation1 at08:57:06. A journal segment for that renewed attempt
ends09:04:01 with `video-recovery-timeout`. A following owner-input delivery
failure occurred during teardown; it does not establish the initial cause.

This is approximately16m27s from initial negotiation in the available journal,
not an observed fixed20/30-minute expiry. A previous A session also ended with
the same video-recovery code. No terminal authorization-expired record was found
for this completed session; successful lease renewal is explicitly recorded.

In the final attempt's CSV, decoded/presented counters stop at570 and RTP
received at20631. The last several1-second samples keep those counts unchanged;
reported RTP lost8, PLI564, frame-queue drops0 at the tail. Same-machine QPC
between the final presentation and signaling cleanup is approximately54.53s.
The later error means metadata was received, not that fresh RTP/desktop pixels
were independently proven at that instant. The shutdown observation itself is
0.184ms total; these records do not reproduce the historical slow WinHTTP close.

Two relevant raw diagnostic directories were copied into a SID-restricted
`.tools/session-timeout-evidence-*` snapshot before rolling retention can trim
them. No credentials/profile/PFX were copied. These are one endpoint's logs;
Host logs for the same run are still needed to establish why RTP stopped and
whether metadata arrived late. Do not label the physical network cause solved.

## Confirmed code defect

The previous predicate compared current time to the last presentation, then
treated a recently RECEIVED `frame` metadata message as current encoding.
After a long valid static desktop, a newly arriving source announcement could
instantly satisfy the5-second failure condition. The predicate ran BEFORE
dequeue/decode/present, so even a good queued frame could lose its opportunity.
Delayed SCTP metadata for an already rendered RTP frame could also create a
false failure. This is a reproducible algorithm defect, but does not alone
prove it accounts for all symptoms in this physical run.

## Focused repair

`VideoRecoveryWatchdog` tracks the newest announced RTP timestamp and newest
actually presented timestamp with wrap-safe serial comparison. It starts a
fresh5-second progress window only for a new unpresented frame after the first
presentation. Late/duplicate source metadata and stale/duplicate presentations
cannot extend the window. Actual new presentation resets progress; catching up
clears the pending debt. Sparse metadata or silence after an announced frame
cannot keep postponing failure indefinitely. The check runs after the queued
frame gets its decode/present opportunity. The original independent15-second
first-frame deadline is retained.

Only a few scalar fields are added per attempt. No queue/thread/handle, codec,
RTP wire, retry timeout, lease, authentication, nonce/epoch, permission or input
ownership change. Each peer attempt gets a fresh watchdog instance.

An initial time-only activity-window draft was superseded before release by
timestamp binding: receipt freshness alone cannot distinguish delayed metadata,
and source silence must not reset a pending frame deadline indefinitely. A
fixture variable-name collision was corrected during compilation. These draft
runs are not advertised as the final acceptance result.

## Regression scope and commands

Network contracts exercise a synthetic30-minute idle period followed by new
activity, metadata arriving after presentation, duplicates, sparse source
updates, an undelivered frame, stalled-to-progress transitions, queued frame
presentation at the deadline, clock reversal and32-bit RTP timestamp wrap.
This is monotonic-clock replay, NOT an actual30-minute desktop/Internet test.

```powershell
.tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release --target ThreeTView.NetworkTests --parallel 2
.tools/cmake/cmake/data/bin/ctest.exe --test-dir build/network -C Release -R '^network_contracts$' --output-on-failure
.tools/cmake/cmake/data/bin/cmake.exe --build build/network --config Release --parallel 2
```

Final complete build/test/package results are recorded in the delivery report.
Physical >30-minute retest with idle-to-active transition, paired Host evidence,
Internet/TURN stability and resource soak remain OPEN. No claim of unlimited
network reliability, leak-free operation or newly measured performance.
