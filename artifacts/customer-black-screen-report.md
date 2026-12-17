# Customer-facing black-screen handling — preview.6

Recovery source: 1cd2c96 / preview.5. No server, firewall, certificate, signaling
credential or media codec changes. No automatic capture, host consent, input or
diagnostic upload.

## Evidence and scope

The operator reports B-to-another-host black video on the latest client. This
workspace has no access to that pair's current session evidence. Previously
observed A-to-B relay success does not establish this pair's success. The exact
physical failure remains UNVERIFIED; no claim is made that diagnostics repair
blocked UDP, missing TURN allocation or unsupported hardware.

Code inspection found that the receiver recovery timeout depended on fresh
source-frame metadata on the separate diagnostics channel. A verified peer
without a decodable first frame could keep a black viewer open until another
timeout. Also, Streaming state was displayed as connected before any presented
video, and an unexpected native EOF could appear as an ordinary session end.

## Focused changes

- Independent monotonic 15-second deadline after authenticated media connection
  for the first decoded frame. Existing bounded PLI/NACK recovery runs during
  this interval. On expiry, stop with a specific sanitized video-startup-timeout
  message, rather than presenting an indefinite black wait. This is safe failure,
  not proof of successful reconnection or video delivery.
- Preserve the existing steady-state recovery condition: a static desktop may
  legitimately send fewer new frames, so no unconditional static-content timeout
  was added. Authorization/revocation and approval remain mandatory.
- Viewer says it is waiting for its first frame until native reports a positive
  presented counter. First presentation means Present return, not visible pixels
  on a physical display. Record bounded startup received/decoded/presented/error
  counters, independent of raw stdout. An occluded initial Present does not
  incorrectly mark video ready; a later successful Present can update the UI.
- Unexpected native/owner-pipe loss without an existing terminal report produces
  a specific failure instead of silently treating the run as a normal ending.
- Main window has **Lưu báo cáo lỗi**: choose a new ZIP filename in the normal
  Windows dialog. No commands, browsing internal folders or automatic upload.
  Re-filter only the latest five bounded session journals through the same
  scalar allowlist; include version/build metadata and preserved valid event
  timestamps. Exclude all profile files, credentials, PFX, identity, device IDs,
  addresses, SDP, raw CSV and desktop images. Reject linked/oversized journals,
  omit partial/malformed records, cap reads/record counts and never overwrite an
  existing destination. ZIP creation/parsing runs off the WPF UI thread.

## Validation

Native contracts exercise the real first-frame deadline helper at its boundary,
on decoded progress and invalid/unstarted clocks, plus safe error classification.
Managed export tests use explicit fixtures, not a fake video acceptance run:
secret-bearing extra fields and profile/raw media exclusion, timestamp
preservation, oversized journal rejection, session limits and overwrite refusal.

An initial managed run had 42 PASS / 1 FAIL because version.props was changed
while that run had already compiled preview.5; the metadata invariant correctly
detected the mismatch. Final serialized release verification follows after native
rebuild; do not count that initial run as passing. Final numbers and archive
hashes are in the release manifest/handoff record.

Final serialized verification PASS: native Release build; server 115/115,
desktop 44/44 and native CTest 12/12. Self-contained win-x64 publication and
unsigned internal-test installer compilation PASS. Clean release source
e3efe2909cb7, app 1.0.0-preview.6, file 1.0.0.5, assembly 1.0.0.0.
Desktop handoff `3TView-CaiDat-preview6.zip`, 46,157,062 bytes,
SHA256 `62382BE3FCB2F2EFFE06A33EB88BBC78165D15AEB372136FE9DFF5504EFA3505`.
Extracted into a fresh verification directory; every SHA256SUMS entry matched.
No running A application replacement or server/network/trust modification was
performed. Effective execution policy remains Restricted after the authorized
process-scoped packaging workflow. Customers use the installer, not that workflow.

UNVERIFIED: reproducing/fixing the physical B-to-other-host black screen, actual
15-second live failure handling on that network, paired decoder/relay telemetry,
interactive Save dialog on B, Internet stability and resource-retention release
gates. The application is still an unsigned preview, not a commercially qualified
download that is guaranteed to connect on every network. libjuice TURN remains
UDP-only; no insecure fallback or silent network configuration is introduced.

Reproduce from repository root (serialized): native cmake Release build and
CTest as documented in NETWORK_WINDOWS.md, then dotnet test for desktop/server.
Packaging uses the existing build-release.ps1 with the public service profile;
the operator-approved process-scoped packaging policy remains unchanged.
