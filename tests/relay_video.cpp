// Diagnostic without capture, rendering, input, enrollment or a signaling listener.
// Both peers and the SDP exchange stay in this process. Require relayed ICE on
// both sides and compare every reassembled H.264 frame to the embedded sample.
#ifdef NOVA_VIDEO_FIXTURE
#include <winsock2.h>
#include "network/recovery.h"
#include "network/impairment.h"
#define THREE_TVIEW_AUDIO_TEST
#include "network/system_audio.h"
#include <atomic>
#endif
#include "network/ice.h"
#include "network/turn_tls.h"
#include "network/transport.h"
#include "media_wait.h"
#include <iostream>
#include <chrono>
#include <array>
#include <mutex>
#include <thread>
#ifdef NOVA_VIDEO_FIXTURE
extern "C" void init_turn_fixture(void);
extern "C" int init_sibling_fixture(unsigned);
extern "C" void block_fixture_tls(void);
extern "C" int fixture_blocked_opens(void);
extern "C" void* primary_leg(unsigned);
extern "C" void* sibling_leg(unsigned,unsigned);
#endif
using namespace nova::net;
using namespace std::chrono_literals;
using Clock=std::chrono::steady_clock;
namespace {
constexpr int total=150;
constexpr auto frameOffset(unsigned index){
    return std::chrono::microseconds(index*1000000ULL/30);
}
// The 32-bit intermediate used to wrap after 143 seconds at 30 fps.
static_assert(frameOffset(4295)>frameOffset(4294) && frameOffset(5400)==180s);
void require(bool pass) {if(!pass)throw std::runtime_error("relay test");}
#ifdef NOVA_VIDEO_FIXTURE
// Keep the UDP destination open so Windows never generates port-unreachable.
struct SilentUdp {
    SOCKET sock=INVALID_SOCKET;
    unsigned port=0;
    void open() {
        WSADATA data{};
        require(WSAStartup(MAKEWORD(2,2),&data)==0);
        sock=socket(AF_INET,SOCK_DGRAM,IPPROTO_UDP);
        require(sock!=INVALID_SOCKET);
        sockaddr_in address{};
        address.sin_family=AF_INET;
        address.sin_addr.s_addr=htonl(INADDR_LOOPBACK);
        int size=sizeof(address);
        require(bind(sock,reinterpret_cast<sockaddr*>(&address),size)==0);
        require(getsockname(sock,reinterpret_cast<sockaddr*>(&address),&size)==0);
        port=ntohs(address.sin_port);
        DWORD timeout=3000;
        require(setsockopt(sock,SOL_SOCKET,SO_RCVTIMEO,reinterpret_cast<char*>(&timeout),sizeof timeout)==0);
    }
    void expectAllocate() {
        char packet[4096]{};
        require(recv(sock,packet,sizeof packet,0)>=20 && packet[0]==0 && packet[1]==3);
    }
    SilentUdp()=default;
    SilentUdp(const SilentUdp&)=delete;
    ~SilentUdp(){if(sock!=INVALID_SOCKET){closesocket(sock);WSACleanup();}}
};
// Serve the fixture's TURN protocol over two real loopback UDP sockets.
// Cutting the path keeps both sockets bound and discards all traffic.
struct UdpRelay {
    SilentUdp legs[2];
    std::atomic<bool> cut{false},quit{false},failed{false};
    std::atomic<unsigned> dropped{0};
    std::thread worker;
    void start(unsigned sibling=0) {
        for(auto& leg:legs)leg.open();
        worker=std::thread([this,sibling]{
            sockaddr_in peer[2]{};
            void* handles[]={sibling?sibling_leg(sibling,0):primary_leg(0),sibling?sibling_leg(sibling,1):primary_leg(1)};
            while(!quit) {
                fd_set reads;
                FD_ZERO(&reads);
                for(auto& leg:legs)FD_SET(leg.sock,&reads);
                timeval timeout{0,10000};
                if(select(0,&reads,nullptr,nullptr,&timeout)<0){failed=true;return;}
                for(int i=0;i<2;++i){
                    auto sock=legs[i].sock;
                    if(!FD_ISSET(sock,&reads))continue;
                    char packet[4096];
                    sockaddr_in source{};
                    int len=sizeof(source);
                    int n=recvfrom(sock,packet,sizeof packet,0,reinterpret_cast<sockaddr*>(&source),&len);
                    if(n<=0){failed=true;return;}
                    if(cut){++dropped;continue;}
                    if(source.sin_addr.s_addr!=htonl(INADDR_LOOPBACK) ||
                       (peer[i].sin_port && source.sin_port!=peer[i].sin_port))continue;
                    peer[i]=source;
                    if(nova_tls_send(handles[i],packet,n)<0){
                        std::cout<<"UDP_FIXTURE_REJECT leg="<<i<<" size="<<n<<" type="
                                 <<(256u*(unsigned char)packet[0]+(unsigned char)packet[1])<<std::endl;
                        failed=true;return;
                    }
                }
                for(int i=0;i<2;++i){
                    char packet[4096];
                    int n;
                    while((n=nova_tls_receive(handles[i],packet,sizeof packet))>0){
                        if(cut)continue;
                        if(sendto(legs[i].sock,packet,n,0,reinterpret_cast<sockaddr*>(&peer[i]),sizeof peer[i])!=n){
                            failed=true;return;
                        }
                    }
                    if(n<0){failed=true;return;}
                }
            }
        });
    }
    void stop(){quit=true;if(worker.joinable())worker.join();}
    ~UdpRelay(){stop();}
};
#endif
template<class Ready> void waitFor(Ready ready,std::chrono::milliseconds timeout) {
    const auto end=Clock::now()+timeout;
    while(!ready()) {require(Clock::now()<end);std::this_thread::sleep_for(5ms);}
}
struct Sample {
    std::array<rtc::binary,30> frames;
    std::vector<bool> received;
    Clock::time_point last{};
    std::vector<int64_t> gaps;
#ifdef NOVA_VIDEO_FIXTURE
    std::vector<Clock::time_point> submitted;
    std::vector<int64_t> transit;
    unsigned slowSubmissions=0,slowDelivery=0;
    int64_t maxSubmitGap=0;
#endif
    Clock::time_point first{};
    int count=0;
    bool invalid=false;
    std::mutex lock;
    explicit Sample(size_t limit=total):received(limit) {
        auto resource=FindResourceW(nullptr,MAKEINTRESOURCEW(101),MAKEINTRESOURCEW(10));
        require(resource!=nullptr);
        auto n=SizeofResource(nullptr,resource);
        auto p=static_cast<const rtc::byte*>(LockResource(LoadResource(nullptr,resource)));
        require(p && n>0);
        for(auto& frame:frames) {
            require(n>=4);
            uint32_t size=0;memcpy(&size,p,4);p+=4;n-=4;
            require(size>0 && size<=n);
            frame.assign(p,p+size);
            n-=size;p+=size;
        }
        require(!n);
    }
    void accept(rtc::binary bytes,uint32_t timestamp) {
        std::lock_guard guard(lock);
        auto index=timestamp/3000u-1;
        if(timestamp%3000u || index>=received.size() || received[index] || bytes!=frames[index%30]) {
#ifdef NOVA_VIDEO_FIXTURE
            if(!invalid) {
                const auto reason=timestamp%3000u ? "timestamp" : index>=received.size() ? "range" :
                                  received[index] ? "duplicate" : "payload";
                std::cout<<"FRAME_INVALID reason="<<reason<<" timestamp="<<timestamp
                         <<" bytes="<<bytes.size()<<" accepted="<<count;
                if(index<received.size())std::cout<<" expected_bytes="<<frames[index%30].size();
                std::cout<<std::endl;
            }
#endif
            invalid=true;
            return;
        }
        received[index]=true;
        auto now=Clock::now();
#ifdef NOVA_VIDEO_FIXTURE
        if(index<submitted.size()){
            transit.push_back(std::chrono::duration_cast<std::chrono::microseconds>(now-submitted[index]).count());
            if(index){
                const auto gap=std::chrono::duration_cast<std::chrono::microseconds>(submitted[index]-submitted[index-1]).count();
                maxSubmitGap=std::max<int64_t>(maxSubmitGap,gap);
                if(gap>100000)++slowSubmissions;
                if(count && now-last>100ms && gap<=100000)++slowDelivery;
            }
        }
#endif
        if(!count)first=now;
        else gaps.push_back(std::chrono::duration_cast<std::chrono::microseconds>(now-last).count());
        last=now;
        ++count;
    }
};
#ifdef NOVA_VIDEO_FIXTURE
struct RepairStage final : rtc::MediaHandler {
    RtpRepair repair;
    void report(const Impairment& loss) {
        auto& c=repair.counters;
        std::cout<<"REPAIR_DETAIL dropped="<<loss.dropped<<" nack_packets="<<c.nackPackets
                 <<" retransmitted="<<loss.retransmitted<<" repaired="<<c.repaired
                 <<" late="<<c.late<<" unrecoverable="<<c.unrecoverable
                 <<" queued="<<c.queued<<" max_repair_us="<<c.maxRepairUs<<std::endl;
    }
    void incoming(rtc::message_vector& packets,const rtc::message_callback& send)override{
        repair.incoming(packets,send,microseconds(),[]{});
    }
};
#endif
struct Peers {
    std::shared_ptr<rtc::PeerConnection> a,b;
    std::shared_ptr<rtc::Track> sender,receiver;
    std::shared_ptr<rtc::DataChannel> ca,cb;
#ifdef NOVA_VIDEO_FIXTURE
    std::shared_ptr<RepairStage> repairStage;
    std::shared_ptr<Impairment> loss;
    std::shared_ptr<ReceiverReports> reports=std::make_shared<ReceiverReports>();
#endif
    ~Peers(){
        for(auto& t:{sender,receiver})if(t){t->resetCallbacks();t->close();}
        for(auto& c:{ca,cb})if(c){c->resetCallbacks();c->close();}
        for(auto& p:{a,b})if(p){p->resetCallbacks();p->close();}
    }
};
rtc::Configuration route(unsigned port,unsigned udp=0,bool recovering=false,bool adaptive=false,unsigned alternate=0) {
    std::string username,password;
#ifdef NOVA_VIDEO_FIXTURE
    username="pilot";password="fixture";
#else
    require(GetFileType(GetStdHandle(STD_INPUT_HANDLE))==FILE_TYPE_PIPE);
    for(auto* s:{&username,&password}) {
        char buf[514]{};
        require(bool(std::cin.getline(buf,sizeof buf)));
        *s=buf;
        SecureZeroMemory(buf,sizeof buf);
    }
#endif
    Json grant={{"turnTlsServers",Json::array({Json{
        {"url","turns:turn.cloudflare.com:"+std::to_string(port)+"?transport=tcp"},
        {"username",username},{"password",password}}})}};
    rtc::Configuration config;
    config.disableAutoNegotiation=true;
    config.disableFingerprintVerification=false;
    config.mtu=DataMtu;
    config.bindAddress="127.0.0.1";
#ifdef NOVA_VIDEO_FIXTURE
    if(udp) {
        grant["iceServers"]=Json::array({Json{{"url","turn:127.0.0.1:"+std::to_string(udp)+"?transport=udp"},
            {"username","pilot"},{"password","fixture"}}});
        if(alternate)grant["iceServers"].push_back(Json{{"url","turn:127.0.0.1:"+std::to_string(alternate)+"?transport=udp"},
            {"username","pilot"},{"password","fixture"}});
        config.iceServers=configuredIceServers(grant);
        config.iceTransportPolicy=rtc::TransportPolicy::Relay;
        pilotIce(config,adaptive?RelayPilot::Adaptive:RelayPilot::Fallback,grant,recovering,alternate?1u:0u);
        if(alternate)require(config.iceServers.front().port==alternate);
        require(config.iceServers.size()==((adaptive || recovering)?2u:1u));
        return config;
    }
#endif
    pilotIce(config,RelayPilot::TlsOnly,grant,false);
    return config;
}
void verify(rtc::PeerConnection& pc,bool direct=false){
    auto desc=pc.remoteDescription();
    if(!desc || !desc->fingerprint() || pc.remoteFingerprint().value!=desc->fingerprint()->value){
#ifdef NOVA_VIDEO_FIXTURE
        std::cout<<"VERIFY_FAILED fingerprint"<<std::endl;
#endif
        require(false);
    }
    rtc::Candidate local,remote;
#ifdef NOVA_VIDEO_FIXTURE
    // Only wait for a missing pair. Never accept a direct or unverified pair.
    if(!pc.getSelectedCandidatePair(&local,&remote)){
        std::cout<<"VERIFY_WAIT nomination"<<std::endl;
        waitFor([&]{return pc.getSelectedCandidatePair(&local,&remote);},1s);
    }
#else
    require(pc.getSelectedCandidatePair(&local,&remote));
#endif
#ifdef NOVA_VIDEO_FIXTURE
    // A check may beat SDP candidate processing. Require exact agreement
    // with a signalled endpoint, plus the local route check on BOTH peers.
    if(remote.type()==rtc::Candidate::Type::PeerReflexive){
        require(remote.resolve() && remote.address() && remote.port());
        for(auto advertised:desc->candidates()){
            if(advertised.type()!=(direct?rtc::Candidate::Type::Host:rtc::Candidate::Type::Relayed))continue;
            if(advertised.resolve() && advertised.address()==remote.address() &&
               advertised.port()==remote.port() && advertised.transportType()==remote.transportType()){
                remote=advertised;
                break;
            }
        }
    }
    if(direct){
        require(local.type()==rtc::Candidate::Type::Host && remote.type()==rtc::Candidate::Type::Host);
        return;
    }
#endif
    if(local.type()!=rtc::Candidate::Type::Relayed || remote.type()!=rtc::Candidate::Type::Relayed){
#ifdef NOVA_VIDEO_FIXTURE
        std::cout<<"VERIFY_FAILED types="<<int(local.type())<<","<<int(remote.type())<<std::endl;
#endif
        require(false);
    }
}
void gather(rtc::PeerConnection& pc,rtc::Description::Type type,bool direct=false) {
    pc.setLocalDescription(type);
    waitFor([&]{
#ifdef NOVA_VIDEO_FIXTURE
        // As in trickle ICE, use an available relay without waiting for UDP expiry.
        if(auto desc=pc.localDescription();desc && !desc->candidates().empty())return true;
#endif
        return pc.gatheringState()==rtc::PeerConnection::GatheringState::Complete;
    },15s);
    auto candidates=pc.localDescription()->candidates();
    require(!candidates.empty());
    for(const auto& c:candidates)require(c.type()==(direct?rtc::Candidate::Type::Host:rtc::Candidate::Type::Relayed));
}
void connectPair(Peers& pair,const std::shared_ptr<Sample>& sample,const char*& stage,
                 unsigned udpA,unsigned udpB,bool recovering,bool adaptive=false,bool direct=false,unsigned altA=0,unsigned altB=0,
                 unsigned loadSlot=0) {
        auto phase=[&](const char* name){
            stage=name;
            if(loadSlot)std::cout<<"LOAD slot="<<loadSlot<<" phase="<<name<<std::endl;
        };
        phase("routes");
#ifdef NOVA_VIDEO_FIXTURE
        if(direct){
            rtc::Configuration config;
            config.disableAutoNegotiation=true;
            config.disableFingerprintVerification=false;
            config.mtu=DataMtu;
            pair.a=std::make_shared<rtc::PeerConnection>(config);
            pair.b=std::make_shared<rtc::PeerConnection>(config);
        }else
#endif
        {
            pair.a=std::make_shared<rtc::PeerConnection>(route(443,udpA,recovering,adaptive,altA));
            pair.b=std::make_shared<rtc::PeerConnection>(route(5349,udpB,recovering,adaptive,altB));
        }
        rtc::Description::Video out("video",rtc::Description::Direction::SendOnly);
        rtc::Description::Video in("video",rtc::Description::Direction::RecvOnly);
        for(auto* desc:{&out,&in})desc->addH264Codec(96,"profile-level-id=42c01e;packetization-mode=1;level-asymmetry-allowed=1");
        out.addSSRC(424242,"3tview-host","desktop","desktop");
        pair.sender=pair.a->addTrack(out);
        pair.receiver=pair.b->addTrack(in);
        auto config=std::make_shared<rtc::RtpPacketizationConfig>(424242u,"3tview-host",uint8_t{96},90000u);
        using Split=rtc::NalUnit::Separator;
        auto sender=std::make_shared<rtc::H264RtpPacketizer>(Split::LongStartSequence,config,H264FragmentBytes);
        auto receiver=std::make_shared<rtc::H264RtpDepacketizer>(Split::LongStartSequence);
#ifdef NOVA_VIDEO_FIXTURE
        sender->addToChain(std::make_shared<rtc::RtcpSrReporter>(config));
        sender->addToChain(pair.reports);
        receiver->addToChain(std::make_shared<rtc::RtcpReceivingSession>());
        if(pair.loss){
            sender->addToChain(std::make_shared<NackHistory>(pair.loss));
            sender->addToChain(pair.loss);
            pair.repairStage=std::make_shared<RepairStage>();
            receiver->addToChain(pair.repairStage);
        }
#endif
        pair.sender->setMediaHandler(sender);
        pair.receiver->setMediaHandler(receiver);
#ifdef NOVA_VIDEO_FIXTURE
        pair.receiver->onFrame([sample,stage=pair.repairStage,loss=pair.loss](rtc::binary bytes,rtc::FrameInfo meta){
            sample->accept(std::move(bytes),meta.timestamp);
            if(stage && loss){
                std::lock_guard guard(sample->lock);
                if(sample->invalid){
                    std::cout<<"DAMAGED timestamp="<<meta.timestamp<<" marked="<<stage->repair.damaged(meta.timestamp)<<std::endl;
                    stage->report(*loss);
                }
            }
        });
#else
        pair.receiver->onFrame([sample](rtc::binary bytes,rtc::FrameInfo meta){sample->accept(std::move(bytes),meta.timestamp);});
#endif
        rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{4};
        pair.ca=pair.a->createDataChannel("probe",init);
        pair.cb=pair.b->createDataChannel("probe",init);
        phase("allocate443");
        gather(*pair.a,rtc::Description::Type::Offer,direct);
        phase("set-offer");
        pair.b->setRemoteDescription(*pair.a->localDescription());
        phase("allocate5349");
        gather(*pair.b,rtc::Description::Type::Answer,direct);
        phase("set-answer");
        pair.a->setRemoteDescription(*pair.b->localDescription());
        phase("ice-dtls");
        waitFor([&]{return pair.ca->isOpen() && pair.cb->isOpen() && pair.sender->isOpen() && pair.receiver->isOpen();},16s);
        phase("verify-route");
        verify(*pair.a,direct);verify(*pair.b,direct);
        phase("reverse");
        pair.cb->send(std::string("ready"));
        waitFor([&]{auto m=pair.ca->receive();return m && std::get<rtc::string>(*m)=="ready";},3s);
}
#ifdef NOVA_VIDEO_FIXTURE
// Only receivers open WASAPI (silent render). Senders provide synthetic
// PCM on the same negotiated IDs as the two roles. No device capture.
struct AudioProbe {
    uint16_t id;
    std::shared_ptr<rtc::DataChannel> sender;
    SystemAudio receiver;
    bool ready=false;
    AudioProbe(rtc::PeerConnection& from,rtc::PeerConnection& to,uint16_t stream)
        :id(stream),receiver(to,false,[]{return true;},stream){
        rtc::DataChannelInit init;
        init.negotiated=true;init.id=id;init.reliability.maxRetransmits=0;
        sender=from.createDataChannel(id==10?"3tviewer.system-audio.v1":"3tviewer.microphone.v1",init);
    }
    bool listen(int64_t until){
        receiver.tick(microseconds(),until);
        if(ready)return true;
        if(!sender->isOpen())return false;
        sender->send(std::string("offer"));
        auto reply=sender->receive();
        ready=reply && std::get<std::string>(*reply)=="listen";
        return ready;
    }
    void checkResult(const char* routeName,int64_t until,int64_t begin){
        const auto& s=receiver.measurements();
        std::cout<<"AUDIO route="<<routeName<<" stream="<<id<<" received="<<s.accepted.load()
                 <<" played="<<s.played.load()<<" invalid="<<s.invalid.load()
                 <<" discarded="<<s.discarded.load()<<" empty="<<s.empty.load()
                 <<" max_gap_us="<<s.maxGap.load()<<" first_us="<<s.firstUs.load()-begin<<std::endl;
        require(s.accepted==100 && s.played>=98 && !s.invalid && s.played+s.discarded==100);
        receiver.tick(microseconds(),until,false);
        sender->close();
    }
};
void audioBurst(Peers& pair,const char* routeName){
    AudioProbe system(*pair.a,*pair.b,10),outbound(*pair.a,*pair.b,14),inbound(*pair.b,*pair.a,16);
    const std::array<AudioProbe*,3> streams{&system,&outbound,&inbound};
    const auto start=microseconds(),until=start+6000000;
    waitFor([&]{
        bool all=true;
        for(auto stream:streams)if(!stream->listen(until))all=false;
        return all;
    },3s);
    nova::MediaWait timer;
    const auto began=microseconds();
    const auto begin=Clock::now();
    for(int i=0;i<130;++i){
        timer.until(begin+i*10ms);
        for(auto stream:streams){
            stream->receiver.tick(microseconds(),until);
            if(i>=100)continue;
            rtc::binary block(480);
            block.front()=std::byte{0x55};block.back()=std::byte{0xaa};
            stream->sender->send(std::move(block));
        }
    }
    for(auto stream:streams)stream->checkResult(routeName,until,began);
}
// Keep an independent UDP video stream alive across the entire interruption.
// Withhold application pongs, but let normal receiver reports flow.
struct Sibling {
    UdpRelay relay;
    Peers pair;
    std::shared_ptr<Sample> sample=std::make_shared<Sample>(3600);
    std::atomic<bool> quit{false};
    std::thread worker;
    unsigned sent=0;
    bool failed=false,oldAlarm=false,newAlarm=false;
    unsigned slot=0;
    void start(const char*& stage,unsigned index,bool loadTest=false){
        slot=index;
        if(loadTest){
            sample=std::make_shared<Sample>(9000);
            pair.loss=std::make_shared<Impairment>(Json::object());
        }
        if(loadTest)std::cout<<"LOAD slot="<<slot<<" phase=relay"<<std::endl;
        require(init_sibling_fixture(slot)==1);
        relay.start(slot);
        try{
            connectPair(pair,sample,stage,relay.legs[0].port,relay.legs[1].port,false,false,false,0,0,loadTest?slot:0);
        }catch(...){
            if(loadTest)std::cout<<"LOAD slot="<<slot<<" phase=failed-"<<stage<<std::endl;
            throw;
        }
        if(loadTest)std::cout<<"LOAD slot="<<slot<<" phase=connected"<<std::endl;
        worker=std::thread([this]{
            try{
                RelaySilence oldDetector,detector;
                nova::MediaWait timer;
                const auto start=Clock::now();
                auto next=start;
                while(!quit){
                    require(sent<sample->received.size() && !relay.failed);
                    const auto now=Clock::now();
                    if(now>=next){
                        auto us=std::chrono::duration_cast<std::chrono::microseconds>(now-start).count()+1;
                        next=now+1s;
                        require(pair.ca->isOpen() && pair.ca->bufferedAmount()<65536);
                        pair.ca->send(std::string("ping"));
                        auto bytes=pair.a->bytesReceived();
                        oldAlarm|=oldDetector.missed(us,bytes,true);
                        newAlarm|=detector.missed(us,bytes,true,pair.reports->count.load());
                    }
                    const auto& frame=sample->frames[sent%30];
                    {std::lock_guard guard(sample->lock);sample->submitted.push_back(Clock::now());}
                    pair.sender->sendFrame(frame.data(),frame.size(),rtc::FrameInfo((sent+1)*3000u));
                    ++sent;
                    timer.until(start+frameOffset(sent));
                }
            }catch(...){failed=true;}
        });
        waitFor([&]{std::lock_guard guard(sample->lock);require(!sample->invalid && !relay.failed);return sample->count>=15;},3s);
        if(loadTest)std::cout<<"LOAD slot="<<slot<<" phase=streaming"<<std::endl;
    }
    void stop(){quit=true;if(worker.joinable())worker.join();}
    void check(){
        stop();
        {std::lock_guard guard(sample->lock);
        std::cout<<"SIBLING_STATUS sent="<<sent<<" received="<<sample->count<<" reports="<<pair.reports->count.load()
                 <<" worker_failed="<<failed<<" udp_failed="<<relay.failed.load()<<" invalid="<<sample->invalid<<std::endl;}
        require(!failed && !relay.failed);
        waitFor([&]{std::lock_guard guard(sample->lock);return sample->count==sent;},3s);
        verify(*pair.a);verify(*pair.b);
        const auto token=std::string("after-")+std::to_string(slot);
        pair.cb->send(token);
        waitFor([&]{auto m=pair.ca->receive();return m && std::get<rtc::string>(*m)==token;},3s);
        std::lock_guard guard(sample->lock);
        require(!sample->gaps.empty());
        std::sort(sample->gaps.begin(),sample->gaps.end());
        auto& transit=sample->transit;
        require(transit.size()==sent && sent>1);
        std::sort(transit.begin(),transit.end());
        const auto elapsed=std::chrono::duration<double>(sample->last-sample->first).count();
        require(elapsed>0);
        std::cout<<"MEDIA_TIMING slot="<<slot<<" fps="<<(sent-1)/elapsed
                 <<" p50_transit_us="<<transit[(sent-1)/2]<<" p95_transit_us="<<transit[(sent*95-1)/100]
                 <<" max_submit_gap_us="<<sample->maxSubmitGap<<" slow_submissions="<<sample->slowSubmissions
                 <<" slow_delivery="<<sample->slowDelivery
                 <<" over_100ms="<<std::count_if(sample->gaps.begin(),sample->gaps.end(),[](auto us){return us>100000;})<<std::endl;
        std::cout<<"SIBLING frames="<<sample->count<<"/"<<sent<<" max_gap_us="<<sample->gaps.back()
                 <<" p95_gap_us="<<sample->gaps[(sample->gaps.size()*95-1)/100]
                 <<" reports="<<pair.reports->count.load()<<" old_alarm="<<oldAlarm
                 <<" new_alarm="<<newAlarm<<" slot="<<slot<<" reverse=ok"<<std::endl;
        require(!sample->invalid && sent>=300 && pair.reports->count.load()>1 && oldAlarm && !newAlarm);
    }
    ~Sibling(){stop();}
};
Clock::time_point interruptStream(const char*& stage,bool early,bool warm,bool partial,bool stable,unsigned gapMs,bool audio,
                                  Clock::time_point& detectedAt) {
    UdpRelay relay;
    relay.start();
    Peers pair;
    auto sample=std::make_shared<Sample>(stable?450:total);
    connectPair(pair,sample,stage,relay.legs[0].port,relay.legs[1].port,false);
    if(audio){stage="udp-audio";audioBurst(pair,"udp");}
    stage="udp-video";
    auto start=Clock::now();
    RelaySilence silence;
    nova::MediaWait timer;
    const unsigned before=stable?330:warm?120:30;
    for(unsigned i=0;i<before;++i){
        timer.until(start+frameOffset(i));
        if(warm && i%30==0 && (!partial || i>=60)){
            auto now=Clock::now();
            pair.ca->send(std::string("ping"));
            require(!silence.missed(std::chrono::duration_cast<std::chrono::microseconds>(now-start).count()+1,
                                    pair.a->bytesReceived(),true,pair.reports->count.load(),true));
            waitFor([&]{auto m=pair.cb->receive();return m && std::get<rtc::string>(*m)=="ping";},1s);
            pair.cb->send(std::string("pong"));
            waitFor([&]{auto m=pair.ca->receive();return m && std::get<rtc::string>(*m)=="pong";},1s);
            require(Clock::now()-now<=350ms);
            silence.pong(std::chrono::duration_cast<std::chrono::microseconds>(now-start).count()+1,
                         std::chrono::duration_cast<std::chrono::microseconds>(Clock::now()-start).count()+1);
        }
        const auto& frame=sample->frames[i%30];
        pair.sender->sendFrame(frame.data(),frame.size(),rtc::FrameInfo((i+1)*3000u));
    }
    waitFor([&]{std::lock_guard guard(sample->lock);require(!sample->invalid && !relay.failed);return sample->count==before;},3s);
    verify(*pair.a);verify(*pair.b);
    stage="udp-detect";
    auto cut=Clock::now();
    relay.cut=true;
    if(gapMs && gapMs<=2000){
        // Allow the restored peer to answer before the third probe. The 2s
        // case cuts UDP 100ms before the next scheduled ping.
        auto firstProbe=cut+(gapMs==2000?100ms:0ms);
        const auto probe=[&]{
            pair.ca->send(std::string("ping"));
            require(!silence.missed(std::chrono::duration_cast<std::chrono::microseconds>(Clock::now()-start).count()+1,
                                    pair.a->bytesReceived(),true,pair.reports->count.load(),true));
        };
        std::this_thread::sleep_until(firstProbe);probe();
        std::this_thread::sleep_until(firstProbe+1s);probe();
        std::this_thread::sleep_until(cut+std::chrono::milliseconds(gapMs));
        relay.cut=false;
        pair.cb->send(std::string("recovered"));
        waitFor([&]{auto m=pair.ca->receive();return m && std::get<rtc::string>(*m)=="recovered";},1s);
        std::this_thread::sleep_until(firstProbe+2s);probe();
        const auto& frame=sample->frames[before%30];
        pair.sender->sendFrame(frame.data(),frame.size(),rtc::FrameInfo((before+1)*3000u));
        waitFor([&]{std::lock_guard guard(sample->lock);return !sample->invalid && sample->count==before+1;},2s);
        require(relay.dropped>0 && !relay.failed);
        std::cout<<"GAP_RECOVERED same_peer=1 gap_ms="<<gapMs<<" frames="<<before+1<<std::endl;
        return {};
    }
    bool detected=false;
    auto nextProbe=cut;
    auto broken=[](const auto& pc){
        using State=rtc::PeerConnection::State;
        auto state=pc->state();
        return state==State::Failed || state==State::Disconnected || state==State::Closed;
    };
    for(unsigned i=before;!broken(pair.a) && !broken(pair.b);++i){
        require(Clock::now()-cut<50s && !relay.failed);
        const auto now=Clock::now();
        if(early && now>=nextProbe) {
            nextProbe=now+1s;
            require(pair.ca->isOpen() && pair.ca->bufferedAmount()<65536);
            pair.ca->send(std::string("ping"));
            if(silence.missed(std::chrono::duration_cast<std::chrono::microseconds>(now-start).count()+1,
                              pair.a->bytesReceived(),true,pair.reports->count.load(),warm)) {
                detected=true;
                break;
            }
        }
        if(i<sample->received.size() && pair.sender->isOpen()){
            const auto& frame=sample->frames[i%30];
            pair.sender->sendFrame(frame.data(),frame.size(),rtc::FrameInfo((i+1)*3000u));
        }
        std::this_thread::sleep_for(34ms);
    }
    detectedAt=Clock::now();
    relay.stop();
    require(!relay.failed && relay.dropped>0 && (!early || detected));
    {std::lock_guard guard(sample->lock);require(sample->count==before && !sample->invalid);}
    if(stable)require(Clock::now()-cut>=2s && Clock::now()-cut<3s);
    else if(partial)require(Clock::now()-cut>=6s && Clock::now()-cut<8s);
    else if(warm)require(Clock::now()-cut<6s);
    const auto evidence=silence.evidence();
    std::cout<<"UDP_CUT frames="<<before<<" dropped="<<relay.dropped.load()<<" detect_ms="
             <<std::chrono::duration_cast<std::chrono::milliseconds>(detectedAt-cut).count()
             <<" threshold_s="<<evidence.required<<" silent_ms="<<evidence.silentUs/1000
             <<" prompt="<<evidence.consecutiveReplies<<" near="<<evidence.nearReplies<<std::endl;
    return cut;
}
#endif
}
int main(int argc,char** argv) {
    const char* stage="start";
    auto sample=std::shared_ptr<Sample>();
    try {
#ifdef NOVA_VIDEO_FIXTURE
        init_turn_fixture();
#else
        require(argc==2 && std::string(argv[1])=="--tls-media");
#endif
        rtc::InitLogger(rtc::LogLevel::None);
        sample=std::make_shared<Sample>();
        unsigned udpA=0,udpB=0;
        Clock::time_point cut{};
#ifdef NOVA_VIDEO_FIXTURE
        SilentUdp a,b,initial;
        Clock::time_point detectedAt{};

        std::vector<std::unique_ptr<Sibling>> siblings;
        UdpRelay replacement;
        const bool rotate=argc==2 && std::string(argv[1])=="--quad-rotate";
        const bool udpResume=rotate || (argc==2 && std::string(argv[1])=="--dual-udp-resume");
        const std::string mode=argc==2?argv[1]:"";
        const bool soak=mode=="--load-12-soak";
        if(soak)sample=std::make_shared<Sample>(5400);
        const unsigned load=mode=="--load-8"?8u:(mode=="--load-12" || soak)?12u:0u;
        const bool audio=mode=="--audio-switch";
        const bool quadRepair=audio || load || mode=="--quad-chain-repair";
        const bool chain=quadRepair || (argc==2 && std::string(argv[1])=="--chain");
        if(chain){
            auto directSample=std::make_shared<Sample>();
            Peers direct;
            connectPair(direct,directSample,stage,0,0,false,false,true);
            stage="direct-video";
            for(unsigned i=0;i<30;++i){
                auto& frame=directSample->frames[i];
                direct.sender->sendFrame(frame.data(),frame.size(),rtc::FrameInfo((i+1)*3000u));
                std::this_thread::sleep_for(33ms);
            }
            waitFor([&]{std::lock_guard guard(directSample->lock);require(!directSample->invalid);return directSample->count==30;},3s);
            std::cout<<"DIRECT_OK frames=30 reverse=ok; fixture closing direct pair"<<std::endl;
        }
        const bool partial=argc==2 && std::string(argv[1])=="--dual-partial";
        const bool triple=argc==2 && std::string(argv[1])=="--triple";
        unsigned gapMs=mode=="--quad-gap"?1600u:0u;
        for(unsigned seconds : {2u,3u,4u,5u,15u,25u,60u})
            if(mode=="--quad-gap-"+std::to_string(seconds))gapMs=seconds*1000;
        const bool stable=gapMs || mode=="--quad-stable";
        const bool quad=quadRepair || stable || rotate || (argc==2 && std::string(argv[1])=="--quad");
        const bool warm=triple || quad || partial || chain || udpResume || (argc==2 && std::string(argv[1])=="--dual-warm");
        if(warm || (argc==2 && std::string(argv[1])=="--dual")){
            const unsigned count=load?load-1:quad?3u:triple?2u:1u;
            for(unsigned slot=1;slot<=count;++slot){
                siblings.push_back(std::make_unique<Sibling>());
                siblings.back()->start(stage,slot,load!=0);
            }
        }
        if(!siblings.empty() || (argc==2 && (std::string(argv[1])=="--midstream" || std::string(argv[1])=="--early"))) {
            cut=interruptStream(stage,!siblings.empty() || std::string(argv[1])=="--early",warm,partial,stable,gapMs,audio,detectedAt);
            if(gapMs && gapMs<=2000){
                for(auto& sibling:siblings)sibling->quit=true;
                for(auto& sibling:siblings)sibling->check();
                return 0;
            }
            if(gapMs){
                // Model a link unavailable on all routes until the specified
                // instant. This excludes signaling and real ICE retry delays.
                std::this_thread::sleep_until(cut+std::chrono::milliseconds(gapMs));
                std::cout<<"LINK_RESTORED gap_ms="<<gapMs<<std::endl;
            }
            init_turn_fixture();
            if(udpResume) {
                if(rotate){block_fixture_tls();a.open();b.open();}
                replacement.start();
            } else {
                a.open();b.open();udpA=a.port;udpB=b.port;
            }
        }else if(argc==2 && std::string(argv[1])=="--udp-loss") {
            stage="udp-loss";
            initial.open();
            {
                rtc::PeerConnection first(route(443,initial.port,false));
                auto channel=first.createDataChannel("probe");
                first.setLocalDescription(rtc::Description::Type::Offer);
                initial.expectAllocate();
                auto desc=first.localDescription();
                require(desc && desc->candidates().empty());
                first.close();
            }
            a.open();b.open();udpA=a.port;udpB=b.port;
        }
#endif
        Peers pair;
#ifdef NOVA_VIDEO_FIXTURE
        if(quadRepair || mode=="--repair-tls")
            pair.loss=std::make_shared<Impairment>(Json{{"testLossPercent",2u}});
        if(rotate)
            connectPair(pair,sample,stage,a.port,b.port,true,true,false,replacement.legs[0].port,replacement.legs[1].port);
        else if(udpResume)
            connectPair(pair,sample,stage,replacement.legs[0].port,replacement.legs[1].port,false);
        else
#endif
            connectPair(pair,sample,stage,udpA,udpB,udpA!=0 && cut!=Clock::time_point{},udpA!=0);
#ifdef NOVA_VIDEO_FIXTURE
        if(udpA){stage="mixed-udp";a.expectAllocate();b.expectAllocate();}
#endif
        stage="h264";
        nova::MediaWait timer;
        auto start=Clock::now();
        const unsigned frameCount=static_cast<unsigned>(sample->received.size());
        for(unsigned i=0;i<frameCount;++i) {
            timer.until(start+frameOffset(i));
            {std::lock_guard guard(sample->lock);require(!sample->invalid);}
            const auto& frame=sample->frames[i%30];
            pair.sender->sendFrame(frame.data(),frame.size(),rtc::FrameInfo((i+1)*3000u));
        }
        try{
            waitFor([&]{std::lock_guard guard(sample->lock);require(!sample->invalid);return sample->count==int(frameCount);},3s);
        }catch(...){
#ifdef NOVA_VIDEO_FIXTURE
            if(pair.repairStage && pair.loss)pair.repairStage->report(*pair.loss);
#endif
            throw;
        }
        verify(*pair.a);verify(*pair.b);
#ifdef NOVA_VIDEO_FIXTURE
        if(pair.loss){
            auto& c=pair.repairStage->repair.counters;
            std::cout<<"TLS_REPAIR drops="<<pair.loss->dropped<<" repaired="<<c.repaired
                     <<" unrecoverable="<<c.unrecoverable<<" queued="<<c.queued<<std::endl;
            require(pair.loss->dropped>0 && c.repaired>0 && !c.unrecoverable && !c.queued);
            if(quadRepair)require(siblings.size()==(load?load-1:3u) && cut!=Clock::time_point{} && !udpResume);
        }
        if(udpResume)require(!replacement.failed);
        if(audio){stage="tls-audio";audioBurst(pair,"tls-fixture");}
        if(rotate){
            require(fixture_blocked_opens()>=2);
            std::cout<<"ALTERNATE_UDP_OK blocked_tls="<<fixture_blocked_opens()<<std::endl;
        }
        if(!siblings.empty()){
            stage="sibling";
            for(auto& sibling:siblings)sibling->quit=true;
            for(auto& sibling:siblings)sibling->check();
        }
        if(cut!=Clock::time_point{}){
            std::lock_guard guard(sample->lock);
            std::cout<<(udpResume?"UDP_TO_UDP first_frame_ms=":"UDP_TO_FIXTURE first_frame_ms=")
                     <<std::chrono::duration_cast<std::chrono::milliseconds>(sample->first-cut).count()
                     <<" after_detect_ms="<<std::chrono::duration_cast<std::chrono::milliseconds>(sample->first-detectedAt).count()<<std::endl;
        }
#endif
        std::cout<<"VIDEO_OK frames="<<frameCount<<" relay=both reverse=ok\n";
        return 0;
    } catch(...) {
        std::cout<<"VIDEO_FAILED stage="<<stage;
        if(sample){std::lock_guard guard(sample->lock);std::cout<<" frames="<<sample->count<<" invalid="<<sample->invalid;}
#ifndef NOVA_VIDEO_FIXTURE
        for(unsigned port:{443u,5349u}) {
            unsigned phase=0,requests=0,reply=0,error=0;
            nova_tls_probe_status(port,&phase,&requests,&reply,&error);
            std::cout<<" "<<port<<"="<<phase<<","<<requests<<","<<reply<<","<<error;
        }
#endif
        std::cout<<std::endl;
        return 1;
    }
}
