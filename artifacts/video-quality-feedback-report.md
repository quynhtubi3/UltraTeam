# Preview.9 — honor quality profile and recover bitrate after transient loss

Baseline d320b56 / preview.8. Operator confirms real B-to-C desktop viewing but
reports blur in Balanced mode. Actual stream dimensions and paired media logs
were not supplied, so the exact visual cause on that pair is not proven.

## Confirmed implementation defects

The profile table specifies Balanced up to 1080p/8 Mbps, Low Latency up to
720p/6 Mbps, and High Quality native resolution/16 Mbps. In contrast, the receiver
unconditionally requested 6 Mbps and the host clamped feedback at 6 Mbps. The
receiver also used lifetime packet-loss totals and `frames.overflows > 0` to
choose 2 Mbps, so a single historic overflow could latch that low request for
the rest of an otherwise recovered session.

These defects can reduce clarity, especially on high-resolution text, but do
not establish that all reported blur is compression. Balanced downscaling,
viewer fit-to-window scaling and H.264 NV12 4:2:0 chroma also affect text.

## Focused fix

- Viewer feedback resolves the authenticated owner's selected performanceMode
  (the native command-line default previously remained balanced on viewers),
  and uses the selected profile budget. Explicit lower CLI budgets remain lower.
- Host captures its original configured encoder ceiling once per approved
  media generation, before adaptive writes mutate options.bitrate. Feedback is
  bounded by that ceiling instead of a hardcoded 6 Mbps. Explicit sub-250-kbps
  diagnostic ceilings are handled without an invalid std::clamp range.
- Receiver computes loss/overflow changes over the most recent approximately
  one-second statistics interval. New overflow or loss above 2% reduces target
  by 25%, bounded at 250 kbps (or a lower explicit ceiling). Three traffic-bearing
  healthy intervals allow a bounded 12.5%/minimum-250-kbps step toward the budget.
  Idle periods alone do not prove recovery. Counter resets and late loss repair
  do not cause unsigned loss spikes. Lifetime loss/overflow cannot permanently
  pin quality after recovery.
- Reuse existing RTCP REMB and supported Codec::setBitrate; no custom transport,
  encoder property, new memory pool or frame dependency change. Failed MFT writes
  remain reported/retryable. This conservative heuristic is not libwebrtc GCC,
  TWCC or a measured bandwidth estimator.

No server, consent, authentication, TLS, input, rendering, UI frame transport or
OS settings changes. Frame queues, NACK/PLI and original authorization expiry
remain unchanged. No automatic approval/capture performed for this change.

## Validation and limits

Native contracts cover profile ceilings, transient overflow recovery, idle
periods, cumulative loss repair/reset and deterministic 0/1/2/3/5-percent counter
fixtures. These fixtures exercise policy boundaries; they are not measured packet
impairment, video-quality or Internet acceptance tests. Native build and targeted
contracts passed before final versioning; full release counts are recorded later.

Final clean release source b61a4cc: native Release build PASS; targeted network
contracts 656 checks PASS; release suites server 115/115, desktop 52/52 and CTest
12/12 PASS. Self-contained publish and unsigned internal-test installer compiled.
Application 1.0.0-preview.9, file 1.0.0.8. PowerShell effective policy remains
Restricted after the previously authorized process-scoped packaging workflow.

Desktop handoff: `3TView-CaiDat-preview9.zip`, 46,152,280 bytes;
SHA256 `748AD5E0BE9A0D05DFD3FDE7ECE068C5BFD9245175CB0ECDA5636CB933905E08`.
Fresh extraction and all SHA256SUMS entries verified. Contains installer, guide,
public manifest and this report before this hash footer; no private test/profile
credentials or raw desktop images. Running applications/server were not changed.

Previous real local High Quality 1080p/16-Mbps-target software codec runs are in
preview6-thorough-review-report.md. They establish local codec use, not dynamic
RTCP recovery or sharpness improvement on B/C. No new FPS/PSNR/hardware claim.

Repeatable operator check: install the same preview.9 payload on both endpoints;
disconnect, choose Chất lượng cao on B, reconnect, manually approve view-only on
C. Compare text at the same viewer size (fullscreen F11 if practical), observe
the H.264 dimensions and FPS. High Quality may use more bandwidth/CPU and lower
FPS; weak networks may still need lower targets. It is not lossless text.

UNVERIFIED until operator/paired evidence: B/C sharpness after the fix, actual
applied bitrate under real packet loss, relay resource use, stable high-resolution
FPS, hardware execution and commercial release gates. Existing packages are kept;
do not replace only one native binary inside an older desktop bundle.
