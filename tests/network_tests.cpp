#include "network/transport.h"
#include "network/media.h"
#include "network/recovery.h"
#include "network/session.h"
#include "network/display_selection.h"
#include "network/background_video.h"
#include "network/impairment.h"
#include "network/ice.h"
#include "network/relay_silence.h"
#include "network/input.h"
#include "network/failure_code.h"
#include "network/video_startup.h"
#include "network/bitrate_policy.h"
#include "network/chat.h"
#include "network/desktop_pipe.h"
#include "network/peer_name.h"
#include "network/desktop_recovery.h"
// Owner-verified real named-pipe fixture only. No peer, approval, capture or
// RemoteInput.apply/SendInput. A message-only HWND accepts focus-loss notices.
int focusPipeFixture(const std::string& name,DWORD owner){
    using namespace nova::net;std::atomic_bool stop=false;
    HWND window=CreateWindowW(L"STATIC",L"3TView IPC fixture",0,0,0,1,1,HWND_MESSAGE,nullptr,GetModuleHandleW(nullptr),nullptr);
    if(!window)throw std::runtime_error("Cannot create IPC fixture window");
    try{
        DesktopPipe pipe(std::wstring(name.begin(),name.end()),owner,stop);pipe.initialize();pipe.start(window);
        pipe.publish({{"type","ready"},{"authorized",viewerControlEnabled.load()}});
        auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(15);
        while(!stop){if(std::chrono::steady_clock::now()>=deadline)throw std::runtime_error("IPC fixture deadline");std::this_thread::sleep_for(std::chrono::milliseconds(2));}
        pipe.flush();
        if(auto reason=pipe.failureReason())throw std::runtime_error("FOCUS_PIPE_FIXTURE_FAILED code="+std::to_string(reason));
    }catch(...){DestroyWindow(window);throw;}
    DestroyWindow(window);return 0;
}
int main(int argc,char** argv){try{
    if(argc==4 && std::string_view(argv[1])=="--focus-pipe-fixture")return focusPipeFixture(argv[2],static_cast<DWORD>(std::stoul(argv[3])));
    if(argc!=1)throw std::runtime_error("Unknown contract fixture command");
    using namespace nova::net;int checks=0;auto require=[&](bool value){++checks;if(!value)throw std::runtime_error("Network contract failed");};
    {
        // Policy only: no desktop switch, capture, approval or injected input.
        for(auto hr:{DXGI_ERROR_ACCESS_LOST,E_ACCESSDENIED,DXGI_ERROR_SESSION_DISCONNECTED}){
            for(auto operation:{"AcquireNextFrame","DuplicateOutput","GetFrameMoveRects","GetFrameDirtyRects"}){
                nova::Error error(hr,operation);
                require(retryDesktopCaptureError(error,true,true,false,100,99));
                require(!retryDesktopCaptureError(error,false,true,false,100,99));
                require(!retryDesktopCaptureError(error,true,false,false,100,99));
                require(!retryDesktopCaptureError(error,true,true,true,100,99));
                require(!retryDesktopCaptureError(error,true,true,false,100,100));
            }
        }
        require(!retryDesktopCaptureError(nova::Error(E_ACCESSDENIED,"TLS authentication"),true,true,false,100,99));
        require(!retryDesktopCaptureError(nova::Error(E_FAIL,"AcquireNextFrame"),true,true,false,100,99));
        require(!retryDesktopCaptureError(nova::Error(DXGI_ERROR_DEVICE_REMOVED,"AcquireNextFrame"),true,true,false,100,99));
    }
    {
        Json grant={{"sessionId","fixture-session"},{"nonce","fixture-nonce"}};
        Json name={{"type","peer-name"},{"version",1},{"sessionId","fixture-session"},{"nonce","fixture-nonce"},{"name","DESKTOP-FIXTURE"}};
        require(receivePeerComputerName(name,grant)=="DESKTOP-FIXTURE");
        name["nonce"]="old";require(!receivePeerComputerName(name,grant));name["nonce"]="fixture-nonce";
        name["sessionId"]="other";require(!receivePeerComputerName(name,grant));name["sessionId"]="fixture-session";
        name["name"]="PC\nBAD";require(!receivePeerComputerName(name,grant));
        name["name"]=std::string(256,'A');require(!receivePeerComputerName(name,grant));
        name["name"]=123;require(!receivePeerComputerName(name,grant));
        require(!validPeerComputerName(std::string("\xff",1)));
        require(!validPeerComputerName("PC\xe2\x80\xae"));
    }
    {
        ChatBridge a,b;
        require(!a.submit(1,"not approved",1));
        auto first=a.open("session","nonce"),other=b.open("session","nonce");
        require(!a.submit(first+1,"stale",1));require(a.submit(first,"Xin chao \xE1\xBA\xA1",1));
        auto sent=a.outgoing(first);require(sent.has_value());auto wire=sent->dump();
        require(b.receive(other,wire,1));require(!b.receive(other,wire,2)); // replay
        auto text=b.incoming(other);require(text && !text->at("local").get<bool>());
        require(!b.receive(other,std::string(8193,'x'),3));require(!b.receive(other,"{malformed",3));
        (*sent)["sequence"]=uint64_t{2};(*sent)["nonce"]="stale";require(!b.receive(other,sent->dump(),3));
        require(!ChatBridge::validText(std::string(2049,'x')));require(!ChatBridge::validText(std::string(1,'\xFF')));
        require(!ChatBridge::validText(std::string("nul\0text",8)));
        require(a.submit(first,"queued before disconnect",10));a.close();require(!a.outgoing(first));require(!a.submit(first,"closed",100));
        auto fresh=a.open("session","fresh-nonce");require(fresh!=first);require(!a.submit(first,"old epoch",100));require(!a.outgoing(fresh));
        for(int i=0;i<5;i++)require(a.submit(fresh,"rate",100));require(!a.submit(fresh,"too fast",100));
        for(int i=5;i<16;i++)require(a.submit(fresh,"bounded",int64_t(i)*1000001));
        require(!a.submit(fresh,"overflow",20000000)); // 16 * at most 2 KiB
        b.close();require(!b.incoming(other));require(!b.receive(other,wire,20000000));
        ChatBridge sender,receiver;auto se=sender.open("bounded","nonce"),re=receiver.open("bounded","nonce");
        for(int i=0;i<17;i++){auto now=int64_t(i+1)*1000001;require(sender.submit(se,"bounded receive",now));auto packet=sender.outgoing(se,now);require(bool(packet));require(receiver.receive(re,packet->dump(),now)==(i<16));}
        ChatBridge room,member;
        auto roomEpoch=room.open("outgoing","old"),memberEpoch=member.open("outgoing","old");
        require(room.submit(roomEpoch,"group",1,true,"PC-B"));
        auto copy=room.outgoing(roomEpoch,1);
        require(copy && member.receive(memberEpoch,copy->dump(),1));
        auto arrival=member.incoming(memberEpoch,1);
        require(arrival && arrival->at("roomSender")=="PC-B");
        auto reversed=member.open("reversed","fresh");
        require(!member.receive(reversed,copy->dump(),2));
        require(!room.submit(roomEpoch,"oversized name",2,true,std::string(129,'x')));
        ChatBridge continuous;
        const auto deadline=microseconds()+60000000;
        const auto current=continuous.open("continuous","nonce",deadline);
        require(continuous.submit(current,"still queued",deadline-1));
        continuous.renew(current+1,deadline,deadline+60000000);
        require(!continuous.outgoing(current,deadline));
        continuous.renew(current,deadline,deadline+60000000);
        require(bool(continuous.outgoing(current,deadline)));
        continuous.renew(current,deadline,deadline+120000000);
        require(!continuous.submit(current,"stale extension",deadline+60000000));
        ChatBridge expiring,expiringReceiver;auto ee=expiring.open("expires","nonce",100),er=expiringReceiver.open("expires","nonce",100);
        require(expiring.submit(ee,"before expiry",98));auto beforeExpiry=expiring.outgoing(ee,98);require(bool(beforeExpiry));
        require(expiringReceiver.receive(er,beforeExpiry->dump(),99));
        require(!expiringReceiver.incoming(er,100)); // Queued text cannot be delivered at the authorization boundary.
        require(expiring.submit(ee,"queued just before expiry",99));require(!expiring.outgoing(ee,100));
        require(!expiring.submit(ee,"after expiry",100));require(!expiringReceiver.receive(er,beforeExpiry->dump(),100));
    }
    require(clampFeedbackBitrate(16000000,16000000)==16000000);
    require(clampFeedbackBitrate(UINT32_MAX,8000000)==8000000);
    require(clampFeedbackBitrate(1,100000)==100000);
    ReceiverBitrate quality(nova::profileSpec(nova::Profile::HighQuality).bitrate);require(quality.target()==16000000);
    require(quality.sample(1000,0,1)==12000000); // One actual queue overflow reduces target.
    uint64_t packets=1000;
    for(int i=0;i<60;++i){packets+=1000;auto target=quality.sample(packets,0,1);require(target<=16000000 && target>=250000);}
    require(quality.target()==16000000); // Same historic overflow must not stick at low quality.
    ReceiverBitrate sparse(8000000),busy(8000000),independent(8000000);
    require(sparse.sample(9,1,0)==8000000);
    require(sparse.sample(9,1,0)==8000000); // idle interrupts the evidence
    require(sparse.sample(18,2,0)==8000000);
    require(sparse.sample(27,3,0)==6000000);
    require(busy.sample(1000,0,0,1)==8000000);
    require(busy.sample(2000,0,0,2)==6000000);
    require(busy.sample(3000,0,0,2)==6000000);
    require(busy.sample(4000,0,0,2)==6000000);
    require(busy.sample(5000,0,0,2)>6000000);
    require(busy.sample(10,0,0,0)>6000000);
    require(independent.sample(1000,0,0)==8000000);
    ReceiverBitrate loss(8000000);require(loss.sample(95,5,0)==6000000);
    require(loss.sample(195,5,0)==6000000 && loss.sample(295,5,0)==6000000 && loss.sample(395,5,0)>6000000);
    auto stable=loss.target();for(int i=0;i<10;++i)require(loss.sample(395,5,0)==stable); // Idle is not healthy traffic evidence.
    require(loss.sample(495,0,0)==stable); // Late repair can decrease the cumulative lost counter.
    require(loss.sample(1,0,0)==stable); // Counter reset does not cause an unsigned loss spike.
    for(unsigned percent:{0u,1u,2u,3u,5u}) {
        ReceiverBitrate interval(8000000);auto target=interval.sample(10000-percent*100,percent*100,0);
        require(target==(percent>2?6000000u:8000000u));
        uint64_t received=10000-percent*100;
        for(unsigned i=0;i<90;++i){received+=1000;target=interval.sample(received,percent*100,0);require(target>=250000 && target<=8000000);}
        require(target==8000000); // Historic loss is not a permanent quality cap.
    }
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("Session password cooldown"))))=="pin-cooldown");
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("Expired session password"))))=="pin-expired");
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("Incorrect session password"))))=="pin-incorrect");
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("Session password rejected"))))=="pair-rejected");
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("WebRTC connection timeout"))))=="ice-timeout");
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("Video startup timeout"))))=="video-startup-timeout");
    require(!videoStartupExpired(100,15000099,0));require(videoStartupExpired(100,15000100,0));
    require(!videoStartupExpired(100,15000100,1));require(!videoStartupExpired(0,15000100,0));require(!videoStartupExpired(100,99,0));
    // Occlusion is not a presentation and does not consume a stall retry.
    VideoRecoveryWatchdog hidden,visible;
    for(auto* watch:{&hidden,&visible}){
        watch->presented(10,100);
        watch->source(11,200);
    }
    hidden.occluded(300);
    hidden.occluded(20000); // continuous decode cannot postpone the next probe
    require(!hidden.probeDue(50299));require(hidden.probeDue(50300));
    require(!hidden.probeDue(50301));require(hidden.probeDue(100300));
    require(visible.expired(6000000));require(!hidden.expired(6000000));
    require(!hidden.needsRefresh(6000000));
    require(hidden.restored(7000000));require(!hidden.restored(7400000));
    require(!hidden.needsRefresh(7499999));require(hidden.needsRefresh(7500000));
    hidden.source(11,8500000);
    require(!hidden.expired(12000000));require(hidden.expired(12000001));
    hidden.occluded(13000000);hidden.presented(12,13100000);
    require(!hidden.hidden() && !hidden.probeDue(14000000));
    require(!hidden.expired(20000000) && !hidden.needsRefresh(20000000));
    VideoRecoveryWatchdog initialHidden;
    initialHidden.source(20,1);initialHidden.occluded(10);
    require(initialHidden.restored(20000000));
    require(!initialHidden.expired(30000000)); // no first presentation yet
    initialHidden.presented(20,30000001);
    require(!initialHidden.needsRefresh(40000000));
    require(!skipHiddenPresentation(0,false,true));
    require(!skipHiddenPresentation(1,true,false));
    require(skipHiddenPresentation(1,false,false));
    require(skipHiddenPresentation(1,true,true));
    require(skipHiddenPresentation(1,false,true));
    PresentationRetries stalls,other;
    require(!stalls.take(6000000,0));
    require(stalls.take(6000000,1000000));
    require(!stalls.take(12000000,1000000)); // only reconnected, no presentation
    require(stalls.take(14000000,8000000));
    require(!stalls.take(65999999,50000000)); // rolling minute
    require(other.take(65999999,50000000)); // independent session
    require(stalls.take(66000000,50000000));
    require(!stalls.take(74000000,50000000));
    require(stalls.take(74000000,68000000));
    require(!stalls.take(150000000,68000000)); // elapsed time alone is insufficient
    require(stalls.take(150000000,144000000));
    RenewedVideoRetry retryVideo;
    require(!retryVideo.take(0,true,0,false));require(!retryVideo.take(1,false,0,false));require(!retryVideo.take(1,true,1,false));
    require(!retryVideo.take(0,false,0,true) && !retryVideo.take(0,true,1,true));
    require(retryVideo.take(0,true,0,true) && !retryVideo.take(0,true,0,true));
    RenewedVideoRetry otherPeer;
    require(otherPeer.take(0,true,0,true));
    require(retryVideo.take(1,true,0,false));require(!retryVideo.take(1,true,0,false));require(retryVideo.take(2,true,0,false));
    // Late diagnostic metadata before any decoded frame must not shorten startup to 5 s.
    VideoRecoveryWatchdog recovery;
    recovery.source(10,100);
    require(!recovery.expired(5600100));require(!videoStartupExpired(100,5600100,0));
    require(videoStartupExpired(100,15000100,0));
    // Real-time clock replay:30 minutes of unchanged desktop is legal. The
    // first new source frame must get its own recovery window, not instant exit.
    constexpr int64_t idle=1800000000;
    recovery.presented(10,200);
    require(!recovery.expired(idle));
    recovery.source(10,idle); // delayed/duplicate metadata for the shown frame
    require(!recovery.expired(idle+1));
    require(!recovery.needsRefresh(idle+500000));
    recovery.source(11,idle+1);
    require(!recovery.needsRefresh(idle+500000));
    require(recovery.needsRefresh(idle+500001));
    require(!recovery.expired(idle+1));
    recovery.source(11,idle+4000000); // duplicate cannot refresh the deadline
    require(!recovery.expired(idle+5000001));
    require(recovery.expired(idle+5000002));
    // A frame already queued at the deadline is presented before this check.
    recovery.presented(11,idle+5000002);
    require(!recovery.needsRefresh(idle+5600002));
    require(!recovery.expired(idle+5000003));
    recovery.source(9,idle+7000000); // late older metadata cannot create a debt
    require(!recovery.expired(idle+9000000));
    {
        // A delayed decoder emits A while consuming B. Only B still needs
        // presentation. A replay used to dislodge B must not start another wait.
        DecodeTimeline timeline;
        VideoRecoveryWatchdog watch;
        AccessUnit a,b;
        a.timestamp=0xffffff00u;a.receivedUs=100;
        b.timestamp=2700;b.receivedUs=30100;
        watch.source(a.timestamp,100);
        timeline.submit(a,250);
        require(timeline.waitForInput(260));
        watch.source(b.timestamp,30100);
        timeline.submit(b,30500);
        auto out=b;
        const auto first=timeline.output(out,int64_t(a.timestamp)*10000000/90000,31000);
        require(first.queueUs==150 && first.decoderResidenceUs==30750);
        require(out.timestamp==a.timestamp && out.receivedUs==100);
        watch.presented(out.timestamp,32000);
        require(!timeline.needsRefresh(180999) && timeline.needsRefresh(181000));
        require(watch.awaitingPresentation());
        watch.source(5400,190000,true);
        require(watch.awaitingPresentation());
        const auto second=timeline.output(out,std::nullopt,191000);
        require(second.queueUs==400 && second.decoderResidenceUs==160500);
        require(out.timestamp==2700 && out.receivedUs==30100 && !timeline.needsRefresh(500000));
        watch.presented(out.timestamp,192000);
        watch.source(5400,193000,true);
        require(!watch.awaitingPresentation() && !watch.needsRefresh(900000) && !watch.expired(9000000));
        timeline.submit(a,198000);timeline.submit(b,199000);
        const auto latest=timeline.output(out,int64_t(b.timestamp)*10000000/90000,200000);
        require(latest.queueUs==168900 && latest.decoderResidenceUs==1000);
        require(out.timestamp==2700 && !timeline.needsRefresh(900000));
        for(unsigned i=0;i<5;i++){
            timeline.submit(b,210000+i);
            require(timeline.waitForInput(210000+i)==(i<4));
        }
        timeline.reset();
        require(!timeline.needsRefresh(900000));
    }
    // Sparse metadata, silence, duplicates and stale presentations must not
    // postpone recovery forever if an announced new frame never appears.
    recovery.source(12,idle+10000000);
    recovery.source(13,idle+11500000);
    recovery.source(14,idle+13000000);
    recovery.presented(10,idle+14000000);
    require(!recovery.expired(idle+15000000));
    require(recovery.expired(idle+15000001));
    recovery.presented(14,idle+15000002);
    require(!recovery.expired(idle+30000000));
    // RTP timestamp wrap and a backward clock sample preserve the bound.
    VideoRecoveryWatchdog wrapRecovery;
    wrapRecovery.presented(0xffffff00u,100);wrapRecovery.source(0x10u,200);
    require(!wrapRecovery.expired(199));require(!wrapRecovery.expired(5000200));
    require(wrapRecovery.expired(5000201));wrapRecovery.presented(0x10u,5000202);
    wrapRecovery.source(0xffffff10u,5000203);require(!wrapRecovery.expired(10000000));
    {
        auto error=std::make_exception_ptr(nova::Error(E_FAIL,"SECRET token/SDP/path"));
        auto event=desktopFailureEvent(error,"host-initialize");
        require(event.at("stage")=="host-initialize" && event.at("hresult")==static_cast<uint32_t>(E_FAIL));
        require(event.dump().find("SECRET")==std::string::npos);
        require(!desktopFailureEvent(error,"SECRET").contains("stage"));
        require(!desktopFailureEvent(std::make_exception_ptr(std::runtime_error("SECRET")),"session").contains("hresult"));
        lastFailureStage="session";try{diagnoseStage("host-initialize",[&]{throw nova::Error(E_FAIL,"SECRET");});}catch(const nova::Error&){}
        require(std::string_view(lastFailureStage)=="host-initialize");lastFailureStage="session";
        require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("No compatible H264 encoder"))))=="encoder-unavailable");
    }
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("DTLS peer fingerprint mismatch"))))=="peer-identity-rejected");
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(std::runtime_error("token=PRIVATE; SDP=PRIVATE"))))=="session-failed");
    require(std::string_view(desktopFailureCode(std::make_exception_ptr(42)))=="session-failed");
    ui.pendingSession=std::string(32,'A');ui.decisionSent=false;
    require(!ui.decide(std::string(32,'B'),true));require(ui.decide(std::string(32,'A'),false));require(!ui.decide(std::string(32,'A'),true));
    auto decision=ui.decisions.pop();require(decision && !decision->approve && decision->permission=="view-only");ui.pendingSession.clear();ui.decisionSent=false;
    ui.pendingSession=std::string(32,'C');require(!ui.decide(std::string(32,'C'),true,"everything"));require(ui.decide(std::string(32,'C'),true,"view-control"));
    auto control=ui.decisions.pop();require(control && control->approve && control->permission=="view-control");ui.pendingSession.clear();ui.decisionSent=false;
    // Remote input is parsed strictly and only maps inside the letterboxed viewport.
    auto move=parseInput(Json{{"t","mouse"},{"a","move"},{"x",0.5},{"y",1.0}});require(move && move->kind==InputEvent::Kind::Mouse && move->action=="move");
    auto down=parseInput(Json{{"t","mouse"},{"a","down"},{"b",0},{"x",0.25},{"y",0.75}});require(down && down->button==0);
    auto wheel=parseInput(Json{{"t","mouse"},{"a","wheel"},{"d",-120},{"x",0.1},{"y",0.1}});require(wheel && wheel->delta==-120);
    auto key=parseInput(Json{{"t","key"},{"vk",65},{"down",true}});require(key && key->vk==65);
    auto release=parseInput(Json{{"t","release"}});require(release && release->kind==InputEvent::Kind::Release);
    require(!parseInput(Json{{"t","mouse"},{"a","move"},{"x",1.2},{"y",0.5}}));
    require(!parseInput(Json{{"t","mouse"},{"a","down"},{"b",7},{"x",0.2},{"y",0.5}}));
    require(!parseInput(Json{{"t","mouse"},{"a","wheel"},{"d",0},{"x",0.2},{"y",0.5}}));
    require(!parseInput(Json{{"t","key"},{"vk",0},{"down",true}}));
    require(!parseInput(Json{{"t","key"},{"vk",65},{"down","yes"}}));
    require(!parseInput(Json{{"t","script"},{"command","calc"}}));
    double nx=0,ny=0;require(viewerPointToNormalized(500,500,1920,1080,1000,1000,nx,ny) && std::abs(nx-0.5)<0.01 && std::abs(ny-0.5)<0.01);
    require(!viewerPointToNormalized(500,100,1920,1080,1000,1000,nx,ny));
    require(!viewerMouseMessage(WM_PAINT) && !viewerMouseMessage(WM_SIZE) && !viewerMouseMessage(WM_DESTROY));
    // Returning zero for WM_NCHITTEST is HTNOWHERE: the embedded video then
    // stops receiving clicks as soon as control permission is enabled.
    require(!viewerMouseMessage(WM_NCHITTEST) && !viewerMouseMessage(WM_SETCURSOR));
    ViewerPointer pointer;
    require(!pointer.translate(WM_PAINT,0,0,0,1920,1080,1000,1000));
    require(!pointer.translate(WM_LBUTTONDOWN,500,100,0,1920,1080,1000,1000) && !pointer.held());
    auto press=pointer.translate(WM_LBUTTONDOWN,500,500,0,1920,1080,1000,1000);
    require(press && press->at("a")=="down" && pointer.held());
    auto lift=pointer.translate(WM_LBUTTONUP,500,1200,0,1920,1080,1000,1000);
    require(lift && lift->at("a")=="up" && lift->at("y").get<double>()<=1 && !pointer.held());
    // A taskbar click inside the lower edge of the actual image remains valid.
    auto view=nova::fitRect(1920,1080,1000,1000);
    press=pointer.translate(WM_LBUTTONDOWN,500,view.bottom-2,0,1920,1080,1000,1000);
    lift=pointer.translate(WM_LBUTTONUP,500,view.bottom-2,0,1920,1080,1000,1000);
    require(press && lift && lift->at("y").get<double>()>0.98 && !pointer.held());
    pointer.translate(WM_RBUTTONDOWN,500,500,0,1920,1080,1000,1000);
    pointer.translate(WM_MBUTTONDOWN,500,500,0,1920,1080,1000,1000);
    pointer.translate(WM_RBUTTONUP,500,500,0,1920,1080,1000,1000);require(pointer.held());
    pointer.reset();require(!pointer.held());
    auto center=remotePixel(RECT{0,0,1920,1080},0.5,0.5);require(center.x==960 && center.y==540);
    auto offscreen=remotePixel(RECT{-1920,0,0,1080},0.0,0.0);require(offscreen.x==-1920 && offscreen.y==0);
    InputGate gate(2);require(gate.allow() && gate.allow() && !gate.allow());
    // Input remains inert until the host grants control: no injection, only drops.
    remoteInput.disable();auto droppedBefore=remoteInput.dropped.load();auto appliedBefore=remoteInput.applied.load();
    require(!remoteInput.apply(Json{{"t","mouse"},{"a","move"},{"x",0.5},{"y",0.5}}));
    require(!remoteInput.apply(Json{{"t","key"},{"vk",65},{"down",true}}));
    require(!remoteInput.apply(Json{{"t","script"},{"command","calc"}}));
    require(remoteInput.dropped.load()==droppedBefore+3 && remoteInput.applied.load()==appliedBefore);
    require(configuredIceServers(Json::object()).empty());
    Json turn={{"url","turn:relay.example.invalid:3478?transport=udp"},{"username","fixture-user"},{"password","fixture-password"}};
    auto ice=configuredIceServers(Json{{"iceServers",Json::array({"stun:relay.example.invalid:3478",turn})},{"relayOnly",true}});
    require(ice.size()==2 && ice[0].type==rtc::IceServer::Type::Stun && ice[1].type==rtc::IceServer::Type::Turn);
    require(ice[1].port==3478 && ice[1].username=="fixture-user" && ice[1].password=="fixture-password");
    auto rejectsIce=[&](const Json& input){bool rejected=false;try{(void)configuredIceServers(input);}catch(const std::exception& e){rejected=true;require(std::string(e.what()).find("fixture-password")==std::string::npos);}require(rejected);};
    auto streamRelay=[&](const char* url){
        auto relay=turn;relay["url"]=url;
        return configuredIceServers(Json{{"iceServers",Json::array({relay})},{"relayOnly",true}},false).at(0);
    };
    {
        require(canProbeRelay(true,true,false,30));
        require(!canProbeRelay(false,true,false,30));
        require(!canProbeRelay(true,false,false,30));
        require(!canProbeRelay(true,true,true,30));
        require(!canProbeRelay(true,true,false,NAN));
        require(!canProbeRelay(true,true,false,-1));
        RelaySilence silence;
        // An 8-reply history is scoped to one peer and cannot shorten
        // detection on sparse, slow, delayed or locally stalled samples.
        for(int scenario=0;scenario<10;++scenario){
            RelaySilence detector;
            int64_t time=1;
            for(int i=0;i<=8;++i){
                require(!detector.missed(time,i,true,i,true));
                if(i<8 && !(scenario==1 && i==0))
                    detector.pong(time-(scenario==2?1:0),time+(scenario==3?150001:60000));
                time+=1000000;
            }
            if(scenario==4)detector=RelaySilence{};
            for(int i=1;i<=3;++i){
                if(scenario==5 && i==1)time+=300000;
                const bool alarm=detector.missed(time,8+(scenario==6 && i==3),
                    !(scenario==7 && i==3),8+(scenario==8 && i==3),!(scenario==9 && i==3));
                require(alarm==(scenario==0 && i==3));
                time+=1000000;
            }
        }
        // Qualify the two-second path independently for each peer. Traffic at
        // the deadline wins, and a stalled sender cannot infer a remote loss.
        for(int scenario=0;scenario<10;++scenario){
            RelaySilence stable;
            int64_t t=1;
            for(unsigned i=0;i<=10;++i){
                require(!stable.missed(t,i,true,scenario==8?std::min(i,8u):i,true));
                if(i<10)stable.pong(t-(scenario==1 && i==0),t+(scenario==2?150001:50000));
                t+=1000000;
            }
            auto feedback=scenario==8?8u:10u;
            if(!scenario)require(stable.evidence().required==2 && stable.evidence().consecutiveReplies==10);
            require(!stable.missed(t,10,true,feedback,true));
            t+=scenario==3?1250001:scenario==9?999999:1000000;
            require(stable.missed(t,10+(scenario==4),scenario!=5,
                                  feedback+(scenario==6),scenario!=7)==(scenario==0));
            if(!scenario)require(stable.evidence().silentUs==2000000);
            if(scenario==5)require(stable.evidence().required==8 && stable.evidence().silentUs==0);
        }
        int64_t tick=0;
        // Idle video with live replies, a gap in local scheduling and a blocked ping.
        for(size_t i=1;i<=50;++i)require(!silence.missed(tick+=1000000,i,true));
        for(int i=0;i<7;++i)require(!silence.missed(tick+=1000000,50,true));
        require(!silence.missed(tick+=4000000,50,true));
        for(int i=0;i<7;++i)require(!silence.missed(tick+=1000000,50,true));
        require(!silence.missed(tick+=1000000,50,false));
        for(int i=0;i<8;++i)require(!silence.missed(tick+=1000000,50,true));
        require(silence.missed(tick+=1000000,50,true));
        require(!silence.missed(tick+=1000000,51,true));
        // A stalled application reply must not reset healthy video.
        for(unsigned i=1;i<=24;++i)require(!silence.missed(tick+=1000000,51,true,i));
        for(int i=0;i<7;++i)require(!silence.missed(tick+=1000000,51,true,24));
        require(silence.missed(tick+=1000000,51,true,24));
        // A new low-latency path with two consecutive good intervals is
        // intermediate. Silence alone never earns the four-second deadline.
        for(unsigned good=0;good<=3;++good){
            RelaySilence monitor;
            const unsigned seconds=good==3?4:good==2?6:8;
            for(unsigned i=0;i<=good;++i)require(!monitor.missed(tick+=1000000,i,true,i,true));
            for(unsigned i=1;i<seconds;++i)require(!monitor.missed(tick+=1000000,good,true,good,true));
            require(monitor.missed(tick+=1000000,good,true,good,true));
        }
        for(unsigned scenario=0;scenario<8;++scenario){
            RelaySilence monitor;
            for(unsigned i=1;i<=3;++i)require(!monitor.missed(tick+=1000000,i,true,i,true));
            for(int i=0;i<5;++i)require(!monitor.missed(tick+=1000000,3,true,3,true));
            // Never suspend on new data, a local stall, an unsent probe,
            // degraded latency, counters resetting or an early timer.
            tick+=scenario==0?2000001:scenario==1?999999:1000000;
            require(!monitor.missed(tick,scenario==2?4:scenario==3?1:3,scenario!=4,
                                    scenario==5?4:scenario==6?1:3,scenario!=7));
        }
        {
            RelaySilence sparse;
            for(unsigned i=1;i<=5;++i){
                require(!sparse.missed(tick+=1000000,i,true,i,true));
                require(!sparse.missed(tick+=1000000,i,true,i,true));
            }
            for(int i=2;i<8;++i)require(!sparse.missed(tick+=1000000,5,true,5,true));
            require(sparse.missed(tick+=1000000,5,true,5,true));
        }
        for(int scenario=0;scenario<6;++scenario){
            RelaySilence monitor;
            for(unsigned i=1;i<=5;++i)require(!monitor.missed(tick+=1000000,i,true,i,true));
            for(int i=1;i<=3;++i)require(!monitor.missed(tick+=1000000,5,true,5,true));
            require(monitor.missed(tick+=(scenario==5?3000000:1000000),scenario==1?6:5,
                                   scenario!=2,scenario==3?6:5,scenario!=4)==(scenario==0));
        }
    }
#ifdef NOVA_TURN_TLS_PILOT
    {
        require(relayPilot(Json::object())==RelayPilot::Off);
        require(relayPilot(Json{{"url","wss://127.0.0.1:443/ws"},{"turnTlsPilot","fallback"}})==RelayPilot::Fallback);
        for(auto url:{"wss://localhost:443@other.invalid","wss://other.invalid:443/ws","wss://localhost:0/"}) {
            bool denied=false;
            try { (void)relayPilot(Json{{"url",url},{"turnTlsPilot","tls-only"}}); }
            catch(const std::exception&) {denied=true;}
            require(denied);
        }
        require(relayPilot(Json{{"url","wss://3tview.ezsoft.vn/ws"}})==RelayPilot::Adaptive);
        for(auto url:{"wss://3tview.ezsoft.vn.invalid/ws","wss://other.invalid/ws","ws://3tview.ezsoft.vn/ws"})
            require(relayPilot(Json{{"url",url}})==RelayPilot::Off);
        Json first=turn,second=turn;
        first["url"]="turns:turn.cloudflare.com:5349?transport=tcp";
        second["url"]="turns:turn.cloudflare.com:443?transport=tcp";
        second["username"]="second";
        Json grant={{"turnTlsServers",Json::array({first,second})}};
        rtc::Configuration routes;
        routes.iceServers=ice;
        routes.iceServers.push_back(ice.back());
        auto automatic=routes;
        pilotIce(automatic,RelayPilot::Adaptive,Json::object(),false);
        require(automatic.iceServers.size()==3 && automatic.iceServers.back().relayType==rtc::IceServer::RelayType::TurnUdp);
        pilotIce(automatic,RelayPilot::Adaptive,grant,false);
        require(automatic.iceServers.back().hostname=="turn.cloudflare.com");
        for(const char* marker:{"nova-tls.invalid","resume-tls.invalid"}){
            bool rejected=false;
            try {configuredIceServers(Json{{"iceServers",Json::array({std::string("stun:")+marker})}});}
            catch(const std::runtime_error&){rejected=true;}
            require(rejected);
        }
        require(automatic.iceServers.size()==3 && automatic.iceServers[0].type==rtc::IceServer::Type::Stun &&
                automatic.iceServers[1].relayType==rtc::IceServer::RelayType::TurnUdp &&
                automatic.iceServers[2].port==443 && automatic.iceServers[2].relayType==rtc::IceServer::RelayType::TurnTls &&
                automatic.iceTransportPolicy==rtc::TransportPolicy::All);
        automatic.iceTransportPolicy=rtc::TransportPolicy::Relay;
        pilotIce(automatic,RelayPilot::Adaptive,grant,true,1);
        require(automatic.iceServers[2].port==5349 && automatic.iceTransportPolicy==rtc::TransportPolicy::Relay);
        pilotIce(routes,RelayPilot::Fallback,grant,false);
        require(routes.iceServers.back().relayType==rtc::IceServer::RelayType::TurnUdp);
        pilotIce(routes,RelayPilot::Fallback,grant,true);
        require(routes.iceServers.size()==3 && routes.iceServers.back().port==443 &&
            routes.iceServers.back().username=="second" && routes.iceServers[1].port==3478);
        // A blocked first UDP port must not monopolize the single UDP slot.
        auto alt=turn;
        alt["url"]="turn:relay.example.invalid:443?transport=udp";
        alt["username"]="alternate-udp";
        alt["password"]="alternate-secret";
        for(unsigned attempt=0;attempt<3;++attempt){
            auto choice=rtc::Configuration{};
            choice.iceServers=ice;
            choice.iceServers.push_back(configuredIceServers(Json{{"iceServers",Json::array({alt})}}).front());
            choice.iceTransportPolicy=rtc::TransportPolicy::Relay;
            pilotIce(choice,RelayPilot::Adaptive,grant,true,attempt);
            require(choice.iceTransportPolicy==rtc::TransportPolicy::Relay && choice.iceServers.size()==3);
            require(choice.iceServers[0].type==rtc::IceServer::Type::Stun);
            const auto& udp=choice.iceServers[1];
            require(udp.relayType==rtc::IceServer::RelayType::TurnUdp && udp.port==(attempt==1?443:3478));
            require(udp.username==(attempt==1?"alternate-udp":"fixture-user"));
            require(udp.password==(attempt==1?"alternate-secret":"fixture-password"));
            require(choice.iceServers[2].relayType==rtc::IceServer::RelayType::TurnTls &&
                    choice.iceServers[2].hostname=="resume-tls.invalid" &&
                    choice.iceServers[2].port==(attempt==1?5349:443));
        }
        pilotIce(routes,RelayPilot::TlsOnly,grant,false);
        require(routes.iceServers.size()==2 && routes.iceTransportPolicy==rtc::TransportPolicy::Relay);
        for(auto bad:{Json::object(),Json{{"turnTlsServers",Json::array({turn})}},
                    Json{{"turnTlsServers",Json::array({first,first})}}}) {
            bool rejected=false;
            try {pilotIce(routes,RelayPilot::TlsOnly,bad,false);} catch(const std::exception&){rejected=true;}
            require(rejected);
        }
    }
#endif
    auto secureRelay=streamRelay("turns:turn.cloudflare.com:443?transport=tcp");
    require(secureRelay.port==443 && secureRelay.relayType==rtc::IceServer::RelayType::TurnTls);
    require(streamRelay("turns:turn.cloudflare.com?transport=tcp").port==5349);
    require(streamRelay("turn:turn.cloudflare.com:3478?transport=tcp").relayType==rtc::IceServer::RelayType::TurnTcp);
    for(auto url:{"turns:turn.cloudflare.com:443?transport=udp","turn:turn.cloudflare.com:443?transport=tls",
                  "turn:turn.cloudflare.com:443?transport=TCP"}){
        bool rejected=false;try{(void)streamRelay(url);}catch(const std::exception&){rejected=true;}
        require(rejected);
    }
    rejectsIce(Json{{"relayOnly",true}});
    rejectsIce(Json{{"iceServers",Json::array({"turn:relay.example.invalid:3478"})}});
    rejectsIce(Json{{"iceServers",Json::array({"stun:one.example.invalid","stun:two.example.invalid"})}});
    for(auto url:{"turns:relay.example.invalid:5349","turns:relay.example.invalid:5349?transport=udp","turns:relay.example.invalid:5349?transport=tcp","turn:relay.example.invalid:3478?transport=tcp","turn:relay.example.invalid:65536","turn:relay.example.invalid:0","turn:relay.example.invalid:99999999999999999999999"}) {
        auto invalid=turn;invalid["url"]=url;rejectsIce(Json{{"iceServers",Json::array({invalid})}});
    }
    rejectsIce(Json{{"iceServers",Json::array({turn,turn,turn})}});
    rejectsIce(Json{{"iceServers",Json::object()}});
    rejectsIce(Json{{"iceServers",Json::array({12})}});
    rejectsIce(Json{{"iceServers",Json::array({"turn:fixture-user:fixture-password@relay.example.invalid:bad"})}});
    auto legacy=configuredIceServers(Json{{"iceServers",Json::array({"turn:fixture-user:fixture-password@relay.example.invalid:3478"})}});
    require(legacy.size()==1 && legacy[0].username=="fixture-user");
    AnnexB parser;BYTE elementary[]{0,0,0,1,0x67,0x42,0xc0,0x1f,0,0,1,0x68,0xaa,0,0,0,1,0x65,0xbb};
    auto frame=parser.normalize(elementary,true);require(frame.idr && parser.profile=="42c01f");
    BYTE idr[]{0,0,0,1,0x65,0xcc};auto repeated=parser.normalize(idr,true);require(repeated.idr && repeated.bytes.size()>sizeof(idr));
    AnnexB unsynchronized;bool missingParameters=false;try{unsynchronized.normalize(idr,true);}catch(const std::runtime_error&){missingParameters=true;}require(missingParameters && !unsynchronized.parametersReady());require(parser.parametersReady());
    BYTE avc[]{0,0,0,2,0x41,0xab};auto p=parser.normalize(avc,false);require(!p.idr && p.bytes.size()==6);
    bool malformed=false;try{BYTE bad[]{0,0,0,99,0x41};parser.normalize(bad,false);}catch(const std::runtime_error&){malformed=true;}require(malformed);
    {
        DecoderHealth health,other;
        require(!health.failed(1,true,false) && !health.failed(100000,true,false));
        require(health.failed(200000,true,false) && !other.triedCpu);
        require(health.failing(200001) && !health.failing(3200000));
        for(int i=0;i<12;++i){
            require(!health.failed(300000+i,true,true));
            require(!other.failed(300000+i,false,false));
        }
        DecoderHealth isolated;
        for(int i=1;i<8;++i)require(!isolated.failed(i*6000000LL,true,false));
        ReceiverBitrate local(8000000),burst(8000000);
        for(unsigned i=1;i<=150;++i){
            require(local.sample(100*i,0,3*i,0,true,true)==8000000);
            require(burst.sample(100*i,0,3*i)>=4000000);
        }
        require(local.sample(15100,10,451,0,true,true)==6000000);
        FrameQueue batch;
        for(unsigned i=0;i<8;++i){
            auto item=i?p:frame;item.receivedUs=10000+i*2000;item.timestamp=i;
            batch.push(std::move(item));
        }
        require(batch.maxDepth==8 && !batch.overflows && !batch.pli);
        bool more=false;
        for(unsigned i=0;i<8;++i){
            auto next=batch.pop(40000,&more);
            require(next && next->timestamp==i && more==(i<7));
        }
        for(unsigned i=0;i<4;++i){
            auto item=i?p:frame;item.receivedUs=50000+i*33000;item.timestamp=i;
            batch.push(std::move(item));
        }
        require(batch.overflows==1 && !batch.pop() && batch.pli);
        // A burst followed by a stale drop must not leave a permanent eight-frame limit.
        for(unsigned i=0;i<8;++i){
            auto item=i?p:frame;item.receivedUs=200000+i*2000;item.timestamp=i;
            batch.push(std::move(item));
        }
        more=true;
        require(!batch.pop(360000,&more) && !more && batch.ageDrops==1);
        for(unsigned i=0;i<4;++i){
            auto item=i?p:frame;item.receivedUs=400000+i*33000;item.timestamp=i;
            batch.push(std::move(item));
        }
        require(batch.overflows==2 && !batch.pop() && batch.pli);
    }
    {
        // A busy viewer wakes after four 30 fps deltas, crossing RTP wrap.
        // Feed all four into decode, bypass only the two oldest blits.
        FrameQueue pending;
        auto key=frame;key.timestamp=0xffffe000u;key.receivedUs=1;
        pending.push(key);
        require(pending.pop(2).has_value());
        for(unsigned i=1;i<=4;++i){
            auto delta=p;delta.timestamp=key.timestamp+i*3000u;delta.receivedUs=i*33333;
            pending.push(delta);
        }
        require(pending.maxDepth==4 && !pending.overflows && !pending.pli);
        PresentationCatchUp catchUp;
        for(unsigned i=1;i<=4;++i){
            bool more=false;
            auto next=pending.pop(140000,&more);
            require(next && next->timestamp==key.timestamp+i*3000u && more==(i<4));
            require(catchUp.skip(*next,140000-next->receivedUs,pending.newerReady(next->timestamp,140000))==(i<=2));
        }
        require(!pending.pop() && !pending.dropped && !pending.takeKeyframeRequest(600000,false));
        require(!catchUp.skip(p,49999,true) && !catchUp.skip(key,90000,true));
        auto replay=p;replay.recoveryReplay=true;
        require(!catchUp.skip(replay,90000,true) && !catchUp.skip(p,90000,false));
        require(catchUp.skip(p,50000,true) && catchUp.skip(p,85000,true) && !catchUp.skip(p,100000,true));
        // The next frame may expire or disappear while the decoder is running.
        auto delta=p;delta.receivedUs=150000;delta.timestamp=200;
        pending.push(delta);
        require(!pending.newerReady(200,150001) && !pending.newerReady(201,150001));
        require(pending.newerReady(199,300000) && !pending.newerReady(199,300001));
        pending.invalidate();
        require(!pending.newerReady(199,150001));
        require(!pending.takeKeyframeRequest(100000,false) && pending.takeKeyframeRequest(100001,false));
        pending.invalidate();pending.push(delta);
        require(!pending.takeKeyframeRequest(100001,false) && !pending.takeKeyframeRequest(500000,false));
        require(pending.takeKeyframeRequest(500001,false));
        pending.push(key);pending.invalidate();pending.push(key);
        require(!pending.takeKeyframeRequest(600000,false));
        require(!pending.takeKeyframeRequest(100001,true) && pending.takeKeyframeRequest(500001,true));
        pending.invalidate(true);
        require(pending.takeKeyframeRequest(100001,false));
    }
    for(unsigned fault=0;fault<6;++fault){
        FrameQueue pending;
        pending.push(frame);require(pending.pop().has_value());
        for(unsigned i=1;i<=4;++i){
            auto delta=p;delta.receivedUs=i*33000;delta.timestamp=i*3000u;
            if(fault==0 && i==4)delta.receivedUs=153000; // span of exactly 120 ms
            if(fault==1 && i==2)delta.timestamp=3000;
            if(fault==2 && i==4)delta.timestamp=8000;
            if(fault==3 && i==3)delta.receivedUs=60000;
            pending.push(delta);
        }
        if(fault==4){
            require(!pending.pop(183001) && pending.ageDrops==1);
        }else{
            if(fault==5){
                auto extra=p;extra.receivedUs=165000;extra.timestamp=15000;
                pending.push(extra);
            }
            require(pending.overflows==1 && !pending.pop());
        }
        require(pending.takeKeyframeRequest(101000,false));
    }
    FrameQueue queue;queue.push(p);require(!queue.pop() && queue.dropped==1);
    queue.push(frame);require(queue.pop().has_value());
    queue.push(p);queue.push(p);queue.push(p);queue.push(p);require(queue.overflows==1 && !queue.pop());
    queue.push(frame);require(queue.pop()->idr);queue.invalidate();queue.push(p);require(!queue.pop());
    {
        FrameQueue backlog;
        auto push=[&](bool key,uint32_t stamp,int64_t at){
            auto item=key?frame:p;item.timestamp=stamp;item.receivedUs=at;backlog.push(std::move(item));
        };
        push(true,1,1);backlog.pli=false;
        require(backlog.pop(150001).has_value()); // exact deadline
        push(false,2,10);push(true,3,160000);push(false,4,170000);
        auto next=backlog.pop(180000);
        require(next && next->idr && next->timestamp==3 && !backlog.pli);
        require(backlog.pop(180000)->timestamp==4 && backlog.ageDrops==1 && backlog.idrRecoveries==1);
        push(false,0xfffffffeu,200000);push(false,0xffffffffu,210000);
        push(true,0,220000);push(false,1,230000);
        require(backlog.overflows==1 && backlog.idrRecoveries==2 && !backlog.pli);
        require(backlog.pop(240000)->timestamp==0 && backlog.pop(240000)->timestamp==1);
        push(false,2,240000);push(true,3,250000);push(false,4,400000);
        require(!backlog.pop(410000) && backlog.pli && backlog.idrRecoveries==2);
        push(false,5,420000);require(!backlog.pop(420001)); // no orphan P frames
        push(true,6,430000);push(true,6,590000);
        require(!backlog.pop(600000)); // duplicate IDR cannot restart
        push(true,7,610000);push(true,8,770000);push(true,9,780000);
        require(backlog.pop(790000)->timestamp==9 && !backlog.pop(790001));
        require(backlog.maxDepth==3);
    }
    // Exercise the real library's FU-A packetization/reassembly and the MTU contract.
    auto config=std::make_shared<rtc::RtpPacketizationConfig>(uint32_t{424242},"contract",uint8_t{96},uint32_t{90000});
    auto packetizer=std::make_shared<rtc::H264RtpPacketizer>(rtc::NalUnit::Separator::LongStartSequence,config,H264FragmentBytes);
    rtc::binary large(5000,rtc::byte{0x55});large[0]=large[1]=large[2]=rtc::byte{0};large[3]=rtc::byte{1};large[4]=rtc::byte{0x65};
    rtc::message_vector messages{rtc::make_message(rtc::binary(large),std::make_shared<rtc::FrameInfo>(uint32_t{90000}))};
    auto discard=[](rtc::message_ptr){};packetizer->outgoingChain(messages,discard);require(messages.size()>1);
    for(const auto& packet:messages)require(packet->size()+16+8+40<=MediaMtu);
    auto depacketizer=std::make_shared<rtc::H264RtpDepacketizer>(rtc::NalUnit::Separator::LongStartSequence);
    depacketizer->addToChain(std::make_shared<rtc::RtcpReceivingSession>());
    depacketizer->incomingChain(messages,discard);require(messages.size()==1 && *messages[0]==large && messages[0]->frameInfo->timestamp==90000);
    auto rtp=[](uint16_t seq,uint32_t stamp){auto p=rtc::make_message(sizeof(rtc::RtpHeader)+1);auto h=reinterpret_cast<rtc::RtpHeader*>(p->data());h->preparePacket();h->setSeqNumber(seq);h->setTimestamp(stamp);h->setSsrc(424242);h->setPayloadType(96);return p;};
    RtpRepair repair;rtc::message_vector feedback;auto receiveFeedback=[&](rtc::message_ptr p){feedback.push_back(p);};unsigned invalidated=0;auto invalidate=[&]{++invalidated;};
    rtc::RtcpNackResponder history(2);rtc::message_vector originals{rtp(10,1),rtp(11,1),rtp(12,1)};history.outgoing(originals,discard);
    rtc::message_vector first{originals[0]};repair.incoming(first,receiveFeedback,1000,invalidate);require(first.size()==1);
    rtc::message_vector gap{originals[2]};repair.incoming(gap,receiveFeedback,2000,invalidate);require(gap.empty() && feedback.size()==1);
    rtc::message_vector retransmissions;history.incoming(feedback,[&](rtc::message_ptr p){retransmissions.push_back(p);});require(retransmissions.size()==1);
    repair.incoming(retransmissions,receiveFeedback,3000,invalidate);require(retransmissions.size()==2 && repair.counters.repaired==1 && invalidated==0);
    // History capacity two: requesting evicted sequence ten must not retransmit it.
    auto nack=rtc::make_message(rtc::RtcpNack::Size(1),rtc::Message::Control);auto n=reinterpret_cast<rtc::RtcpNack*>(nack->data());n->preparePacket(424242,1);n->parts[0].setPid(10);n->parts[0].setBlp(0);
    rtc::message_vector evicted{nack};unsigned responses=0;history.incoming(evicted,[&](rtc::message_ptr){++responses;});require(responses==0);
    RtpRepair wrap;rtc::message_vector w{rtp(65534,2)};wrap.incoming(w,discard,1000,invalidate);w={rtp(0,2)};wrap.incoming(w,discard,2000,invalidate);require(w.empty());w={rtp(65535,2)};wrap.incoming(w,discard,3000,invalidate);require(w.size()==2);
    {
        RtpRepair burst;
        unsigned invalid=0;
        auto feed=[&](int64_t at,rtc::message_vector packets){
            burst.incoming(packets,discard,at,[&]{++invalid;});
            return packets.size();
        };
        require(feed(1,{rtp(65533,1)})==1);
        require(feed(1000,{rtp(65535,2),rtp(1,3),rtp(3,4)})==0);
        require(feed(99000,{rtp(65534,2)})==2 && !invalid);
        require(feed(101000,{rtp(4,5)})==3);
        require(invalid==2 && burst.counters.unrecoverable==2 && burst.counters.queued==0);
        require(burst.damaged(3) && burst.damaged(4) && !burst.damaged(5));
        require(feed(102000,{rtp(0,3),rtp(2,4)})==0 && burst.counters.late==2);
    }
    RtpRepair timeout;rtc::message_vector t{rtp(1,3)};timeout.incoming(t,discard,1000,invalidate);t={rtp(3,4)};timeout.incoming(t,discard,2000,invalidate);t={rtp(4,4)};timeout.incoming(t,discard,103000,invalidate);require(invalidated==1 && timeout.damaged(3) && timeout.damaged(4));
    SessionRun state;require(state.backoff(0)==250 && state.backoff(0)==500);state.terminate();bool denied=false;try{state.backoff(0);}catch(const std::exception&){denied=true;}require(denied);
    SessionRun limited;for(int i=0;i<6;++i)require(limited.backoff(0)<=4000);bool exhausted=false;try{limited.backoff(0);}catch(const std::exception&){exhausted=true;}require(exhausted);
    SessionRun listener;
    require(listener.canRetryRegistration(true) && !listener.canRetryRegistration(false));
    for(auto gap:{4000000,8000000,12000000})require(!listener.heartbeatExpired(gap,true));
    require(listener.heartbeatExpired(12000001,true) && listener.heartbeatExpired(3000001,false));
    listener.grant=Json::object();
    require(listener.canRetryRegistration(false) && listener.heartbeatExpired(3000001,true));
    listener.terminate();require(!listener.canRetryRegistration(true));
    {
        ResumeIceProgress trickle;
        for(int sec=0;sec<=18;++sec){
            if(sec%5==0)trickle.candidate();
            require(trickle.stalled(1+sec*1000000,true,true,true)==(sec==18));
        }
        require(!trickle.stalled(19000001,true,false,true));
        require(!trickle.stalled(20000001,true,true,true));
        ResumeIceProgress progress;
        require(!progress.stalled(1,true,true,true));
        require(!progress.stalled(13000001,true,true,true)); // no remote candidate
        progress.candidate();
        require(!progress.stalled(14000000,true,true,true));
        require(!progress.stalled(25999999,true,true,true));
        progress.candidate();
        require(!progress.stalled(26000000,true,true,true));
        require(!progress.stalled(38000000,true,false,true));
        require(!progress.stalled(39000000,true,true,true));
        require(!progress.stalled(51000000,true,true,false));
        require(!progress.stalled(52000000,true,true,true));
        require(!progress.stalled(64000000,false,true,true));
        require(!progress.stalled(65000000,true,true,true));
        require(progress.stalled(77000000,true,true,true));
    }
    {
        BackgroundVideo visible,hidden;
        hidden.hint(true,100);
        require(!hidden.waiting(100) && !visible.waiting(100));
        require(hidden.due(100,false) && !hidden.due(500099,false));
        require(hidden.waiting(500099) && !hidden.waiting(500100));
        require(visible.due(100,false) && visible.due(101,false));
        require(hidden.due(500100,false) && hidden.due(500101,true));
        hidden.hint(true,990000);
        require(!hidden.due(990001,false));
        hidden.hint(false,990002);
        require(!hidden.waiting(990002) && hidden.due(990003,false));
        hidden.hint(true,1000000);
        require(hidden.due(3999999,false) && !hidden.waiting(4000000) && hidden.due(4000000,false));
    }
    {
        const Json grant={{"sessionId","this"},{"nonce","fresh"}};
        Json request={{"sessionId","this"},{"nonce","fresh"},{"displayEpoch",12u},{"index",1u},{"version",1}};
        require(validDisplayEnvelope(request,grant));
        for(auto key:{"nonce","sessionId","displayEpoch","index","version"}){
            auto stale=request;stale[key]="other";require(!validDisplayEnvelope(stale,grant));
        }
        request["index"]=32u;require(!validDisplayEnvelope(request,grant));
        require(resolveDisplay({L"a",L"b"},L"b",0)==1);
        require(resolveDisplay({L"b",L"a"},L"b",1)==0);
        require(resolveDisplay({L"a"},L"gone",0)==0);
    }
    SessionRun iceRun;
    iceRun.grant=Json::object();
    iceRun.lease.accept(true,0,false,0,0,600000);
    iceRun.backoff(100);
    require(!iceRun.retryIce(1000));
    iceRun.streamEstablished=true;
    require(iceRun.retryIce(30000100));
    iceRun.backoff(30000100);
    require(iceRun.recoveryUntil==90000100 && iceRun.retryIce(60000100));
    require(!iceRun.retryIce(70000100));
    iceRun.iceRetries=0;
    require(!iceRun.retryIce(90000100));
    iceRun.deadline=2000;
    require(!iceRun.retryIce(2000));
    iceRun.deadline=0;
    iceRun.revoked=true;
    require(!iceRun.retryIce(1000));
    {
        PathPressure path;
        path.observe(20,1);path.observe(90,1000001);
        require(!path.congested(1000001));
        path.observe(95,2000001);
        require(path.congested(2000001) && !path.congested(4500001));
        ReceiverBitrate pressured(8000000);
        require(pressured.sample(100,0,0,0,true)==8000000);
        require(pressured.sample(200,0,0,0,true)==6000000);
        for(unsigned i=3;i<=20;++i)pressured.sample(i*100,0,0,0,true);
        require(pressured.target()==4000000);
        require(pressured.sample(2100,5,0,0,true)==3000000);
        for(unsigned i=22;i<=24;++i)pressured.sample(i*100,5,0,0,false);
        require(pressured.target()>3000000);
        path.observe(200,8000001);
        require(!path.congested(8000001));
        VideoRecoveryWatchdog probe;
        probe.presented(1,1);probe.source(2,10);
        require(!probe.takeRepair(1500009) && probe.takeRepair(1500010));
        probe.source(3,1800000);
        require(!probe.takeRepair(4000000) && probe.expired(5000011));
        probe.presented(3,5100000);
        require(!probe.takeRepair(7100000));
        RelaySilence nearRoute;
        for(int i=0;i<=4;++i){
            auto t=1+i*1000000;
            require(!nearRoute.missed(t,i,true,i,true));
            nearRoute.pong(t,t+20000);
        }
        require(!nearRoute.missed(5000001,4,true,4,true));
        require(nearRoute.missed(6000001,4,true,4,true));
        // An isolated slow reply or missed report breaks the streak. At the
        // deadline fresh data, blocked sends and scheduling stalls all veto it.
        for(int fault=0;fault<9;++fault){
            RelaySilence route;
            for(int i=0;i<=4;++i){
                auto t=1+i*1000000;
                require(!route.missed(t,i,true,fault==0?0:fault==4&&i==2?1:i,true));
                route.pong(t-(fault==1 && i==1),t+(fault==2 && i==2?40001:40000));
            }
            require(!route.missed(5000001,4,true,fault==0?0:4,true));
            require(!route.missed(fault==7?6300001:6000001,fault==5?5:4,fault!=6,
                                  fault==0?0:fault==3?5:4,fault!=8));
            require(!route.missed(7000001,fault==5?5:4,true,fault==0?0:fault==3?5:4,true));
        }
    }
    SessionRun active;
    active.grant=Json::object();
    active.lease.accept(false,0,false,0,0,600000);
    {
        auto a=active,b=active;
        a.streamEstablished=b.streamEstablished=true;
        auto first=a.backoff(1,1234),second=b.backoff(1,3456);
        require(first!=second && first<=250 && second<=250 && a.recoveryUntil==b.recoveryUntil);
    }
    int64_t retryAt=0;
    while(retryAt<90000000){
        auto delay=active.backoff(retryAt);
        require(delay>0 && delay<=4000);
        retryAt+=delay*1000;
    }
    require(retryAt==90000000 && active.attempts>6);
    bool timedOut=false;try{active.backoff(retryAt);}catch(const std::exception&){timedOut=true;}require(timedOut);
    Impairment expired(Json::object());expired.notAfterUs=microseconds()-1;unsigned transmitted=0;expired.forward(rtp(1,1),[&](rtc::message_ptr){++transmitted;});require(transmitted==0);expired.stop();
    RtpRepair bounded;rtc::message_vector many{rtp(1,1)};bounded.incoming(many,discard,1000,invalidate);many.clear();for(unsigned i=3;i<620;++i)many.push_back(rtp(static_cast<uint16_t>(i),2));bounded.incoming(many,discard,2000,invalidate);require(bounded.counters.queued<=512 && bounded.counters.maxBytes<=2*1024*1024 && bounded.counters.unrecoverable>0);
    std::cout<<"Network contracts checks="<<checks<<" passed (elementary/library fixtures only; not media acceptance)\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 2;}}
