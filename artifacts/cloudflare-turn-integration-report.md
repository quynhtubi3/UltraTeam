# Cloudflare TURN adapter — 2026-11-04

Recovery baseline: d92e286. Operator registered Cloudflare TURN and selected
retaining the existing key after its exposure in chat. No pictured secret was
copied into source/config/logs or used for HTTP calls by the agent. The long-term
key is to be entered locally by the server166 operator, not into A/B packages.

## Implemented

- Explicit CloudflareTurn configuration, mutually exclusive with coturn/STUN Ice.
  Long-term key read from an absolute, restricted token file. No new SDK package.
- Fixed HTTPS issuer host/path, normal OS chain/hostname/revocation validation,
  no redirects/proxy/credentials downgrade. Four concurrent requests, five-second
  bounded issuance (including queue/response), response 16 KiB/max depth 8.
- API credential response translated to existing native url/username/password
  contract. Selects ONLY explicitly supported Cloudflare TURN UDP endpoints
  3478/443, plus public STUN. No turns/TCP-to-UDP rewriting or unauthenticated TURN.
- Async issuance starts only after host approval or authorized two-peer resume.
  Two distinct issuance calls for participants; no network I/O in SessionHub lock.
  Approvals withheld while pending. Final lookup rechecks session/nonce/expiry,
  cancellation, current peer objects and desktop grants; revocation/expiration/
  disconnect while API waits prevents late approval. Resume never extends expiry.
- External relative credential TTL uses remaining media authorization + 15 seconds
  of transit margin. TURN authentication may outlive the media grant briefly;
  media expiry is unchanged. No claim of exact issuer timestamp, immediate
  allocation revocation, Cloudflare-side session identity binding or live allocation.
- API errors fail the session as relay-unavailable rather than sending fake
  credentials or opening capture prematurely. No error bodies/headers in logs.
- Native accepts relayOnly in authorized approval in addition to local config;
  original peer/DTLS fingerprint checks, media core and inter-frame queues kept.
- Scoped server166 helper creates a separate publication/token/config, probes API
  before stopping old 18081 backend, checks PID/path/ACL/hash/state, keeps original
  binary/config/state. Plan-only default and explicit START-TURN. No IIS, firewall,
  trust-store, Hosting Bundle, restart or unattended service changes.

## Actual executed verification

- Signaling tests 115/115 PASS (93 existing + 22 provider/security tests).
  HTTP tests are FAKE transport fixtures, no paid Cloudflare API calls. Covers
  request endpoint/TTL/header contract, supported UDP-only conversion, 401/429/
  redirect, malformed/oversized response, cancellation, ambiguous configuration,
  pre-consent/no-viewer issuance, separate credentials, pending disconnect/close,
  actual product revocation, expiry, failure, resumed nonce/unchanged authorization.
- Desktop tests 39/39 PASS. Native Release build PASS; CTest 12/12 PASS, 26.52 s.
  Existing local captured-desktop GPU resource test is not a new Internet video run.
- Deployment helper PS5.1 AST parse PASS; target apply/UAC/PID swap not run on A.
- No new throughput/hardware/Internet benchmark. Public server remains old STUN
  build; no external API token was stored on A and no TURN session started.

## Required remaining execution

Stage the new server package on 166, inspect plan, then operator enters key ID and
API token privately. Real --probe-cloudflare response is UNVERIFIED. Only after
issuance succeeds switch owned backend and check public readiness/legacy site
metadata. Update native clients to matching source before claiming both honor
relayOnly. Existing B rule is path-based and need not be recreated on a normal
same-location update; its older hash-pinned diagnostic helper must not be rerun
against an updated engine. Confirm current A rule still matches whichever image
is launched. No client publication replacement has occurred in this milestone.

Then operator-approved physical relay session, actual selected relay candidate,
real H.264 presentation, revocation, reconnect, packet loss, memory and performance
are UNVERIFIED until executed. Credential API success is NOT relay acceptance.
Known handle retention, commercial security/license review, billing/usage caps,
code signing, service/autostart and cert renewal remain open. No remote input
injection or host consent was automated by these tests.

Official API/compatibility references:
https://developers.cloudflare.com/realtime/turn/generate-credentials/
https://developers.cloudflare.com/realtime/turn/
https://developers.cloudflare.com/realtime/turn/faq/

Windows operator workflow: deploy/windows/README-TURN166-VI.md.

## Published operator package

Self-contained win-x64 server publication PASS from source 9c870c4. Actual local
fixture used only a dummy key and user-only ACL token file: --validate-config
PASS, fresh loopback server /ready reports ready/persistent/cloudflare-udp, owned
fixture process stopped. No request to Cloudflare occurred. --probe-cloudflare
with a missing token file returned sanitized exit 1 before any HTTP call.

Desktop archive 3TView-TURN166-Cloudflare-20261104.zip, 48,653,549 bytes.
SHA256: DABD36D635DB0B29089BAB688E2963DCAE6B3163C16CBC77E8F42E7A2E3D95B8.
Fresh extraction verified all 351 manifest-listed payload files. No PFX/private
key/production token/server or client configuration included. Contains the
separate server executable/runtime, guarded helper, CMD entry point, Vietnamese
guide and dependency notices. Published API/credential probe on server166 and
elevated apply still UNVERIFIED. Final public /ready remains stun-only, peers=0;
the live service was not changed and no working Internet video is claimed.

## Operator deployment: real issuance and public readiness

Operator's first attempts failed token-format validation before private file
creation/backend stop; public service remained ready/stun-only. Operator then
entered the token locally and reported CONFIG_VALID and
CLOUDFLARE_ISSUANCE_OK udp_server_entries=3, with credential values omitted.
This is real Cloudflare issuance evidence from server166, not a mock response.
Independent normal-TLS curl from A immediately returned /ready ready, persistent,
iceMode=cloudflare-udp, peers=0. Thus new backend is publicly reachable through
existing IIS. No token was read or copied by the agent. The final helper terminal
message and post-swap legacy-site comparison still need operator confirmation.
TURN allocation, enforced relay and H.264 presentation remain UNVERIFIED; client
update for relayOnly and one controlled host-approved run are still required.
