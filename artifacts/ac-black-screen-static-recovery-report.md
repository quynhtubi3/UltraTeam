# A ↔ C black-screen investigation — 2026-11-09

## Observed on A, not inferred from a local preview

- Installed WPF EXE/DLL and native engine are all preview.18 and SHA256-match
  the produced preview.18 payload. Not a mixed engine/application installation.
- A's saved profile is public `wss://3tview.ezsoft.vn/ws`, development=false,
  no custom root and the expected public TLS leaf pin. No profile was rewritten.
- User reports Host approval succeeds but the screen stays black both ways.
- A's 04:49 UTC journal reaches Negotiating, connected ICE and PeerConnection,
  then Streaming at 04:49:23.897 UTC with a selected **relay** path. It receives
  `server-suspended` at 04:49:29.354 UTC. A prior attempt is suspended shortly
  after approval, before local peer progress. A C-side report is still required
  to attribute that suspension; it is not evidence of a firewall/TLS failure.
- A host CSV reaches **2 captured / 2 encoder inputs / 2 encoded frames** and
  stays there as capture attempts rise to **152**, with **12 PLI requests**.
  RTP was dispatched and clock diagnostic RTT was 67.889 ms in this attempt.
  These counters do not prove C decoded or displayed anything.

## Confirmed recovery defect and focused fix

`HostMedia::next` previously returned immediately when DXGI acquisition reported
no new desktop image, before servicing an outstanding IDR request. Thus a static
desktop could ignore PLI/periodic keyframe recovery indefinitely despite holding
real prior desktop content. Startup also consumes an initial encoded frame to
discover SPS/PPS before transport negotiation, making post-negotiation recovery
on a static desktop particularly important.

preview.19 retains one owned NV12 texture and its original capture timestamp.
On acquisition timeout AND an IDR request it re-encodes that real surface as an
IDR, repeating SPS/PPS through the existing AnnexB normalizer. No frame is
fabricated before first capture. Ordinary capture still uses the existing GPU
path. Hardware input recovery uses a distinct GPU copy to preserve MFT input
surface ownership; no large surface pool is added. Cancellation and the existing
network authorization/deadline send gates remain active. Acquisition errors do
not silently become recovery from a protected or invalid desktop.

Retained frames are separately counted and marked. They keep their original
capture time; their diagnostic metadata is excluded from capture-to-Present
latency samples so re-encoding old content cannot pretend it was newly captured.
The stage CSV adds `retained_frame`; normal captured-frame counts stay separate.

## Actual focused test

Added visible, explicitly run `static_desktop_idr_recovery` diagnostic:

1. Captures real desktop pixels through DXGI on A, converts and H.264-encodes.
2. Discards the initial bitstream rather than priming the decoder with it.
3. Encodes the retained real NV12 surface three times with IDR requests, without
   any new capture acquisitions. A new decoder decodes/presents all three.
4. Checks preserved capture time, replay flag, unchanged capture count, actual
   IDR output and cancellation before a fourth submission.

**PASS**, 3 IDRs / 3 Present-return successes, 0 decode errors, test 0.54 seconds.
Actual path: software H264 Encoder MFT (`hardware_mft=0`), explicitly requested
software decoder, Direct3D upload/render. This is not hardware codec qualification
or visible-display latency. It deterministically exercises retained recovery;
it is not a physical network test or a fabricated video stream.

Raw outputs: `.tools/static-recovery-build.log`, `.tools/static-recovery-test.log`;
stage diagnostics are under the test working directory's
`artifacts/engine/static-recovery-*`. No captured image/bitstream is saved to disk.

## Scope and remaining verification

Recovery baseline tag `3tview-before-static-recovery-34af176` preserved. Changes:
native/network/media.h, media.cpp, transport.cpp; cmake/Network.cmake;
tests/static_recovery_tests.cpp; version.props. Native Release build PASS, with
the two existing scheduler C4244 warnings. Full regression/package results will
be added after the build. preview.19 clients remain compatible with signaling
preview.18: no 166 update, permission, firewall, TLS or TURN change is needed.

This fixes a confirmed source defect, not a demonstrated complete root cause of
both physical connection failures. C's support ZIP is still needed to identify
its decoder/engine/connection failure. Retest A→C and C→A with both clients on
the same corrected build and explicit Host approval. Physical success, hardware
path, FPS/latency and long-duration resources remain UNVERIFIED. Do not promise
this alone resolves every black screen.

## Full regression and packaged correction

Clean product source **917d83efa2a9**, preview.19 / file version 1.0.0.18.
Existing release script executed the full native Release build, **130/130 server**
(17 s), **72/72 desktop** (11 s) and **14/14 CTest** (18.44 s), all PASS. The
same source was self-contained published and compiled into the Preview installer.
No installer was automatically applied to the user's existing installation.
WPF and native binary semantic/file versions were checked to match. Client
public profile and package contents were checked for private credentials, and
the portable archive passed CRC validation. Installer remains unsigned Preview.

New Desktop artifacts (old releases preserved):

- `3TView-Setup-preview19.exe` SHA256
  `4D486EFBFC6A36730B9856E5FD143713877A4C0A73F0093BFC3111C367EE86DC`.
- `3TView-Portable-preview19.zip` SHA256
  `F444F9C943008EFAD56344764F7B07429FDA5C6AA8BD7639DDAD55B1CA9D0410`.
- `3TView-HuongDan-preview19.txt`, `3TView-SHA256-preview19.txt`.

Release root is recorded in `.tools/static-recovery-preview19-release-root.txt`;
its release directory includes `release-manifest.json` and full test logs.
Packaging helper: `scripts/package-static-recovery19.py` (refuses overwrites).
Neither public server 166, its session duration, local firewall nor certificate
trust/profile was changed. Actual A↔C success is still awaiting operator evidence.
