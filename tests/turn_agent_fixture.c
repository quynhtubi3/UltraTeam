// In-memory substitute linked ONLY into the test executable. libjuice handles
// transactions, TURN authentication and creation of actual local ICE candidates.
#include "juice.h"
#include "stun.h"
#include "turn_tls.h"
#include <windows.h>
#include <stdio.h>
#include <string.h>

static struct fixture {
    unsigned port;
    char pending[4096];
    int count;
    int requests;
    int duplicates;
    ULONGLONG release_at;
    uint8_t initial[STUN_TRANSACTION_ID_SIZE];
    int closed;
    int bad_mac;
    int relay;
    HANDLE done;
} test;

void *nova_tls_open(unsigned port) {
    test.port=port;
    return &test;
}
void nova_tls_close(void *h) { if(h==&test) test.closed++; }
int nova_tls_send(void *h,const char *data,size_t length) {
    if(h!=&test || length>4096) return -1;
    if(test.count) {++test.duplicates;return -1;}
    char copy[4096];
    memcpy(copy,data,length);
    stun_message_t request={0},reply={0};
    if(stun_read(copy,length,&request)<0 || request.msg_method!=STUN_METHOD_ALLOCATE) return -1;
    ++test.requests;
    reply.msg_method=STUN_METHOD_ALLOCATE;
    memcpy(reply.transaction_id,request.transaction_id,STUN_TRANSACTION_ID_SIZE);
    strcpy(reply.credentials.realm,"pilot.invalid");
    strcpy(reply.credentials.nonce,"synthetic-nonce");
    if(!request.has_integrity) {
        reply.msg_class=STUN_CLASS_RESP_ERROR;
        memcpy(test.initial,request.transaction_id,STUN_TRANSACTION_ID_SIZE);
        reply.error_code=401;
        test.release_at=GetTickCount64()+750;
    } else {
        if(!memcmp(test.initial,request.transaction_id,STUN_TRANSACTION_ID_SIZE))return -1;
        if(strcmp(request.credentials.username,"pilot") ||
           !stun_check_integrity(copy,length,&request,"fixture"))return -1;
        reply.msg_class=STUN_CLASS_RESP_SUCCESS;
        reply.lifetime=60;
        reply.lifetime_set=true;
        strcpy(reply.credentials.username,"pilot");
        struct sockaddr_in *addr=(struct sockaddr_in *)&reply.relayed.addr;
        addr->sin_family=AF_INET;
        addr->sin_port=htons(40001);
        addr->sin_addr.s_addr=htonl(0xc0000201);
        reply.relayed.len=sizeof(*addr);
        reply.relayed.socktype=SOCK_DGRAM;
    }
    test.count=stun_write(test.pending,sizeof(test.pending),&reply,
        request.has_integrity?(test.bad_mac?"bad":"fixture"):NULL);
    return test.count>0?(int)length:-1;
}
int nova_tls_receive(void *h,char *out,size_t capacity) {
    if(h!=&test || test.count<0 || (size_t)test.count>capacity) return -1;
    if(GetTickCount64()<test.release_at)return 0;
    int n=test.count;
    if(n) memcpy(out,test.pending,n);
    test.count=0;
    return n;
}
static void candidate(juice_agent_t *a,const char *sdp,void *user) {
    if(strstr(sdp,"192.0.2.1 40001 typ relay")) {
        test.relay++;
        SetEvent(test.done);
    }
}
static int run(int bad) {
    memset(&test,0,sizeof(test));
    test.bad_mac=bad;
    test.done=CreateEventW(NULL,TRUE,FALSE,NULL);
    juice_config_t cfg={0};
    cfg.bind_address="127.0.0.1";
    cfg.cb_candidate=candidate;
    juice_agent_t *agent=juice_create(&cfg);
    juice_turn_server_t relay={"nova-tls.invalid","pilot","fixture",443};
    if(!agent || juice_add_turn_server(agent,&relay) || juice_gather_candidates(agent))return 2;
    WaitForSingleObject(test.done,bad?2000:4000);
    juice_destroy(agent);
    CloseHandle(test.done);
    printf("bad_mac=%d port=%u requests=%d relay=%d closed=%d\n",bad,test.port,test.requests,test.relay,test.closed);
    printf("delayed_challenge_ms=750 duplicate_requests=%d\n",test.duplicates);
    return test.port==443 && !test.duplicates && test.requests==2 && test.relay==!bad && test.closed==1?0:1;
}
int main(void) {
    juice_set_log_level(JUICE_LOG_LEVEL_NONE);
    int ok=run(0);
    return run(1) || ok;
}
