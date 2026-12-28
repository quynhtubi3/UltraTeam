// In-memory TURN rendezvous for two real ICE agents. The test replaces ONLY
// the stream transport. All peer addresses below belong to RFC 5737 TEST-NET.
#include "juice.h"
#include "stun.h"
#include "turn.h"
#include "turn_tls.h"
#include <windows.h>
#include <stdio.h>
#include <string.h>

typedef struct endpoint {
    addr_record_t relay;
    char queue[32][4096];
    int sizes[32];
    unsigned head,tail;
    uint16_t channel;
    int channels_sent,closed;
    HANDLE gathered,received;
} endpoint_t;
enum { fixture_pairs = 12 };
static endpoint_t peers[2*fixture_pairs];
#ifdef NOVA_VIDEO_FIXTURE
static LONG tls_blocked=0, blocked_opens=0;
int fixture_blocked_opens(void){return (int)InterlockedCompareExchange(&blocked_opens,0,0);}
void block_fixture_tls(void){InterlockedExchange(&tls_blocked,1);}
void *primary_leg(unsigned i){return i<2 ? &peers[i] : NULL;}
void *sibling_leg(unsigned pair,unsigned i) {
    return pair>=1 && pair<fixture_pairs && i<2 ? &peers[2*pair+i] : NULL;
}
#endif
static SRWLOCK guard=SRWLOCK_INIT;

void *nova_tls_open(unsigned port) {
#ifdef NOVA_VIDEO_FIXTURE
    if(InterlockedCompareExchange(&tls_blocked,0,0)){InterlockedIncrement(&blocked_opens);return NULL;}
#endif
    return port==443 ? &peers[0] : port==5349 ? &peers[1] : NULL;
}
void nova_tls_close(void *h) { if(h) ((endpoint_t *)h)->closed++; }

static int push(endpoint_t *dst,const char *data,int length) {
    if(length<=0 || length>4096 || dst->tail-dst->head>=32) return -1;
    unsigned slot=dst->tail++%32;
    memcpy(dst->queue[slot],data,length);
    dst->sizes[slot]=length;
    return 0;
}
static int forward(endpoint_t *from,endpoint_t *to,const char *payload,size_t n) {
    char wire[4096];
    if(to->channel)
        return push(to,wire,turn_wrap_channel_data(wire,sizeof(wire),payload,n,to->channel));
    stun_message_t indication={0};
    indication.msg_method=STUN_METHOD_DATA;
    indication.msg_class=STUN_CLASS_INDICATION;
    indication.peers[0]=from->relay;
    indication.peers_size=1;
    indication.data=payload;
    indication.data_size=n;
    return push(to,wire,stun_write(wire,sizeof(wire),&indication,NULL));
}
static int route(endpoint_t *from,const char *data,size_t length) {
    endpoint_t *to=&peers[(from-peers)^1];
    if(length>4096 || length<4) return -1;
    if(is_channel_data(data,length)) {
        const unsigned char *bytes=(const unsigned char *)data;
        if(bytes[0]*256+bytes[1]!=from->channel || bytes[2]*256+bytes[3]!=length-4) return -1;
        ++from->channels_sent;
        return forward(from,to,data+4,length-4);
    }
    char wire[4096];
    memcpy(wire,data,length);
    stun_message_t request={0},reply={0};
    if(stun_read(wire,length,&request)<0) return -1;
    if(request.msg_method==STUN_METHOD_SEND)
        return request.data && request.peers_size==1 &&
            addr_record_is_equal(request.peers,&to->relay,true)
            ? forward(from,to,request.data,request.data_size) : -1;
    reply.msg_method=request.msg_method;
    memcpy(reply.transaction_id,request.transaction_id,STUN_TRANSACTION_ID_SIZE);
    strcpy(reply.credentials.realm,"pilot.invalid");
    strcpy(reply.credentials.nonce,"synthetic-nonce");
    if(!request.has_integrity) {
        if(request.msg_method!=STUN_METHOD_ALLOCATE)return -1;
        reply.msg_class=STUN_CLASS_RESP_ERROR;
        reply.error_code=401;
    } else {
        if(!stun_check_integrity(wire,length,&request,"fixture"))return -1;
        reply.msg_class=STUN_CLASS_RESP_SUCCESS;
        strcpy(reply.credentials.username,"pilot");
        switch(request.msg_method) {
        case STUN_METHOD_ALLOCATE:
            reply.relayed=from->relay;
            reply.lifetime=60;
            reply.lifetime_set=true;
            break;
        case STUN_METHOD_REFRESH:
            reply.lifetime=request.lifetime_set && request.lifetime==0 ? 0 : 60;
            reply.lifetime_set=true;
            break;
        case STUN_METHOD_CREATE_PERMISSION:
        case STUN_METHOD_CHANNEL_BIND:
            if(request.peers_size!=1 || !addr_record_is_equal(request.peers,&to->relay,true))return -1;
            if(request.msg_method==STUN_METHOD_CHANNEL_BIND)from->channel=request.channel_number;
            break;
        default: return -1;
        }
    }
    int size=stun_write(wire,sizeof(wire),&reply,request.has_integrity?"fixture":NULL);
    return push(from,wire,size);
}
int nova_tls_send(void *h,const char *data,size_t length) {
    AcquireSRWLockExclusive(&guard);
    int result=h?route(h,data,length):-1;
    ReleaseSRWLockExclusive(&guard);
    return result<0?-1:(int)length;
}
int nova_tls_receive(void *h,char *out,size_t capacity) {
    if(!h)return -1; // Same failure contract as turn_tls.cpp.
    endpoint_t *peer=h;
    int n=0;
    AcquireSRWLockExclusive(&guard);
    if(peer->tail!=peer->head) {
        unsigned slot=peer->head++%32;
        n=peer->sizes[slot];
        if(n>0 && (size_t)n<=capacity)memcpy(out,peer->queue[slot],n);
        else n=-1;
    }
    ReleaseSRWLockExclusive(&guard);
    return n;
}
void init_turn_fixture(void) {
    // Only reset the primary pair when rebuilding after the simulated cut.
    for (int i=0; i<2; ++i) {
        memset(&peers[i],0,sizeof(endpoint_t));
        endpoint_t *peer=&peers[i];
        struct sockaddr_in *addr=(struct sockaddr_in *)&peer->relay.addr;
        addr->sin_family=AF_INET;
        addr->sin_port=htons(40001+i);
        addr->sin_addr.s_addr=htonl(0xc0000201+i);
        peer->relay.len=sizeof(*addr);
        peer->relay.socktype=SOCK_DGRAM;
    }
}

#ifdef NOVA_VIDEO_FIXTURE
int init_sibling_fixture(unsigned pair) {
    if(pair<1 || pair>=fixture_pairs)return 0;
    for(int i=0;i<2;++i){
        peers[i+2*pair].relay=peers[i].relay;
        ((struct sockaddr_in *)&peers[i+2*pair].relay.addr)->sin_port=htons((uint16_t)(40001+100*pair+i));
    }
    return 1;
}
#endif
#ifndef NOVA_VIDEO_FIXTURE
static void candidate(juice_agent_t *a,const char *sdp,void *user) {
    if(strstr(sdp,"typ relay"))SetEvent(((endpoint_t *)user)->gathered);
}
static void receive(juice_agent_t *a,const char *data,size_t n,void *user) {
    if(n==5 && memcmp(data,user==peers?"fromB":"fromA",5)==0)
        SetEvent(((endpoint_t *)user)->received);
}
int main(void) {
    init_turn_fixture();
    juice_set_log_level(JUICE_LOG_LEVEL_NONE);
    juice_agent_t *agents[2]={0};
    char sdp[2][JUICE_MAX_SDP_STRING_LEN];
    int result=1;
    for(int i=0;i<2;++i) {
        endpoint_t *peer=&peers[i];
        peer->gathered=CreateEventW(NULL,TRUE,FALSE,NULL);
        peer->received=CreateEventW(NULL,TRUE,FALSE,NULL);
        juice_config_t cfg={0};
        cfg.bind_address="127.0.0.1";
        cfg.cb_candidate=candidate;
        cfg.cb_recv=receive;
        cfg.user_ptr=peer;
        agents[i]=juice_create(&cfg);
        juice_turn_server_t relay={"nova-tls.invalid","pilot","fixture",i?5349:443};
        if(!agents[i] || juice_add_turn_server(agents[i],&relay) || juice_gather_candidates(agents[i]))goto done;
    }
    result=2;
    for(int i=0;i<2;++i)
        if(WaitForSingleObject(peers[i].gathered,2500)!=WAIT_OBJECT_0 ||
            juice_get_local_description(agents[i],sdp[i],sizeof(sdp[i])))goto done;
    result=3;
    for(int i=0;i<2;++i)if(juice_set_remote_description(agents[i],sdp[1-i]))goto done;
    result=4;
    for(int k=0;k<300;++k) {
        if(juice_get_state(agents[0])==JUICE_STATE_COMPLETED &&
           juice_get_state(agents[1])==JUICE_STATE_COMPLETED) {
            result=5;
            if(juice_send(agents[0],"fromA",5)<0 || juice_send(agents[1],"fromB",5)<0)goto done;
            if(WaitForSingleObject(peers[0].received,1500)==WAIT_OBJECT_0 &&
               WaitForSingleObject(peers[1].received,1500)==WAIT_OBJECT_0)result=0;
            break;
        }
        Sleep(20);
    }
done:
    for(int i=0;i<2;++i)if(agents[i])juice_destroy(agents[i]);
    for(int i=0;i<2;++i) {
        if(peers[i].gathered)CloseHandle(peers[i].gathered);
        if(peers[i].received)CloseHandle(peers[i].received);
        if(!result && (!peers[i].channels_sent || peers[i].closed!=1))result=6;
    }
    printf("pair stage=%d channel_packets=%d/%d\n",result,peers[0].channels_sent,peers[1].channels_sent);
    return result;
}
#endif
