# Preview54: compact connection UI and usable multi-peer chat

Recovery: `3tview-before-ui54-c70102d`. Preserve unrelated runner changes,
release40 artifacts and server diagnostics. No166 deployment or policy/firewall/
trust modification; no real Host approval, password-access enablement, capture
or OS input was performed. Final counts/hashes are in the delivery report.

## Changes

- Remove the two separate copy buttons and local show/hide checkbox. The local
  password is always displayed by explicit request. Move the copy glyph inside
  the combined ID/password button, retaining the30-second clipboard cleanup.
- Labeled and unlabeled pastes only fill fields. History selection also only
  fills fields. A separate Enter/button click is required, even for an already
  open session. Existing Connect restores that session without a duplicate.
- User explicitly chose persistence after app exit. Successful first presentation
  now commits the submitted numeric PIN to a separate10-entry CurrentUser-DPAPI
  vault, restricted by LocalStore ACL. Failed/pending attempts are not committed.
  The metadata history still accepts no PIN. Retain only matching recent IDs;
  clearing history clears the vault and pending remember intents. No automatic
  retries or promises that a remembered PIN survives remote rotation. Previous
  versions stored no PIN, so old rows require one successful54 connection first.
- SupportReport's existing allowlist excludes the vault and peer names. Release
  export forbids DPAPI/private files. DPAPI protects at rest from other Windows
  accounts, not malware running as the same user. No portable credential export.
- Add optional peer-name telemetry over the existing encrypted data channel,
  after SDP/DTLS verification and before authorization expiry. Exact session and
  nonce, version1, bounded valid UTF-8 and one accepted label per attempt are
  required. Name transmission failure does not terminate media. The Windows
  name is a peer-provided label, never authorization/identity. Old peers ignore
  the optional telemetry type; they continue to show ID. No server change.
  Clear the active peer label on chat/session reset so a reused incoming slot
  cannot display the preceding user's machine name before new verification.
  Store valid display names in encrypted partner metadata without changing its
  connection timestamp. Keep name+ID together in chat; do not put names in logs.
- Chat rows were Focusable=false, interfering with normal ListBox mouse
  selection. Restore normal focusable recipient rows; test their routed mouse
  selection rather than assigning SelectedItem directly. Keep private and
  explicit broadcast contexts separate from video/input/file authorization.
-22×56-DIP compact dock, smaller header controls and up to120-DIP recipient
  list. Retain work-area/DPI clamping, captured header gesture and no DragMove.
- Add per-row X with the recipient's own stop command; none for broadcast or
  archives. The primary incoming row previously used stop-all. Give it an
  isolated slot0 stop/restart, retaining other Host workers and outgoing Views.
  Fence callbacks first; await native cleanup before releasing slot0, keep
  poison/ownership, and cancel restart if stop-all/expiry/closing supersedes it.
  Global stop waits for an already retiring primary. Header X still collapses
  chat; no remote shutdown command was introduced.
  The global barrier tracks native retirement only, not replacement startup;
  an enrollment failure must not strand stop-all behind its own exit callback.
  Keep an explicit main-window Stop sharing action for all incoming Host slots
  and the password-access policy; per-row X never substitutes for that action.

## Validation and observed failures

The first Desktop run passed229/230; its UI source contract still expected the
two removed copy glyph buttons. Updated that contract to require no separate
copy buttons and one glyph in the combined action. This is an intentional UI
change, not an ignored test failure. Later results belong in delivery evidence.
Additional contracts cover DPAPI persistence/bounds/corruption/clear, report
exclusion, peer-label validation, no paste autoconnect even when Connect is
enabled, remember-only-after-presentation, X isolation and global-stop unwind.

Native network contracts passed785 checks, including eight new name/nonce/
session/UTF-8/length/control-character cases. These are fixtures, not remote
hostname/video acceptance. No new performance benchmark is claimed.

The initial native rebuild failed because the existing VS2019 location was no
longer registered with the Visual Studio Installer. CMake's installed help
documents portable-instance selection with location+version. Preserved the
entire prior build as `build/network-preview53-preserved`, configured a NEW
`build/network` using the existing installation/version16.11.35931.194,
MSVC19.29 and SDK19041. No tool installation/repair or registry edit.
The existing pinned dependency checkouts and MbedTLS prefix remain unchanged.
Rebuilt the final transport source after the initial build to eliminate a
source-edit/build overlap. Final package tests run sequentially.

## Reproduction

```powershell
# On a NEW build directory if no compatible cache exists:
& .\.tools\cmake\cmake\data\bin\cmake.exe -S . -B build/network -G 'Visual Studio 16 2019' -A x64 '-DCMAKE_GENERATOR_INSTANCE=C:/Program Files (x86)/Microsoft Visual Studio/2019/Community,version=16.11.35931.194' -DNOVA_BUILD_NETWORK=ON -DCMAKE_RUNTIME_OUTPUT_DIRECTORY=bin
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 4
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
```

Physical two-computer names/chat/X/input, repeated participant reconnect,
per-monitor DPI, packet-loss and30+ minute dual-session soak remain UNVERIFIED.
The prior owner-focus interruption and WinHTTP/WebIO retention remain OPEN.
This UI release does not prove unlimited duration or commercial readiness.
