#include "network/chat.h"
#include "network/cursor_sync.h"
#define THREE_TVIEW_AUDIO_TEST
#include "network/system_audio.h"
#include "network/camera.h"
#include "network/file_transfer.h"
#include <rtc/rtc.hpp>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <mutex>
#include <psapi.h>
using namespace nova::net;
double cpuSeconds();
namespace {
void require(bool condition){if(!condition)throw std::runtime_error("Chat SCTP integration assertion failed");}
template<class F> void waitFor(F check){auto until=std::chrono::steady_clock::now()+std::chrono::seconds(15);while(!check()){if(std::chrono::steady_clock::now()>=until)throw std::runtime_error("Chat SCTP integration timeout");std::this_thread::sleep_for(std::chrono::milliseconds(10));}}
struct Pair {
    std::shared_ptr<rtc::PeerConnection> a,b;
    std::shared_ptr<rtc::DataChannel> ca,cb;
    ~Pair(){for(auto& c:{ca,cb})if(c){c->resetCallbacks();c->close();}for(auto& p:{a,b})if(p){p->resetCallbacks();p->close();}}
};
#include "audio_playback_fixture.h"
void playoutQueueCheck(){
    PlayoutQueue queue;
    for(unsigned padding:{0u,1u,239u,240u,241u,479u,480u,481u,720u}){
        queue.clear();queue.padding(padding);
        const auto slots=9-(padding+239)/240;
        for(unsigned i=0;i<slots;++i)require(queue.enqueue(rtc::binary(1,std::byte(i)),100)==0);
        require(queue.enqueue(rtc::binary(1,std::byte{55}),100)==1 && queue.size()==slots);
        require(queue.take().front()==std::byte{1});
        require(queue.expire(100+slots*10000-1)==0);
        require(queue.expire(100+slots*10000)==slots-1 && queue.size()==0);
    }
    queue.padding(0);
    for(unsigned i=0;i<9;++i)require(!queue.enqueue(rtc::binary(1,std::byte(i)),100));
    for(unsigned i=0;i<3;++i){
        require(queue.take().front()==std::byte(i));
        queue.padding((i+1)*240);
    }
    require(queue.size()==6 && queue.enqueue(rtc::binary(1),101)==1);
    queue.clear();require(queue.take().empty());
}
void roomMediaCheck(){
    RoomMediaQueue q;
    const std::string pcm=std::string(854,'A')+"==";
    require(!q.push("1:13:"+pcm,1,0) && !q.push("1:00:",1,0) && !q.push("1:0:abcd",1,0));
    for(int i=0;i<8;++i)require(q.push("1:10:"+pcm,1,i));
    for(int i=5;i<8;++i){
        auto f=q.pop(9);require(f && f->arrived==i && f->speaker==10);
    }
    require(!q.pop(9));
    require(q.push("1:0:"+pcm,1,10) && q.push("1:12:"+pcm,1,11));
    require(q.push("1:0:",1,12));
    auto other=q.pop(13),stop=q.pop(14);
    require(other&&other->speaker==12&&stop&&stop->speaker==0&&stop->stop&&!q.pop(14));
    require(q.push("1:1:"+pcm,2,100)&&!q.pop(80100));
    require(q.push("2:0:",1,90000)&&q.push("1:0:"+pcm,2,90000));
    q.clearVoice();
    auto camera=q.pop(90001);require(camera&&camera->speaker==-1&&!q.pop(90001));
    for(int i=0;i<24;++i)require(q.push("2:0:ABCD",2,90001));
    require(!q.push("2:0:ABCD",2,90002));
    for(int i=0;i<12;++i)require(q.push("1:"+std::to_string(i)+":"+pcm,2,90003));
    require(q.push("1:11:",2,90004));
    int total=0,voices=0,stops=0;
    while(auto f=q.pop(90005)){++total;voices+=f->speaker>=0;stops+=f->stop;}
    require(total==24&&voices==12&&stops==1);
}
// No camera or microphone is opened. Use distinct synthetic samples in each direction.
void mediaPairCheck(){
    roomMediaCheck();
    nova::ComRuntime runtime;
    VoiceReturnGate gate;
    std::array<int16_t,240> block{};
    gate.played(block.data(),block.size(),100);require(!gate.duck(101));
    block[45]=700;gate.played(block.data(),block.size(),200);
    require(gate.duck(300)&&!gate.duck(200000));
    nova::ComPtr<IWICImagingFactory> factory;
    nova::check(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory)),"WIC fixture");
    auto a=CameraCapture::fixture(factory.Get(),12),b=CameraCapture::fixture(factory.Get(),196);
    require(!a.empty()&&!b.empty()&&a!=b);
    Pair p;rtc::Configuration cfg;cfg.disableAutoNegotiation=true;
    p.a=std::make_shared<rtc::PeerConnection>(cfg);p.b=std::make_shared<rtc::PeerConnection>(cfg);
    auto channel=[](auto pc,uint16_t stream){
        rtc::DataChannelInit init;init.negotiated=true;init.id=stream;init.reliability.maxRetransmits=0;
        return pc->createDataChannel(stream==18?"3tviewer.camera.v1":"3tviewer.microphone.v1",init);
    };
    auto allowed=[](){return true;};
    SystemAudio aSend(*p.a,true,allowed,14),bReceive(*p.b,false,allowed,14),
                bSend(*p.b,true,allowed,16),aReceive(*p.a,false,allowed,16);
    auto tick=[&](bool on){
        auto now=microseconds();
        for(auto device:{&aSend,&bSend,&aReceive,&bReceive}){
            device->synthetic=true;
            device->tick(now,now+500000,on);
        }
    };
    p.ca=channel(p.a,18);p.cb=channel(p.b,18);
    rtc::DataChannelInit media;media.negotiated=true;media.id=20;
    media.reliability.unordered=true;media.reliability.maxRetransmits=0;
    auto ra=p.a->createDataChannel("3tviewer.room-media.v1",media);
    auto rb=p.b->createDataChannel("3tviewer.room-media.v1",media);
    p.a->setLocalDescription(rtc::Description::Type::Offer);
    waitFor([&]{return p.a->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    p.b->setRemoteDescription(*p.a->localDescription());p.b->setLocalDescription(rtc::Description::Type::Answer);
    waitFor([&]{return p.b->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    p.a->setRemoteDescription(*p.b->localDescription());
    waitFor([&]{return p.ca->isOpen()&&p.cb->isOpen();});
    auto send=[](auto ch,const std::string& s){ch->send(reinterpret_cast<const std::byte*>(s.data()),s.size());};
    auto match=[](auto ch,const std::string& expected){
        waitFor([&]{auto m=ch->receive();if(!m)return false;
            auto& payload=std::get<rtc::binary>(*m);require(payload.size()==expected.size()&&!memcmp(payload.data(),expected.data(),payload.size()));return true;});
    };
    waitFor([&]{return ra->isOpen()&&rb->isOpen();});
    std::vector<int64_t> elapsed;
    nova::MediaWait timer;
    RoomMediaQueue qa,qb;
    for(int i=0;i<152;++i){
        auto frame=[&](char marker){
            if(!i)return "2:0:"+std::string(13000,marker);
            if(i==151)return std::string("1:0:");
            return std::string(i%2?"1:0:":"1:12:")+std::string(854,marker)+"==";
        };
        auto fromA=frame('A'),fromB=frame('B');
        const auto sent=microseconds();
        ra->send(fromA);rb->send(fromB);
        auto expect=[&](auto ch,RoomMediaQueue& q,const std::string& data){
            auto m=ch->receive();
            while(!m && microseconds()-sent<1000000){
                timer.pause(std::chrono::microseconds(500));m=ch->receive();
            }
            require(m && q.push(std::get<rtc::string>(*m),1,microseconds()));
            auto f=q.pop(microseconds());
            require(f && f->text==data && f->stop==(i==151));
            if(i>0&&i<=150)elapsed.push_back(microseconds()-sent);
        };
        expect(ra,qa,fromB);expect(rb,qb,fromA);
        timer.pause(std::chrono::microseconds(20000-(microseconds()-sent)));
    }
    std::sort(elapsed.begin(),elapsed.end());
    std::cout<<"ROOM_VOICE_PASS blocks="<<elapsed.size()<<" p50_us="<<elapsed[149]
             <<" p95_us="<<elapsed[284]<<" max_us="<<elapsed.back()<<" stop=both\n";
    std::string x(480,'x'),y(480,'y');
    waitFor([&]{tick(true);return aSend.fixtureReady()&&bSend.fixtureReady();});
    for(int i=0;i<50;++i){
        tick(true);
        x[0]=y[0]=static_cast<char>(i);
        aSend.fixtureSend(x);bSend.fixtureSend(y);
        waitFor([&]{return aReceive.measurements().accepted>unsigned(i)&&bReceive.measurements().accepted>unsigned(i);});
        require(aReceive.fixtureReceive()==y&&bReceive.fixtureReceive()==x);
    }
    tick(false);
    require(!aSend.fixtureReady()&&!bSend.fixtureReady());
    std::cout<<"MIC_PAIR_PASS A_to_B=50 B_to_A=50 paused=1 synthetic=1\n";
    send(p.ca,a);send(p.cb,b);match(p.ca,b);match(p.cb,a);
    CameraCapture missing;
    missing.fixtureNoCamera();
    std::optional<std::string> marker;
    waitFor([&]{marker=missing.pop();return marker.has_value();});
    require(*marker=="3TV:no-camera");
    send(p.ca,*marker);send(p.cb,b);match(p.ca,b);match(p.cb,*marker);
    send(p.ca,a);send(p.cb,*marker);match(p.cb,a);match(p.ca,*marker);
    missing.stop();
    std::cout<<"ONE_CAMERA_PASS receive_only=A,B\n";
    std::cout<<"MEDIA_PAIR_PASS jpeg=320x180 mic_pcm=480 duplex=1 fallback_gate=1\n";
}
struct ChatFixtureState {
    ChatBridge left,right;
    std::atomic<uint64_t> leftEpoch=0,rightEpoch=0;
    std::atomic<unsigned> accepted=0,rejected=0;
};
// Test executable only. A WPF fixture can exercise its real controls against
// actual DTLS/SCTP without approving or capturing anybody's desktop.
void stdioFixture(){
    auto f=std::make_shared<ChatFixtureState>();
    auto outputMutex=std::make_shared<std::mutex>();
    auto emit=[outputMutex](Json value){std::lock_guard lock(*outputMutex);std::cout<<value.dump()<<std::endl;};
    Pair p;rtc::Configuration config;config.disableAutoNegotiation=true;config.disableFingerprintVerification=false;config.maxMessageSize=16384;
    p.a=std::make_shared<rtc::PeerConnection>(config);p.b=std::make_shared<rtc::PeerConnection>(config);
    rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{4};
    p.ca=p.a->createDataChannel("3tview.chat.v1",init);p.cb=p.b->createDataChannel("3tview.chat.v1",init);
    auto receive=[f,emit](bool left,rtc::string bytes){
        auto& bridge=left?f->left:f->right;auto epoch=left?f->leftEpoch.load():f->rightEpoch.load();
        if(!bridge.receive(epoch,bytes,microseconds())){emit({{"type","rejected"},{"side",left?"left":"right"}});return;}
        if(auto message=bridge.incoming(epoch))emit({{"type","received"},{"side",left?"left":"right"},{"text",message->at("text")}});
    };
    p.ca->onMessage(nullptr,[receive](rtc::string s){receive(true,std::move(s));});
    p.cb->onMessage(nullptr,[receive](rtc::string s){receive(false,std::move(s));});
    p.a->setLocalDescription(rtc::Description::Type::Offer);waitFor([&]{return p.a->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    p.b->setRemoteDescription(*p.a->localDescription());p.b->setLocalDescription(rtc::Description::Type::Answer);
    waitFor([&]{return p.b->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});p.a->setRemoteDescription(*p.b->localDescription());
    waitFor([&]{return p.ca->isOpen()&&p.cb->isOpen();});
    require(p.a->remoteFingerprint().value==p.a->remoteDescription()->fingerprint()->value);
    require(p.b->remoteFingerprint().value==p.b->remoteDescription()->fingerprint()->value);
    f->leftEpoch=f->left.open("ui-chat-fixture","fixture-consent-not-desktop-authorization");
    f->rightEpoch=f->right.open("ui-chat-fixture","fixture-consent-not-desktop-authorization");
    emit({{"type","ready"}});
    std::string line;
    while(std::getline(std::cin,line)){
        if(line.size()>8192)throw std::runtime_error("Fixture input limit");
        auto command=Json::parse(line);
        if(command.value("type",std::string{})=="disconnect"){
            f->left.close();f->right.close();p.ca->close();p.cb->close();emit({{"type","closed"}});continue;
        }
        bool left=command.at("side")=="left";auto& bridge=left?f->left:f->right;
        auto epoch=left?f->leftEpoch.load():f->rightEpoch.load();
        if(!bridge.submit(epoch,command.at("text").get<std::string>(),microseconds())){emit({{"type","rejected"},{"side",left?"left":"right"}});continue;}
        auto packet=bridge.outgoing(epoch);require(bool(packet));
        (left?p.ca:p.cb)->send(packet->dump());emit({{"type","sent"},{"side",left?"left":"right"},{"text",packet->at("text")}});
    }
}
void cycle(){
    // Actual local ICE/DTLS/SCTP, no STUN, remote desktop, approval click, or input.
    // SDP is exchanged in memory, so this is NOT production signaling acceptance.
    auto fixture=std::make_shared<ChatFixtureState>();
    auto& left=fixture->left;auto& right=fixture->right;
    auto& leftEpoch=fixture->leftEpoch;auto& rightEpoch=fixture->rightEpoch;
    auto& accepted=fixture->accepted;auto& rejected=fixture->rejected;
    Pair p;rtc::Configuration config;config.disableAutoNegotiation=true;config.disableFingerprintVerification=false;config.maxMessageSize=16384;
    p.a=std::make_shared<rtc::PeerConnection>(config);p.b=std::make_shared<rtc::PeerConnection>(config);
    rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{4};
    p.ca=p.a->createDataChannel("3tview.chat.v1",init);p.cb=p.b->createDataChannel("3tview.chat.v1",init);
    p.ca->onMessage(nullptr,[fixture](rtc::string s){if(fixture->left.receive(fixture->leftEpoch,s,microseconds()))++fixture->accepted;else ++fixture->rejected;});
    // Exercise the production Viewer handshake without opening a sound device.
    bool audioAllowed=false;
    SystemAudio viewerAudio(*p.b,false,[&]{return audioAllowed;});
    rtc::DataChannelInit audioInit;audioInit.negotiated=true;audioInit.id=uint16_t{10};audioInit.reliability.maxRetransmits=0;
    auto source=p.a->createDataChannel("3tviewer.system-audio.v1",audioInit);
    p.cb->onMessage(nullptr,[fixture](rtc::string s){if(fixture->right.receive(fixture->rightEpoch,s,microseconds()))++fixture->accepted;else ++fixture->rejected;});
    p.a->setLocalDescription(rtc::Description::Type::Offer);waitFor([&]{return p.a->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    p.b->setRemoteDescription(*p.a->localDescription());p.b->setLocalDescription(rtc::Description::Type::Answer);
    waitFor([&]{return p.b->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});p.a->setRemoteDescription(*p.b->localDescription());
    waitFor([&]{return p.ca->isOpen()&&p.cb->isOpen();});
    require(p.a->remoteFingerprint().value==p.a->remoteDescription()->fingerprint()->value);
    require(p.b->remoteFingerprint().value==p.b->remoteDescription()->fingerprint()->value);
    require(!p.ca->reliability().unordered&&!p.ca->reliability().maxRetransmits&&!p.ca->reliability().maxPacketLifeTime);
    waitFor([&]{return source->isOpen();});
    const auto until=microseconds()+15000000;
    viewerAudio.tick(microseconds(),until);
    source->send(std::string("offer"));
    require(!source->receive());
    audioAllowed=true;
    waitFor([&]{
        viewerAudio.tick(microseconds(),until);
        source->send(std::string("offer"));
        auto message=source->receive();
        return message && std::get<std::string>(*message)=="listen";
    });
    // Even an open encrypted channel cannot supply application permission.
    p.ca->send(std::string("{\"v\":1,\"type\":\"chat\"}"));waitFor([&]{return rejected.load()==1;});
    leftEpoch=left.open("fixture-session","fixture-authorized-nonce");rightEpoch=right.open("fixture-session","fixture-authorized-nonce");
    const std::string vietnamese="Xin ch\xC3\xA0o Vi\xE1\xBB\x87t Nam";
    require(left.submit(leftEpoch,vietnamese,microseconds()));auto message=left.outgoing(leftEpoch);require(bool(message));
    auto wire=message->dump();p.ca->send(wire);waitFor([&]{return accepted.load()==1;});
    auto received=right.incoming(rightEpoch);require(received&&received->at("text")==vietnamese);
    // Delivery ticks come from a protocol ACK that only the receiver can send
    // after the message entered its bounded queue.
    auto ack=right.acknowledgement(rightEpoch);require(bool(ack));
    p.cb->send(ack->dump());waitFor([&]{return accepted.load()==2;});
    auto delivered=left.incoming(leftEpoch);require(delivered&&delivered->at("type")=="chat-delivered"&&delivered->at("sequence")==1);
    Json forged=*ack;forged["sequence"]=2;p.cb->send(forged.dump());waitFor([&]{return rejected.load()==2;}); // future sequence ACK refused
    require(right.submit(rightEpoch,"reply",microseconds()));p.cb->send(right.outgoing(rightEpoch)->dump());waitFor([&]{return accepted.load()==3;});
    require(left.incoming(leftEpoch)->at("text")=="reply");
    p.ca->send(wire);waitFor([&]{return rejected.load()==3;}); // replay through real SCTP
    right.close();p.ca->send(wire);waitFor([&]{return rejected.load()==4;});require(!right.incoming(rightEpoch));
    p.ca->resetCallbacks();p.cb->resetCallbacks();p.ca->close();p.cb->close();
    waitFor([&]{return !p.ca->isOpen()&&!p.cb->isOpen();});
}
std::string utf8Path(const std::filesystem::path& path){
    const auto wide=path.wstring();
    const int size=WideCharToMultiByte(CP_UTF8,0,wide.data(),static_cast<int>(wide.size()),nullptr,0,nullptr,nullptr);
    std::string text(static_cast<size_t>(size),'\0');
    WideCharToMultiByte(CP_UTF8,0,wide.data(),static_cast<int>(wide.size()),text.data(),size,nullptr,nullptr);
    return text;
}
Json lastEvent(const std::vector<Json>& events,const char* type,const char* direction){
    Json found;for(const auto& event:events)if(event.value("type","")==type && (!direction || event.value("direction","")==direction))found=event;return found;
}
void fileCycle(size_t forwardBytes=300000,size_t backwardBytes=90000,double* transferSeconds=nullptr,size_t mtu=1400){
    // The production FileBridge over real local ICE/DTLS/SCTP file channel
    // (id 6), both directions, 48 KiB binary frames and SHA-256 verification.
    auto root=std::filesystem::temp_directory_path()/("3tview-file-sctp-"+std::to_string(GetTickCount64()));
    std::filesystem::create_directories(root);
    auto write=[&](const std::filesystem::path& path,size_t size,uint32_t seed){
        std::ofstream file(path,std::ios::binary);uint32_t value=seed;
        for(size_t i=0;i<size;++i){value=value*1664525u+1013904223u;file.put(static_cast<char>(value>>24));}
    };
    auto read=[&](const std::filesystem::path& path){std::ifstream file(path,std::ios::binary);return std::string(std::istreambuf_iterator<char>(file),{});};
    auto forward=root/"forward.bin",backward=root/"backward.bin";
    write(forward,forwardBytes,7);write(backward,backwardBytes,11);
    auto inbox=root/"inbox",outbox=root/"outbox";
    std::filesystem::create_directories(inbox);std::filesystem::create_directories(outbox);
    Pair p;rtc::Configuration config;config.disableAutoNegotiation=true;config.maxMessageSize=65536;
    if(mtu)config.mtu=mtu; // production uses DataMtu
    p.a=std::make_shared<rtc::PeerConnection>(config);p.b=std::make_shared<rtc::PeerConnection>(config);
    rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{6};
    p.ca=p.a->createDataChannel("3tview.file.v1",init);p.cb=p.b->createDataChannel("3tview.file.v1",init);
    FileBridge left,right;
    auto receiveBinary=[](FileBridge& bridge,rtc::binary data){std::vector<uint8_t> frame(data.size());for(size_t i=0;i<data.size();++i)frame[i]=static_cast<uint8_t>(data[i]);bridge.receiveBinary(std::move(frame));};
    p.ca->onMessage([&left,receiveBinary](rtc::binary data){receiveBinary(left,std::move(data));},[&left](rtc::string text){left.receiveText(std::move(text));});
    p.cb->onMessage([&right,receiveBinary](rtc::binary data){receiveBinary(right,std::move(data));},[&right](rtc::string text){right.receiveText(std::move(text));});
    p.a->setLocalDescription(rtc::Description::Type::Offer);waitFor([&]{return p.a->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    p.b->setRemoteDescription(*p.a->localDescription());p.b->setLocalDescription(rtc::Description::Type::Answer);
    waitFor([&]{return p.b->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});p.a->setRemoteDescription(*p.b->localDescription());
    waitFor([&]{return p.ca->isOpen()&&p.cb->isOpen();});
    std::vector<Json> events;std::mutex eventMutex;
    auto publish=[&](Json value){std::lock_guard lock(eventMutex);events.push_back(std::move(value));};
    const auto leftEpoch=left.open("sctp-file-session","sctp-file-nonce-0123456789ABCDEF01234567",0,publish,false);
    const auto rightEpoch=right.open("sctp-file-session","sctp-file-nonce-0123456789ABCDEF01234567",0,publish,false);
    auto sendText=[](std::shared_ptr<rtc::DataChannel>& channel,const std::string& text){try{channel->send(text);return true;}catch(const std::exception&){return false;}};
    auto sendBinary=[](std::shared_ptr<rtc::DataChannel>& channel,const std::vector<uint8_t>& data){try{rtc::binary payload(data.size());for(size_t i=0;i<data.size();++i)payload[i]=static_cast<std::byte>(data[i]);channel->send(std::move(payload));return true;}catch(const std::exception&){return false;}};
    auto buffered=[](std::shared_ptr<rtc::DataChannel>& channel){return channel->isOpen()?channel->bufferedAmount():size_t{0};};
    auto open=[](std::shared_ptr<rtc::DataChannel>& channel){return channel->isOpen();};
    left.attach([&](const std::string& text){return sendText(p.ca,text);},[&](const std::vector<uint8_t>& data){return sendBinary(p.ca,data);},[&]{return buffered(p.ca);},[&]{return open(p.ca);});
    right.attach([&](const std::string& text){return sendText(p.cb,text);},[&](const std::vector<uint8_t>& data){return sendBinary(p.cb,data);},[&]{return buffered(p.cb);},[&]{return open(p.cb);});
    auto pump=[&]{const auto now=microseconds();left.pump(now);right.pump(now);};
    auto find=[&](const char* type,const char* direction=nullptr){std::lock_guard lock(eventMutex);return lastEvent(events,type,direction);};
    waitFor([&]{pump();return find("file-state").value("ready",false);});
    require(left.command({{"fileEpoch",leftEpoch},{"action","offer"},{"path",utf8Path(forward)}}));
    Json offer;waitFor([&]{pump();offer=find("file-offer","in");return !offer.is_null();});
    require(right.command({{"fileEpoch",rightEpoch},{"action","accept"},{"transferId",offer.value("transferId","")},{"directory",utf8Path(inbox)},{"overwrite",false}}));
    const auto transferStarted=std::chrono::steady_clock::now();
    waitFor([&]{pump();return !find("file-complete","in").is_null()&&!find("file-complete","out").is_null();});
    if(transferSeconds)*transferSeconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-transferStarted).count();
    require(find("file-complete","in").value("sha256","").size()==64);
    require(read(inbox/forward.filename())==read(forward));
    for(auto& entry:std::filesystem::directory_iterator(inbox))require(entry.path().extension()!=".part");
    {std::lock_guard lock(eventMutex);events.clear();}
    require(right.command({{"fileEpoch",rightEpoch},{"action","offer"},{"path",utf8Path(backward)}}));
    Json reverse;waitFor([&]{pump();reverse=find("file-offer","in");return !reverse.is_null();});
    require(left.command({{"fileEpoch",leftEpoch},{"action","accept"},{"transferId",reverse.value("transferId","")},{"directory",utf8Path(outbox)},{"overwrite",false}}));
    waitFor([&]{pump();return !find("file-complete","in").is_null()&&!find("file-complete","out").is_null();});
    require(read(outbox/backward.filename())==read(backward));
    left.close();right.close();
    std::filesystem::remove_all(root);
}
// Real SCTP delivery of the negotiated cursor channel, including the largest
// frame the production message limit allows.
void cursorCycle(){
    Pair p;rtc::Configuration config;config.disableAutoNegotiation=true;
    config.maxMessageSize=CursorWireLimit;
    p.a=std::make_shared<rtc::PeerConnection>(config);p.b=std::make_shared<rtc::PeerConnection>(config);
    rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{8};
    p.ca=p.a->createDataChannel("3tview.cursor.v1",init);p.cb=p.b->createDataChannel("3tview.cursor.v1",init);
    std::mutex mutex;RemoteCursorFrame received;std::atomic<int> applied=0;
    p.cb->onMessage([&](rtc::binary data){
        std::vector<uint8_t> wire(data.size());
        for(size_t i=0;i<data.size();++i)wire[i]=static_cast<uint8_t>(data[i]);
        RemoteCursorFrame frame;
        if(!decodeCursorFrame(wire.data(),wire.size(),frame))return;
        std::lock_guard lock(mutex);received=frame;++applied;
    },nullptr);
    auto sendWire=[&](const std::vector<uint8_t>& wire){
        rtc::binary payload(wire.size());
        for(size_t i=0;i<wire.size();++i)payload[i]=static_cast<std::byte>(wire[i]);
        p.ca->send(std::move(payload));
    };
    p.a->setLocalDescription(rtc::Description::Type::Offer);waitFor([&]{return p.a->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    p.b->setRemoteDescription(*p.a->localDescription());p.b->setLocalDescription(rtc::Description::Type::Answer);
    waitFor([&]{return p.b->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});p.a->setRemoteDescription(*p.b->localDescription());
    waitFor([&]{return p.ca->isOpen()&&p.cb->isOpen();});
    // Respect BOTH contracts: per-axis dimensions and total wire bytes. A
    // 256x256 BGRA bitmap plus header exceeds the production 200000-byte cap.
    constexpr size_t height=(CursorWireLimit-CursorWireHeader)/(CursorMaxDimension*4);
    static_assert(height>0&&height<=CursorMaxDimension);
    RemoteCursorFrame frame;frame.visible=true;frame.width=static_cast<uint16_t>(CursorMaxDimension);frame.height=static_cast<uint16_t>(height);
    frame.hotspotX=100;frame.hotspotY=static_cast<int16_t>(height-1);frame.pixels.assign(CursorMaxDimension*height*4,0);
    for(size_t i=0;i<frame.pixels.size();++i)frame.pixels[i]=static_cast<uint8_t>(i*7+13);
    frame.hash=cursorFrameHash(frame);
    require(encodeCursorFrame(frame).size()<=CursorWireLimit);
    sendWire(encodeCursorFrame(frame));
    waitFor([&]{return applied.load()>=1;});
    {std::lock_guard lock(mutex);require(received.visible && received.width==CursorMaxDimension && received.height==height &&
        received.hotspotX==frame.hotspotX && received.hotspotY==frame.hotspotY && received.pixels==frame.pixels && received.hash==frame.hash);}
    sendWire(encodeCursorFrame(RemoteCursorFrame{}));
    waitFor([&]{return applied.load()>=2;});
    {std::lock_guard lock(mutex);require(!received.visible && received.pixels.empty());}
    p.ca->close();p.cb->close();waitFor([&]{return !p.ca->isOpen()&&!p.cb->isOpen();});
}
// Bare data channel throughput with no FileBridge above it. Measures the
// SCTP/DTLS ceiling and separates stack limits from bridge/harness cadence.
void rawCycle(size_t bytes,size_t messageBytes,bool paced,size_t gateBytes=512*1024,size_t mtu=0){
    Pair p;rtc::Configuration config;config.disableAutoNegotiation=true;config.maxMessageSize=std::max<size_t>(65536,messageBytes);
    if(mtu)config.mtu=mtu;
    p.a=std::make_shared<rtc::PeerConnection>(config);p.b=std::make_shared<rtc::PeerConnection>(config);
    rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{6};
    p.ca=p.a->createDataChannel("3tview.file.v1",init);p.cb=p.b->createDataChannel("3tview.file.v1",init);
    std::atomic<size_t> received=0;
    p.cb->onMessage([&received](rtc::binary data){received+=data.size();},[](rtc::string){});
    p.a->setLocalDescription(rtc::Description::Type::Offer);waitFor([&]{return p.a->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
    p.b->setRemoteDescription(*p.a->localDescription());p.b->setLocalDescription(rtc::Description::Type::Answer);
    waitFor([&]{return p.b->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});p.a->setRemoteDescription(*p.b->localDescription());
    waitFor([&]{return p.ca->isOpen()&&p.cb->isOpen();});
    const rtc::binary payload(messageBytes);
    const size_t frames=(bytes+messageBytes-1)/messageBytes;
    size_t sent=0;const auto started=std::chrono::steady_clock::now();const auto cpu0=cpuSeconds();
    while(sent<frames){
        size_t burst=0;
        while(sent<frames && burst<16 && p.ca->bufferedAmount()<gateBytes){p.ca->send(payload);++sent;++burst;}
        if(paced)std::this_thread::sleep_for(std::chrono::milliseconds(10));
        else if(burst==0)std::this_thread::sleep_for(std::chrono::milliseconds(1));
    }
    const auto until=std::chrono::steady_clock::now()+std::chrono::seconds(120);
    while(received.load()<sent*messageBytes){if(std::chrono::steady_clock::now()>=until)throw std::runtime_error("Raw SCTP bench timeout");std::this_thread::sleep_for(std::chrono::milliseconds(1));}
    const auto seconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-started).count();
    const auto cpu=cpuSeconds()-cpu0;PROCESS_MEMORY_COUNTERS memory{};GetProcessMemoryInfo(GetCurrentProcess(),&memory,sizeof(memory));
    std::cout<<std::fixed<<"RAW_SCTP_BENCH bytes="<<sent*messageBytes<<" frame_bytes="<<messageBytes<<" gate_bytes="<<gateBytes<<" mtu="<<mtu<<" paced="<<(paced?1:0)
        <<" seconds="<<std::setprecision(3)<<seconds<<" throughput_mib_s="<<std::setprecision(1)<<(static_cast<double>(sent*messageBytes)/1048576.0/seconds)
        <<" cpu_seconds="<<std::setprecision(3)<<cpu<<" cpu_percent_one_core="<<std::setprecision(1)<<(cpu/seconds*100)
        <<" peak_working_set_mib="<<std::setprecision(1)<<(static_cast<double>(memory.PeakWorkingSetSize)/1048576.0)<<"\n";
}
}
double cpuSeconds(){
    FILETIME created{},exited{},kernel{},user{};
    if(!GetProcessTimes(GetCurrentProcess(),&created,&exited,&kernel,&user))return 0;
    auto ticks=[](const FILETIME& value){return (static_cast<uint64_t>(value.dwHighDateTime)<<32)|value.dwLowDateTime;};
    return (static_cast<double>(ticks(kernel))+static_cast<double>(ticks(user)))/1e7;
}
int main(int argc,char** argv){int result=0;try{rtc::InitLogger(rtc::LogLevel::Error);
    playoutQueueCheck();
    roomMediaCheck();
    if((argc==3 || argc==4) && std::string_view(argv[1])=="--bench"){
        const size_t mib=std::stoull(argv[2]);const size_t mtu=argc==4?std::stoull(argv[3]):1400;
        const auto cpu0=cpuSeconds();const auto started=std::chrono::steady_clock::now();
        double transferSeconds=0;fileCycle(mib*1024*1024,90000,&transferSeconds,mtu);
        const auto seconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-started).count();
        const auto cpu=cpuSeconds()-cpu0;PROCESS_MEMORY_COUNTERS memory{};GetProcessMemoryInfo(GetCurrentProcess(),&memory,sizeof(memory));
        std::cout<<std::fixed<<"FILE_SCTP_BENCH bytes="<<mib*1024*1024<<" mtu="<<mtu<<" seconds="<<std::setprecision(3)<<seconds
            <<" transfer_seconds="<<std::setprecision(3)<<transferSeconds<<" transfer_mib_s="<<std::setprecision(1)<<(static_cast<double>(mib)/transferSeconds)
            <<" throughput_mib_s="<<std::setprecision(1)<<(static_cast<double>(mib)/seconds)
            <<" cpu_seconds="<<std::setprecision(3)<<cpu<<" cpu_percent_one_core="<<std::setprecision(1)<<(cpu/seconds*100)
            <<" peak_working_set_mib="<<std::setprecision(1)<<(static_cast<double>(memory.PeakWorkingSetSize)/1048576.0)<<"\n";
    }
    else if(argc>=3 && argc<=6 && std::string_view(argv[1])=="--raw-bench"){
        const size_t mib=std::stoull(argv[2]);
        const size_t message=argc>=4?std::stoull(argv[3])*1024:48*1024;
        const size_t gate=argc>=5?std::stoull(argv[4])*1024:512*1024;
        const size_t mtu=argc>=6?std::stoull(argv[5]):0;
        rawCycle(mib*1024*1024,message,false,gate,mtu);rawCycle(mib*1024*1024,message,true,gate,mtu);
    }
    else if(argc==2 && std::string_view(argv[1])=="--media-pair")mediaPairCheck();
    else if(argc==2 && std::string_view(argv[1])=="--audio-check")audioCheck();
    else if(argc==2 && std::string_view(argv[1])=="--stdio-fixture")stdioFixture();
    else{require(argc==1);for(int i=0;i<3;i++)cycle();fileCycle();cursorCycle();std::cout<<"CHAT_FILE_LOCAL_ICE_DTLS_SCTP_PASS cycles=3 unicode_bidirectional=1 replay_rejected=1 permission_gate=1 delivery_ack=1 forged_ack_rejected=1 file_bidirectional=1 sha256_verified=1 cursor_shape_sctp=1\n";}}
    catch(const std::exception& e){std::cerr<<e.what()<<'\n';result=1;}rtc::Cleanup().wait();return result;}
