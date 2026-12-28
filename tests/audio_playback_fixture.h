// Optional Windows test. Loopback peers, generated PCM, silent WASAPI render only.
struct AudioPair {
    Pair p;
    std::shared_ptr<rtc::DataChannel> sender;
    std::unique_ptr<SystemAudio> viewer;
    std::atomic<bool> allowed{true};
    int64_t until=0;
    unsigned sent=0;
    int64_t start=0,prepareUs=0;
    AudioPair(){
        rtc::Configuration cfg;cfg.disableAutoNegotiation=true;
        p.a=std::make_shared<rtc::PeerConnection>(cfg);
        p.b=std::make_shared<rtc::PeerConnection>(cfg);
        rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{10};init.reliability.maxRetransmits=0;
        sender=p.a->createDataChannel("3tviewer.system-audio.v1",init);
        viewer=std::make_unique<SystemAudio>(*p.b,false,[this]{return allowed.load();});
        p.a->setLocalDescription(rtc::Description::Type::Offer);
        waitFor([&]{return p.a->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
        p.b->setRemoteDescription(*p.a->localDescription());
        p.b->setLocalDescription(rtc::Description::Type::Answer);
        waitFor([&]{return p.b->gatheringState()==rtc::PeerConnection::GatheringState::Complete;});
        p.a->setRemoteDescription(*p.b->localDescription());
        waitFor([&]{return sender->isOpen();});
        const auto preparing=microseconds();
        until=preparing+90000000;
        waitFor([&]{
            tick(); sender->send(std::string("offer"));
            auto m=sender->receive();return m && std::get<rtc::string>(*m)=="listen";
        });
        prepareUs=microseconds()-preparing;
        require(viewer->started());
    }
    ~AudioPair(){viewer.reset();}
    void tick(){viewer->tick(microseconds(),until);}
    void send(){
        rtc::binary pcm(480);
        pcm.front()=std::byte{0x55};pcm.back()=std::byte{0xaa};
        if(!start)start=microseconds();
        sender->send(std::move(pcm));++sent;
    }
    bool report(unsigned slot){
        const auto& s=viewer->measurements();
        std::cout<<"AUDIO slot="<<slot<<" sent="<<sent<<" received="<<s.accepted.load()
                 <<" played="<<s.played.load()<<" discarded="<<s.discarded.load()
                 <<" zero_padding="<<s.empty.load()<<" device_attempts="<<s.attempts.load()
                 <<" prepare_us="<<prepareUs<<" first_us="<<(s.firstUs?s.firstUs.load()-start:-1)<<" max_write_gap_us="<<s.maxGap.load()
                 <<" invalid="<<s.invalid.load()<<std::endl;
        return s.accepted==sent && s.played*100>=sent*98 && !s.invalid && s.played+s.discarded==sent;
    }
};
void audioCheck(){
    using clock=std::chrono::steady_clock;
    bool ok=true;
    for(unsigned count:{1u,4u}){
        std::vector<std::unique_ptr<AudioPair>> streams;
        for(unsigned i=0;i<count;++i)streams.push_back(std::make_unique<AudioPair>());
        auto begin=clock::now();
        for(unsigned i=0;i<1100;++i){
            std::this_thread::sleep_until(begin+std::chrono::milliseconds(i*10));
            for(unsigned j=0;j<count;++j){
                auto& s=*streams[j];s.tick();
                if(i<1000 && !(j==0 && i>=500 && i<550))s.send();
            }
            if(i==499 || i==549)std::cout<<"POINT n="<<count<<" block="<<i
              <<" played="<<streams[0]->viewer->measurements().played.load()<<std::endl;
        }
        for(unsigned i=0;i<count;++i)ok=streams[i]->report(i)&&ok;
    }
    require(ok);
    AudioPair pair;
    const auto& stats=pair.viewer->measurements();
    auto run=[&](bool enabled){
        for(int i=0;i<40;++i){
            pair.viewer->tick(microseconds(),pair.until,enabled);
            pair.send();
            std::this_thread::sleep_for(std::chrono::milliseconds(10));
        }
    };
    run(true);
    require(stats.played>0);
    run(false);
    auto muted=stats.played.load(),accepted=stats.accepted.load();
    run(false);
    require(stats.played==muted && stats.accepted==accepted);
    run(true);
    require(stats.played>muted && stats.attempts>=2 && !stats.invalid);
    std::cout<<"AUDIO mute/resume OK"<<std::endl;
    AudioPair paused;
    const auto& counts=paused.viewer->measurements();
    for(int i=0;i<15;++i){
        paused.tick();paused.send();std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    require(counts.played>0);
    std::this_thread::sleep_for(std::chrono::milliseconds(650));
    require(!paused.viewer->started());
    const auto before=counts.played.load();
    const auto resumed=microseconds();
    for(int i=0;i<40 && counts.played==before;++i){
        paused.tick();paused.send();std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    require(counts.played>before && counts.attempts==2 && !counts.invalid);
    std::cout<<"AUDIO tick_resume_us="<<counts.lastUs.load()-resumed<<std::endl;
    paused.allowed=false;
    paused.tick();
    require(!paused.viewer->started());
}
