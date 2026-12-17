# C encoder startup stream-change investigation — preview.21

## Operator evidence

`C:\Users\ABC\Desktop\1.zip`, application 1.0.0-preview.20, source
`6feb7b835f468c9412c12b2fb365c0327a9b95ad`. Read as diagnostic data only.
No private profile, credential or raw desktop was extracted into source control.

C's host session at 2026-11-09 06:45:28 UTC reached approved Negotiating, then
failed at `host-first-frame`, HRESULT decimal 3222105441 / **0xC00D6D61**:
**MF_E_TRANSFORM_STREAM_CHANGE**. Failure occurred approximately 389 ms after
Negotiating. This identifies an encoder startup failure before first H264 output;
it does not identify the encoder vendor or prove which hardware path C selected.
Other historical black-screen episodes may have different causes.

Existing `Codec::receive` explicitly threw "Unexpected encoder format change"
for this code. The viewer waiting for session recovery was a consequence of the
host ending, not evidence that a new firewall rule was needed.

## Focused changes

- Permit at most two initial encoder output renegotiations, before any produced
  output sample. Enumerate at most 32 available media types. Preserve H264,
  dimensions, profile, frame rate and progressive video. Do not renegotiate a
  running WebRTC track. Existing decoder format-change handling remains.
- Consume exactly one asynchronous output credit per ProcessOutput call,
  including STREAM_CHANGE/NEED_MORE_INPUT. Poll for another HaveOutput event
  before making another asynchronous call.
- If an initial output change is incompatible, a hardware encoder may fall back
  once to software only with existing explicit software permission and zero
  encoded output frames. Retain ownership of the actual captured NV12 surface,
  release prior samples/locks, shut down the old MFT, then resubmit as an IDR.
  Cancellation still fences both attempts. Report the fallback explicitly and
  report the actual selected codec through the existing event. No generated
  frames, new hardware surface pool or decode/re-encode transport is added.
- Keep approval, authorization deadline, fingerprint binding, inputEpoch,
  chat permission and bounded queues unchanged. WPF/native ship together.

## API scope and limitations

Microsoft's [stream-change documentation](https://learn.microsoft.com/en-us/windows/win32/medfound/handling-stream-changes)
explicitly says encoders normally should not propagate stream changes. This is
a bounded compatibility recovery for an observed encoder behavior, not a claim
that all such changes are valid. [Asynchronous MFT rules](https://learn.microsoft.com/en-us/windows/win32/medfound/asynchronous-mfts)
require one ProcessOutput per METransformHaveOutput. HRESULT was cross-checked
against the installed Windows SDK mferror.h. No codec property is invented.

Native `codec_startup_contracts` uses an IMFTransform fixture to test synchronous
and asynchronous negotiation, rejected type changes, retry limits, event credits,
reference release and the single-use fallback policy. These are control-flow
tests only. The existing static desktop IDR recovery test separately captures,
encodes, decodes and presents actual desktop pixels.

## Validation and operator retest

Final build/test and package results are recorded below.
Actual C encoder behavior and A-viewing-C video remain **UNVERIFIED** until an
operator installs matching preview.21 clients and manually approves a test.
A does not provide the same hardware encoder as C, so local fixtures cannot
close that gate. No FPS or hardware-acceleration improvement is claimed.

Keep server166 preview.18 unchanged. No server/firewall/trust/TURN changes are
required for this client fix. Recovery tag: `3tview-before-encoder-startup-a21b6d9`.

Reproduce:

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 4
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

## Executed release validation

Clean product source `b9abcbbca96361b751ac21f60aa7e2f077f839dc`, application
1.0.0-preview.21, file version 1.0.0.20. Native Release build succeeded; the two
existing scheduler C4244 conversion warnings remain. Signaling build had zero
warnings/errors. Full release run passed **130/130 signaling (19 s), 74/74
desktop (14 s), 15/15 CTest (20.70 s)**. No test skipped in those suites.

The real desktop recovery test produced and presented three retained-surface
IDRs with zero decode errors using `H264 Encoder MFT hardware_mft=0` and the
explicit software decoder path. This is a local regression, not a new throughput
benchmark, C hardware qualification or physical Internet success. New MFT
fixtures passed, including output sample/event collection reference-release
checks; this does not establish process-wide leak-free operation.

Self-contained WPF publish, native/WPF version pairing, Inno installer compile,
public client profile checks, package secret exclusions and portable ZIP CRC
passed. No install/upgrade/uninstall run for this installer or physical C session
was executed. WinHTTP/WebIO Event retention remains an open commercial gate.

Desktop artifacts:

- `3TView-Setup-preview21.exe` — SHA256
  `0333705CFB0A42A5F513AA7062188C680E6DD44B9D27104A33A1309D970F5841`.
- `3TView-Portable-preview21.zip` — SHA256
  `B8310402050480ECD1393A1E37D04115EFDC1A8F65A1E988F71E6E27986E43B8`.
- `3TView-HuongDan-preview21.txt`, `3TView-SHA256-preview21.txt`.

Raw release logs/manifest: path stored in
`.tools/encoder-preview21-release-root.txt`. Input diagnostic ZIP SHA256:
`32201AB1731A058FA06AC8C28045DB8B1DE0804FC65AEF2C8D3B8758954E5F35`.

Changed product/test files: `native/codec.cpp`, `native/codec.h`,
`native/network/media.cpp`, `native/network/media.h`,
`tests/codec_stream_change_tests.cpp`, `CMakeLists.txt`, `version.props`.
Documentation/package helper: `README.md`, this report,
`scripts/package-encoder21.py`. No dependencies or server protocol changed.

Next operator step: close old clients, install matching .21 on A and C, confirm
the version in both main windows, then A views C after C manually approves
view-only. If successful, disconnect and reverse direction. If not, export both
support reports immediately. Keep server .18 and current secure settings.
