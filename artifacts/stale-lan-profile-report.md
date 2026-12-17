# C cannot register: stale LAN profile and explicit bundled-default recovery

Baseline 55a2b05 / preview.7. Operator reports C cannot connect/get a password,
while C's browser opens https://3tview.ezsoft.vn/health with status ok. The
operator then confirmed C's saved WSS endpoint is wss://172.16.5.116:8443/ws,
the prior LAN deployment. This is not the public service endpoint.

ServiceProfile.Load intentionally prioritizes an explicit per-user profile over
the installer's public default. Therefore upgrading preserved that LAN endpoint.
This is a confirmed configuration mismatch, not evidence of a codec/TURN defect.
It does not independently explain the previous approved black-video session on
a different machine pair; that physical-media gate remains open.

## Actual endpoint checks from A

DNS A=123.30.158.166; no AAAA address returned. Public health and readiness return
200, readiness cloudflare-udp/persistent. Empty invalid challenge POST returned
400 enrollment-rejected (route exists; this is not a successful registration).
Strict SslStream TLS1.2 check with hostname, certificate chain, revocation and
expected pin succeeded, SslPolicyErrors.None. Public SHA256 leaf is
EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A.
Preview.7's shipped public profile exists and matches the release manifest hash.
These checks establish A reachability, not every network's reachability.

## Changes in preview.8

- Settings: Dùng máy chủ mặc định của bản cài. Read ONLY the named bounded public
  profile in the application directory; validate WSS/pins, reject development,
  private CA, linked or oversized presets. Show a Yes/No confirmation defaulting
  to No. On confirmation, save the whole preset together, clear enrollment from
  the old server, preserve device identity and reauthenticate. No silent migration,
  arbitrary server discovery or reuse of old credentials on a new server.
- Settings content can scroll so the additional recovery action does not clip
  save/version controls on small or scaled screens.
- Enrollment failures distinguish DNS, TCP, TLS, proxy and timeout. Certificate
  validation records safe rejection categories (hostname/chain/time/pin/missing),
  retaining the existing strict allow/deny behavior. No exception text, certificate
  subjects, addresses, keys or credentials are placed in these messages/journals.
- Before native launch, connection failures now have a bounded per-process
  diagnostic journal under the protected profile. Background writes are serialized
  and awaited before report export/disposal. This closes the diagnostic gap where
  C could not register and thus had no native journal to export.
- Existing support-report filtering recognizes only the new allowlisted codes.
  No automatic upload. No proxy, firewall, clock, OS trust-store or remote server
  configuration change. Native media/transport code is unchanged except version.

## Verification and physical gate

Managed desktop tests after changes: 52/52 PASS. Include real local TLS enrollment
wrong-pin rejection with tls-pin classification, public-preset validation and a
pre-native DNS-error fixture whose report contains the safe code and no injected
secret. Fixtures are not proof of C registration or real remote video.
Final release suite and live isolated public-registration/recovery observations
are recorded after packaging. User guidance for existing preview.7 was provided:
set public WSS + verified pin, disable development profile, clear the private CA,
save and reconnect. The operator subsequently confirmed C is online and has a
temporary password: C REGISTRATION RECOVERY PASS (operator evidence). This is
not proof of B-to-C media delivery.

Final release verification: server 115/115, desktop 52/52, CTest 12/12 PASS;
native Release build, self-contained publish and unsigned test installer PASS.
Clean release source a4442bc300c6, app 1.0.0-preview.8, file 1.0.0.7.

Actual isolated GUI recovery from A used the exact published payload with its
public preset and a deliberately unreachable local-development user profile.
No on the scoped configuration confirmation left the old profile hash intact.
Yes saved the full public preset; identity.dpapi hash was unchanged. Real
public HTTPS enrollment and native authenticated WSS registration then reached
online, and the application closed normally. No host/view approval, desktop
capture or input injection occurred. Configuration confirmation automation was
restricted to that owned fixture and its exact confirmation window, not a
remote-access approval. Raw private fixture evidence remains ignored under
artifacts/desktop/preset-recovery-test-410f8fd591d74c5cae1a2f364e0875aa (see
.tools/preset-recovery-test-root.txt for the authoritative generated path).

Desktop handoff `3TView-CaiDat-preview8.zip`, 46,165,176 bytes;
SHA256 `92C941DDDCF3C872ECD5FFA56B91C9B9D25EBBAD1264E9A86C6CD888FD8D6FE9`.
Fresh extraction and all SHA256SUMS entries verified. Contains only installer,
guide, public manifest and this report before this hash footer. No fixture/private
profile/PFX/token is included. Current real A application was not replaced.

On 2026-11-05 the operator answered the B-to-C, manually approved view-only test
with "Có hình desktop thật trên B". Record B-to-C desktop viewing PASS at the
operator-observation level. No approval/capture was automated by the agent.
Exact client versions, physical network arrangement, ICE candidate path, paired
frame/codec logs, duration, FPS/latency and revocation were not supplied for that
run. Do not infer TURN use, measured performance, remote-control success, or full
physical Internet qualification from this observation. It does not prove every
previous black-video failure is resolved. Existing ZIP files/hashes are unchanged.

UNVERIFIED: prior B-to-other-host black
video; paired physical LAN/Internet metrics and media revocation/reconnect;
commercial signing, long-duration resource-retention and hardware execution gates.
