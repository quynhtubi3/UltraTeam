# Preview 113 ? continuous media during lease renewal

The server selects the new path only for approved renewable sessions with
streamRenewal on both authenticated registrations, established SDP bindings,
no handoff, no suspension or pending ICE and over 12 seconds to expiry.
Older peers and older servers use the existing suspend and resume path.

Each side gets its own random one-use challenge through its current signaling
channel. A separate pinned WSS connection authenticates the device and returns
the challenge bound to session, transport nonce and generation. It never
registers as another viewer or receives a grant. The server commits only after
both proofs, then the two original sockets request timed confirmation.
The channel nonce and input/chat epochs stay attached to the original DTLS
channels. A real reconnect still uses fresh transport credentials and epochs.
A missed eight-second proof window triggers ordinary authenticated renewal.
Revocation, expiry and local stop remain terminal for the old authorization.

## Operator checks

Use an isolated server and two updated clients first. At a 600-second lease
observe at least 3 renewals over 35 minutes. Compare lease-progress generation
with actual video presentation, preserve chat and a file transfer in progress.
Repeat on two remote machines for 90 minutes, interrupting one network only.
Verify the other session continues and deliberate stop cannot resume.
Compare direct and relayed paths separately. Existing TURN allocations are
not replaced by the new lease handshake. Actual relay lifetime and packet loss
still require network testing. Keep the old server package and protected backup.
Do not run an older binary against changed persistent state without review.
