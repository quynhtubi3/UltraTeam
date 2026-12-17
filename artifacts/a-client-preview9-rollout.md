# A-to-C black screen: actual A runtime version and controlled update

Operator reports A-to-C black video. Read-only process inspection confirmed the
still-running A desktop PID 15152 was 1.0.0-preview.4, despite later installers
being handed off. No native child remained at inspection. The latest old-client
journal showed Negotiating, Suspended/Backoff, then Terminated/session-failed;
there was no Streaming event or media CSV data row for that attempt. This does
not determine whether the original failure was codec, peer exit or networking.

A was updated to the complete preview.9 payload in its SAME diagnostic directory
after verifying process image/identity and absence of native children. Normal
old-client shutdown succeeded in this particular rollout. Every existing file
corresponding to a new payload entry was backed up first; no unrelated files or
user data were deleted. All source/destination payload hashes were checked.

Backup: artifacts/desktop/before-a-preview9-74d86f1b0ad748398c1947ec65385e7a.
Existing identity.dpapi and per-user service-profile.json hashes were unchanged.
Executable location stayed identical, preserving the existing path-scoped
firewall rule. No firewall, trust-store, server or network configuration change.
Fresh A PID 17488 reports desktop/native 1.0.0-preview.9 and the actual UI state
Trực tuyến — chờ yêu cầu / Sẵn sàng nhận yêu cầu — chưa chia sẻ màn hình.
No capture, remote-control input or host approval was automated.

C's runtime version is NOT yet verified: the operator supplied an archive name
"preview.zip", which is not executable version evidence. Requested the actual
version in C's main-window footer, with the exact preview.9 handoff if needed.
Use Balanced and manual view-only approval for the first matched-version run.

UNVERIFIED: a new A-preview.9 to C-preview.9 streaming run, its actual failure
reason if any, selected ICE path and paired decode/presentation metrics. Do not
claim the upgrade by itself fixes black video. Historical local regression and
operator-observed B-to-C viewing results retain their original scope.

Subsequent operator screenshot still shows a black viewer with AwaitingApproval
and no codec label. A runtime remains verified preview.9. Its two latest journals
show actual authorization (Negotiating + authorization-window), followed about
0.43–0.49 s later by Suspended/Backoff, reauthentication and AwaitingApproval.
Both runs ended by an owner local-disconnect before the resume grace timeout.
Neither journal shows Streaming or a media CSV data row. The generic waiting
caption therefore cannot distinguish initial consent waiting from resume waiting;
do not infer that the host never approved. Nor does absence of the codec journal
prove no format arrived (codec events are not journaled).

Matching C version and the reason for suspension remain unknown. Requested C's
in-app support export from that run to obtain application.json + safe session
events together. No new capture/approval, media rewrite or security change is
justified by the screenshot alone. A-only evidence does not establish which
machine or signaling component initiated the interruption.
