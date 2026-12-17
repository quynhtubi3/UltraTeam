// Included in the pinned pilot agent only. No synthetic address is ever
// sent on the wire. socktype distinguishes this record from UDP/TCP sources.
#include "turn_tls.h"
#define NOVA_TLS_RECORD (-129)
typedef struct {
    agent_turn_state_t base;
    void *stream;
} nova_turn_t;

// ICE relay policy alone filters advertised candidates. For the isolated
// TLS-only test also fence direct peer-reflexive traffic at the agent.
static bool nova_tls_marker(const char *host) {
    return host && (!strcmp(host, "nova-tls.invalid") || !strcmp(host, "resume-tls.invalid"));
}
static bool nova_tls_only(const juice_agent_t *agent) {
    if (agent->config.stun_server_host || agent->config.turn_servers_count < 1) return false;
    for (int i=0; i<agent->config.turn_servers_count; ++i) {
        const char *host = agent->config.turn_servers[i].host;
        if (!nova_tls_marker(host)) return false;
    }
    return true;
}

static int nova_tls_record(addr_record_t *record, uint16_t port) {
    if (port != 443 && port != 5349) return -1;
    memset(record, 0, sizeof(*record));
    struct sockaddr_in *sa = (struct sockaddr_in *)&record->addr;
    sa->sin_family = AF_INET;
    sa->sin_port = htons(port);
    record->len = sizeof(*sa);
    record->socktype = NOVA_TLS_RECORD;
    return 1;
}

static int nova_tls_dispatch(juice_agent_t *agent, const addr_record_t *dst,
                             const char *data, size_t size) {
    for (int i=0; i<agent->entries_count; ++i) {
        agent_stun_entry_t *e = &agent->entries[i];
        if (&e->record == dst && e->type == AGENT_STUN_ENTRY_TYPE_RELAY && e->turn)
            return nova_tls_send(((nova_turn_t *)e->turn)->stream, data, size);
    }
    return -1;
}

// The existing ICE connection lock is held here. TLS workers never call ICE.
static bool nova_tls_drain(juice_agent_t *agent) {
    bool active = false;
    for (int i=0; i<agent->entries_count; ++i) {
        agent_stun_entry_t *e = &agent->entries[i];
        if (e->type != AGENT_STUN_ENTRY_TYPE_RELAY || e->record.socktype != NOVA_TLS_RECORD ||
            !e->turn || e->state == AGENT_STUN_ENTRY_STATE_FAILED) continue;
        for (int k=0; k<32; ++k) {
            char data[4096];
            int n = nova_tls_receive(((nova_turn_t *)e->turn)->stream, data, sizeof(data));
            if (n<0) {
                e->state = AGENT_STUN_ENTRY_STATE_FAILED;
                e->next_transmission = 0;
                agent_update_gathering_done(agent);
                break;
            }
            active = true;
            if (n==0) break;
            agent_input(agent, data, (size_t)n, &e->record, NULL);
        }
    }
    return active;
}
