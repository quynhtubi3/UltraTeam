# Server 166 1:N rollout preparation — 2026-11-11

Operator evidence: listener 127.0.0.1:18081, PID 42332, executable
`C:\3TView-Server166-preview18\app\ThreeTView.Signaling.exe`, preview.18.
Operator extracted and checked the preview.35 package successfully. The new
binary's `--validate-config` returned CONFIG_VALID against the existing private
configuration. Reported maxSessionsPerViewer=1, maxViewersPerHost=1,
sessionSeconds=600. These explain the server capacity restriction; they do not
prove that every failed multi-session attempt has no other cause.

Prepared `deploy/windows/Update-OneToMany166.ps1` from the existing chat updater.
It pins the new server payload manifest, checks files/version, rejects links and
unexpected application files, requires the expected protected private directory,
verifies the actual loopback listener/recorded PID/process path/start time and
defaults to plan only. Apply requires explicit UPDATE-1N confirmation and the
existing shared `chat-update.lock`. It validates a protected candidate before
stopping the owned backend, backs up configuration plus quiesced state and
verifies copied state hashes. Only the two quotas become 4/1. Other configuration
values are checked for preservation through JSON roundtrip. Canonical config
replacement uses same-volume File.Replace; the new process starts hidden with
the existing config path, and readiness/owner PID are checked before reporting
success. The original private backup and old binaries remain. No IIS, firewall,
TLS, TURN token, trust, service/autostart or session-duration change is included.

Validation executed on A: PowerShell parser PASS, 7/7 transformer checks PASS
(absent/existing/case-varied quotas, nested values, arrays/null preservation,
malformed root rejection), ZIP CRC and byte equality PASS. An initial test caught
PowerShell's loose PSCustomObject type test accepting a scalar; exact runtime
type validation fixed this and all seven checks then passed. Reproducible tests
are in `scripts/test-1n-updater.ps1`; they extract only the pure transformer AST,
never run the full updater, approve a Host or inject input. No engine/server
product code changed after the preview.35 release tests (137/150/17 PASS).

Desktop helper: `3TView-Update1N-preview35.zip`, SHA256
`02C42EEF378DF9F8CDC30F87DF5F466F296CCA83CE6811BF8509B55190403191`.
Extract to `C:\3TView-Update1N-preview35`; server app package must already be
at `C:\3TView-Server166-preview35`. The helper contains 1-KIEM-TRA.cmd,
2-CAP-NHAT.cmd, updater, instructions and hashes; no credentials or app binaries.
No execution-policy bypass is included. Policy rejection requires review.

**Full updater runtime on server 166, state migration, public 1:N video/control
and repeated reconnect cleanup are UNVERIFIED.** The next operator action is
plan-only inspection, then separately reviewed Apply during a session outage.
No production process has been stopped by work on A. A failed new startup does
not automatically run an old binary against potentially migrated state. Keep
the printed protected backup and review before recovery. Existing old launch
helpers still refer to old binaries and must not be run after this update.

## First operator Apply failure and correction

Operator reported Apply reached configuration replacement and threw
ArgumentException at File.Replace(staged, config, null); the old backend was
already stopped. This is a deployment failure, not successful migration.
The new backend start is after that line and was not reached. Reproduced on A
under Windows PowerShell/.NET Framework: null backup is marshaled to an empty
string and throws; source/target contents remained unchanged in the fixture.
Providing a fresh absolute backup path succeeded and retained the original.
The updater now supplies backup/config-before-replace.json. A real file-system
replacement regression was added; prior parser/transform tests did not cover it.
Original transferred helper ZIP remains unchanged (its old hash is historical).
Before any old-binary recovery, compare original config and full quiesced state
to the protected backup and confirm no loopback listener/new server is running.
Do not infer a successful production recovery or rerun until operator evidence.
