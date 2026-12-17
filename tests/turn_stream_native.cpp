#include "turn_frames.h"
#include "turn_tls.h"
#include <chrono>
#include <thread>
#include <cstdio>
#include <string_view>
#include <random>
using namespace nova::relay;
using namespace std::chrono_literals;

static int challenge(unsigned port) {
    auto* stream=nova_tls_open(port);
    if(!stream) return 1;
    Bytes request={0,3,0,8,0x21,0x12,0xa4,0x42,0,0,0,0,0,0,0,0,0,0,0,0,0,0x19,0,4,17,0,0,0};
    std::random_device random;
    for(int i=8;i<20;++i) request[i]=uint8_t(random());
    bool ok=false;
    if(nova_tls_send(stream,(const char*)request.data(),request.size())==28) {
        uint8_t response[4096]{};
        auto deadline=std::chrono::steady_clock::now()+12s;
        while(std::chrono::steady_clock::now()<deadline) {
            int n=nova_tls_receive(stream,(char*)response,sizeof response);
            if(n<0) break;
            if(n==0) {std::this_thread::sleep_for(5ms);continue;}
            if(n<20 || response[0]!=1 || response[1]!=0x13 ||
               !std::equal(request.begin()+8,request.begin()+20,response+8)) break;
            bool unauthorized=false,nonce=false,realm=false;
            int i=20;
            while(i+4<=n) {
                int type=response[i]*256+response[i+1],length=response[i+2]*256+response[i+3];
                if(i+4+length>n) break;
                if(type==9 && length>=4 && response[i+6]==4 && response[i+7]==1) unauthorized=true;
                if(type==20 && length) realm=true;
                if(type==21 && length) nonce=true;
                i+=4+int(padded(length));
            }
            ok=i==n && unauthorized && realm && nonce;
            break;
        }
    }
    nova_tls_close(stream);
    printf("native TURN TLS %u challenge=%s\n",port,ok?"OK":"FAILED");
    return ok?0:1;
}
int main(int argc,char** argv) {
    if(argc==2 && std::string_view(argv[1])=="--challenge") {
        int a=challenge(443);
        return a+challenge(5349);
    }
    if(argc!=1 || nova_tls_open(80))return 1;
    Bytes stream;
    std::vector<Bytes> expected;
    for(unsigned i=0;i<5;++i) {
        Bytes frame={0x40,1,0,uint8_t(i)};
        frame.resize(4+i,0xff);
        expected.push_back(frame);
        stream.insert(stream.end(),frame.begin(),frame.end());
        stream.resize(padded(stream.size()),0x55);
    }
    Bytes stun={1,3,0,0,0x21,0x12,0xa4,0x42};
    stun.resize(20);
    expected.push_back(stun);
    stream.insert(stream.end(),stun.begin(),stun.end());
    for(size_t k=1;k<=stream.size();k++) {
        Frames buffer;
        std::vector<Bytes> actual;
        for(size_t i=0;i<stream.size();i+=k)
            buffer.feed(stream.data()+i,std::min(k,stream.size()-i),[&](Bytes b){actual.push_back(b);});
        if(actual!=expected) return 2;
    }
    for(auto bad:{Bytes{0x50,0,0,0},Bytes{0,3,0,1},Bytes(20,0)}) {
        try {Frames{}.feed(bad.data(),bad.size(),[](Bytes){});return 3;}
        catch(const std::invalid_argument&) {}
    }
    return 0;
}
