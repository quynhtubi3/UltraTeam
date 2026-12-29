// Optional Windows test. Loopback peers, generated PCM, silent WASAPI render only.
struct AudioPair {
    Pair p;
    std::shared_ptr<rtc::DataChannel> sender;
    std::unique_ptr<SystemAudio> viewer;
    std::atomic<bool> allowed{true};
    int64_t until=0;
    unsigned sent=0;
    int64_t start=0,prepareUs=0,lastSend=0,maxSendGap=0;
    explicit AudioPair(bool dropFirstListen=false){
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
            auto m=sender->receive();
            if(!m || std::get<rtc::string>(*m)!="listen")return false;
            if(dropFirstListen){dropFirstListen=false;return false;}
            return true;
        });
        prepareUs=microseconds()-preparing;
        require(viewer->started());
    }
    ~AudioPair(){viewer.reset();}
    void tick(){viewer->tick(microseconds(),until);}
    void send(){
        rtc::binary pcm(480);
        pcm.front()=std::byte{0x55};pcm.back()=std::byte{0xaa};
        const auto now=microseconds();
        std::memcpy(pcm.data()+8,&now,sizeof(now));
        if(!start)start=now;
        if(lastSend)maxSendGap=std::max(maxSendGap,now-lastSend);
        lastSend=now;
        sender->send(std::move(pcm));++sent;
    }
    bool report(unsigned slot){
        const auto& s=viewer->measurements();
        std::cout<<"AUDIO slot="<<slot<<" sent="<<sent<<" received="<<s.accepted.load()
                 <<" played="<<s.played.load()<<" discarded="<<s.discarded.load()
                 <<" zero_padding="<<s.empty.load()<<" device_attempts="<<s.attempts.load()
                 <<" burst_drops="<<s.burstDrops.load()<<" expired="<<s.expired.load()
                 <<" send_gap_us="<<maxSendGap<<" arrival_gap_us="<<s.maxArrivalGap.load()<<" poll_gap_us="<<s.maxPollGap.load()
                 <<" prepare_us="<<prepareUs<<" first_us="<<(s.firstUs?s.firstUs.load()-start:-1)<<" max_write_gap_us="<<s.maxGap.load()
                 <<" submit_p50_ms="<<s.percentile(50)<<" submit_p95_ms="<<s.percentile(95)
                 <<" invalid="<<s.invalid.load()<<std::endl;
        return s.accepted==sent && s.played*100>=sent*98 && !s.invalid && s.played+s.discarded==sent &&
               s.discarded==s.expired+s.burstDrops;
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
    for(int round=0;round<5;++round){
        const auto old=stats.attempts.load();
        pair.viewer->tick(microseconds(),pair.until,false);
        pair.tick();
        waitFor([&]{pair.tick();return pair.viewer->started() && stats.attempts>old;});
        const auto count=stats.played.load();
        for(int i=0;i<6;++i){pair.tick();std::this_thread::sleep_for(std::chrono::milliseconds(10));}
        require(stats.played==count);
        run(true);
        require(stats.played>count && stats.invalid==0);
    }
    std::cout<<"AUDIO rapid_toggle=5 stale_played=0"<<std::endl;
    AudioPair paused;
    const auto& counts=paused.viewer->measurements();
    for(int i=0;i<15;++i){
        paused.tick();paused.send();std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    require(counts.played>0);
    std::this_thread::sleep_for(std::chrono::milliseconds(650));
    require(!paused.viewer->started());
    const auto before=counts.played.load();
    const auto acceptedBefore=counts.accepted.load();
    paused.send();std::this_thread::sleep_for(std::chrono::milliseconds(50));
    require(counts.accepted==acceptedBefore);
    const auto resumed=microseconds();
    for(int i=0;i<40 && counts.played==before;++i){
        paused.tick();paused.send();std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    require(counts.played>before && counts.attempts==2 && !counts.invalid);
    std::cout<<"AUDIO tick_resume_us="<<counts.lastUs.load()-resumed<<std::endl;
    paused.allowed=false;
    paused.tick();
    require(!paused.viewer->started());
    AudioPair jitter(true);
    const auto& measured=jitter.viewer->measurements();
    nova::MediaWait wait;
    // Simulate 20/40/60 ms bursts, missing blocks and a 160 ms outage.
    // The peers stay connected and the local lease stays valid throughout.
    unsigned skipped=0;
    for(unsigned i=0;i<80;++i){
        jitter.tick();
        const unsigned n=2+2*(i%3);
        if(i==40){
            wait.pause(std::chrono::milliseconds(160));
            jitter.tick();
        }
        for(unsigned j=0;j<n;++j){
            if(j==1 && i%7==0){++skipped;continue;}
            jitter.send();
        }
        wait.pause(std::chrono::milliseconds(n*10));
    }
    wait.pause(std::chrono::milliseconds(160));jitter.tick();
    require(jitter.report(5)&&measured.attempts==1);
    const auto acceptedAfter=measured.accepted.load();
    jitter.until=microseconds();jitter.tick();
    require(!jitter.viewer->started());
    for(int i=0;i<5;++i)jitter.send();
    wait.pause(std::chrono::milliseconds(60));
    require(measured.accepted==acceptedAfter);
    std::cout<<"AUDIO lost_listen_recovery_us="<<jitter.prepareUs<<" omitted="<<skipped
             <<" gap_ms=160 expired_blocked=5"<<std::endl;
}
