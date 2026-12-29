"""Generate reviewed transport hooks without changing the upstream sources."""
from pathlib import Path
import hashlib
import sys

src, out = map(Path, sys.argv[1:])
pins = {
    'agent.c': 'A61C14BDEFAEC4C984605C2706212C4FEB137FCD458743ECF25F1E46953D562E',
    'icetransport.cpp': '49CC381C7F924E423F0DD078C7BA4F90FC68E82C7E086DC1C4C1E421F046163F',
    'dtlstransport.cpp': '7F7AFB50061077FF6C5E622AC446B7DCFD8CF19720AB7399C18EB3A1E1CCFF51',
}
data = src.read_bytes()
if hashlib.sha256(data).hexdigest().upper() != pins[src.name]:
    raise ValueError("Review TLS hooks for changed vendor source")
text = data.decode("utf8")

def replace(old, new):
    global text
    if text.count(old) != 1:
        raise ValueError("Unexpected vendor source layout: " + old)
    text = text.replace(old, new)

if src.name == 'agent.c':
    replace('#include "udp.h"', '#include "udp.h"\n#include "juice_tls.inc"')
    replace('sizeof(agent_turn_state_t)', 'sizeof(nova_turn_t)')
    original = 'addr_resolve(hostname, service, SOCK_DGRAM, records, DEFAULT_MAX_RECORDS_COUNT)'
    replace(original, 'nova_tls_marker(hostname) ? nova_tls_record(records, turn_server->port) : ' + original)
    original = 'entry->turn->password = turn_server->password;'
    replace(original, original + """
                    if (entry->record.socktype == NOVA_TLS_RECORD)
                        ((nova_turn_t *)entry->turn)->stream = nova_tls_open(turn_server->port);""")
    # Give host and UDP candidates a head start, but do not wait for a
    # full UDP timeout. Leave standalone TLS diagnostic routes untouched.
    # Only shorten the head start after an authenticated resume.
    original = '\t'*5 + 'agent_arm_transmission(agent, entry, STUN_PACING_TIME * i);'
    replace(original, '\t'*5 + '''agent_arm_transmission(agent, entry,
                        entry->record.socktype == NOVA_TLS_RECORD && !nova_tls_only(agent)
                        ? (strcmp(hostname, "resume-tls.invalid") == 0 ? 100 : 650)
                        : STUN_PACING_TIME * i);''')
    original = 'turn_destroy_map(&entry->turn->map);'
    replace(original, 'nova_tls_close(((nova_turn_t *)entry->turn)->stream);\n\t\t\t' + original)
    # The authenticated Allocate following a challenge is a new transaction.
    step = "stun_process_credentials(&msg->credentials, &entry->turn->credentials);"
    if text.count(step) != 4:
        raise ValueError("Unexpected credential processing layout")
    text = text.replace(step, step + "\n\t\t\tif (entry->record.socktype == NOVA_TLS_RECORD) entry->transaction_id_expired = true;", 2)
    # Reliable TLS must not queue duplicate Allocate requests during the
    # handshake. Keep the TCP timeout without entering ICE-TCP socket setup.
    original = "if (entry_is_tcp(entry)) {\r\n\t\t\tentry->retransmission_timeout = STUN_TCP_TIMEOUT;"
    replace(original,original.replace("if (entry_is_tcp(entry))", "if (entry_is_tcp(entry) || entry->record.socktype == NOVA_TLS_RECORD)"))
    original = 'return conn_send(agent, dst, data, size, ds);'
    replace(original, 'if (dst->socktype == NOVA_TLS_RECORD) return nova_tls_dispatch(agent, dst, data, size);\n\tif (nova_tls_only(agent)) return -1;\n\t' + original)
    original = 'agent_input(agent, buf, len, src, NULL);'
    replace(original, 'if (nova_tls_only(agent)) return 0;\n\t' + original)
    replace('return agent_bookkeeping(agent, next_timestamp);', """bool active = nova_tls_drain(agent);
    int ret = agent_bookkeeping(agent, next_timestamp);
    if (active) {
        timestamp_t due = current_timestamp() + 4;
        if (*next_timestamp > due) *next_timestamp = due;
    }
    return ret;""")
    replace('if (!msg->alternate_server.len ||', 'if (entry->record.socktype == NOVA_TLS_RECORD || !msg->alternate_server.len ||')
    replace('if (msg->mapped.len) {', 'if (entry->record.socktype != NOVA_TLS_RECORD && msg->mapped.len) {')
    original = 'switch (msg->msg_method) {'
    replace(original, """if ((entry->record.socktype == NOVA_TLS_RECORD || src->socktype == NOVA_TLS_RECORD)
        && src != &entry->record) return -1;
    """ + original)
elif src.name == 'dtlstransport.cpp':
    text = text.replace("\r\n", "\n")
    for header in ("dtlstransport", "dtlssrtptransport", "icetransport", "internals", "threadpool"):
        replace(f'#include "{header}.hpp"', f'#include "impl/{header}.hpp"')
    # An ICE callback can hold the agent mutex throughout start(). Registering
    # the receive callback can immediately replay buffered datagrams. Once in
    # Connecting, a worker can hold mSslMutex while sending through that agent.
    # Finish the Mbed TLS setup before exposing the handshake to that worker.
    setup = """\t{
\t\tstd::lock_guard lock(mSslMutex);
\t\tsize_t mtu = mMtu.value_or(DEFAULT_MTU) - 8 - 40; // UDP/IPv6
\t\tmbedtls_ssl_set_mtu(&mSsl, static_cast<unsigned int>(mtu));
\t\tPLOG_VERBOSE << "DTLS MTU set to " << mtu;
\t}"""
    publish = "\tregisterIncoming();\n\tchangeState(State::Connecting);"
    replace(publish + "\n\n" + setup, setup + "\n\n" + publish)
else:
    for header in ("icetransport", "internals", "transport", "utils"):
        replace(f'#include "{header}.hpp"', f'#include "impl/{header}.hpp"')
    # A TURN send in poll mode takes the same registry lock as ICE gathering
    # and receive callbacks for every other peer in this process. Isolate the
    # UDP agents. Keep mux and native ICE-TCP on their supported backends.
    replace("jconfig.concurrency_mode = JUICE_CONCURRENCY_MODE_POLL;",
            "jconfig.concurrency_mode = config.enableIceTcp ? JUICE_CONCURRENCY_MODE_POLL : JUICE_CONCURRENCY_MODE_THREAD;")
    replace('if (server.relayType != IceServer::RelayType::TurnUdp) {', """if (server.relayType == IceServer::RelayType::TurnTls &&
        (server.hostname == "turn.cloudflare.com" || server.hostname == "resume-tls.invalid") &&
        (server.port == 443 || server.port == 5349)) {
        if (server.hostname == "turn.cloudflare.com") server.hostname = "nova-tls.invalid";
    } else if (server.relayType != IceServer::RelayType::TurnUdp || server.hostname == "nova-tls.invalid" ||
               server.hostname == "resume-tls.invalid") {""")

out.parent.mkdir(parents=True,exist_ok=True)
if not out.exists() or out.read_bytes()!=text.encode("utf8"):
    out.write_bytes(text.encode("utf8"))
