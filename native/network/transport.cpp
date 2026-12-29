#include <future>
#include "cursor_presentation.h"
#include "transport.h"
#include "relay_silence.h"
#include "video_startup.h"
#include "failure_code.h"
#include "control_release.h"
#include "control_scope.h"
#include "control_commands.h"
#include "bitrate_policy.h"
#include "../telemetry.h"
#include "recovery.h"
#include "impairment.h"
#include "scheduler.h"
#include "session.h"
#include "ownership.h"
#include "ice.h"
#include "input.h"
#include "shared_host_input.h"
#include "local_stop_notice.h"
#include "host_control_lease.h"
#include "chat.h"
#include "peer_name.h"
#include "display_selection.h"
#include "background_video.h"
#include "desktop_recovery.h"
#include "file_transfer.h"
#include "cursor_sync.h"
#include "system_audio.h"
#include "camera.h"
#include <set>
#include <sstream>
#include <cstring>
namespace nova::net {
namespace {
std::string candidateTypeName(rtc::Candidate::Type type){std::ostringstream text;text<<type;return text.str();}
struct State {
    InputControlScope controlScope;
    bool controlHandoff=false; // Immutable after Peer initialization.
    FrameQueue frames;
    PeerWake ready;
    InputQueue<> inboundInput;
    std::atomic<uint64_t> droppedInput=0;
    std::atomic_bool inputAuthorized=false;
    // Reader thread needs the authorization deadline without touching runAttempt
    // locals; mouse/key transitions are applied off the video loop.
    std::atomic<int64_t> inputExpiresUs{0};
    TextRequestFence textRequests;int64_t textCapabilityAt=0;
    // Local-cursor capability: viewer advertises, authenticated host acknowledges.
    // Never inferred from role or permission; until the ack arrives the host keeps
    // compositing the cursor and the viewer keeps hiding its own.
    int64_t localCursorAt=0,localCursorAckAt=0;
    std::optional<uint32_t> cleanCursorFrame, lastShownFrame;
    bool viewerPassedCleanFrame() const {
        return cursorFreeFramePresented(cleanCursorFrame,lastShownFrame);
    }
    std::atomic<uint64_t> chatEpoch=0;
    std::atomic_bool chatFailed=false;
    // Negotiated local-cursor sessions draw the pointer on the viewer, so the
    // host shape must travel separately from the video stream.
    CursorSampler cursorSampler;
    // Only viewers that advertise shape support may receive frames larger than
    // their SCTP receive limit; older engines negotiated local cursor without it.
    bool cursorShapes=false;
    HWND window=nullptr;
    std::atomic<uint64_t> fileEpoch=0;
    std::atomic_bool fileVerified=false;
    Queue<std::string,16> inboundChatWire;
    std::shared_ptr<RtpRepair> repair=std::make_shared<RtpRepair>();
    std::shared_ptr<ReceiverReports> reports;
    bool hasTurnBackup=false;
    std::atomic<int64_t> packetizedUs=0;
    struct Diagnostic {Json message;int64_t arrived;};
    Queue<Diagnostic,64> diagnostics;
    std::atomic_bool connected=false,failed=false,closed=false,keyframe=true,closing=false;
    std::atomic<uint64_t> missingParameterDrops=0,decoderRecoveryDrops=0;
    std::atomic_uint bitrate=0;
    std::atomic_uint localCandidateTypes=0;
    std::atomic<int64_t> lastRtpUs=0;
    std::atomic<uint64_t> receivedPackets=0,lostPackets=0,injectedDrops=0,payloadBytes=0,receivedFrames=0,plis=0,rembs=0;
    std::atomic<double> jitterMs=0;
    std::atomic_uint32_t corruptTimestamp=0;
    std::atomic_bool hasCorruptTimestamp=false;
    std::atomic_uint32_t previousCorruptTimestamp=0;
    std::atomic_bool hasPreviousCorruptTimestamp=false;
};
class PacketBoundary final:public rtc::MediaHandler {
    std::shared_ptr<State> state_;
public:
    explicit PacketBoundary(std::shared_ptr<State> state):state_(std::move(state)){}
    void outgoing(rtc::message_vector&,const rtc::message_callback&)override{state_->packetizedUs=microseconds();}
};
// Observe library-parsed RTP metadata only. Packetization, reassembly, RTCP, SRTP and ICE remain library-owned.
class Receiving final:public rtc::RtcpReceivingSession {
    std::mutex processing_;
    std::shared_ptr<State> state_;bool first_=true;
    uint32_t transit_=0,currentTimestamp_=0;double jitter_=0;size_t frameBytes_=0,framePackets_=0;
    bool transitKnown_=false;
public:
    explicit Receiving(std::shared_ptr<State> state):state_(std::move(state)){}
    bool requestKeyframe(const rtc::message_callback& send)override{std::lock_guard lock(processing_);return rtc::RtcpReceivingSession::requestKeyframe(send);}
    bool requestBitrate(unsigned bitrate,const rtc::message_callback& send)override{std::lock_guard lock(processing_);return rtc::RtcpReceivingSession::requestBitrate(bitrate,send);}
    void incoming(rtc::message_vector& messages,const rtc::message_callback& send) override {
        std::lock_guard lock(processing_);
        for(const auto& packet:messages)if(packet->type==rtc::Message::Binary && packet->size()>=sizeof(rtc::RtpHeader)) {
            auto rtp=reinterpret_cast<const rtc::RtpHeader*>(packet->data());if(rtp->version()!=2)continue;
            const auto arrived=microseconds();
            state_->lastRtpUs.store(arrived,std::memory_order_relaxed);
            uint32_t transit=uint32_t(uint64_t(arrived)*90/1000)-rtp->timestamp();
            if(transitKnown_){double d=std::abs(static_cast<double>(static_cast<int32_t>(transit-transit_)));jitter_+=(d-jitter_)/16.0;}
            transitKnown_=true;transit_=transit;mJitter=static_cast<uint32_t>(jitter_);state_->jitterMs=jitter_/90.0;
        }
        state_->repair->incoming(messages,send,microseconds(),[&]{state_->frames.invalidate();});
        rtc::message_vector accepted;
        for(auto& message:messages) {
            if(message->type==rtc::Message::Control){accepted.push_back(message);continue;}
            if(message->size()<sizeof(rtc::RtpHeader))continue;
            auto header=reinterpret_cast<const rtc::RtpHeader*>(message->data());
            if(header->version()!=2 || header->getSize()>message->size())continue;
            if(header->extension() && header->getSize()+sizeof(rtc::RtpExtensionHeader)>message->size())continue;
            if(header->getSize()+header->getExtensionHeaderSize()>message->size())continue;
            if(first_){initSeq(header->seqNumber());first_=false;}
            if(header->timestamp()!=currentTimestamp_){currentTimestamp_=header->timestamp();frameBytes_=0;framePackets_=0;}
            frameBytes_+=message->size();++framePackets_;
            if(frameBytes_>5*1024*1024 || framePackets_>4096){state_->frames.invalidate();state_->corruptTimestamp=header->timestamp();state_->hasCorruptTimestamp=true;continue;}
            ++state_->receivedPackets;state_->payloadBytes+=message->size();accepted.push_back(message);
        }

        messages.swap(accepted);
        rtc::RtcpReceivingSession::incoming(messages,send);
        if(first_)return; // RTCP may arrive before the first RTP packet.
        const auto expected=static_cast<uint64_t>(mCycles)+mMaxSeq-mBaseSeq+1;
        const auto lost=expected>mReceived?expected-mReceived:0;
        state_->lostPackets=lost;
    }
};
struct FileChannel {
    std::mutex mutex;
    std::shared_ptr<rtc::DataChannel> channel;
    bool open(){std::lock_guard lock(mutex);return channel && channel->isOpen();}
    size_t buffered(){std::lock_guard lock(mutex);return channel && channel->isOpen()?channel->bufferedAmount():0;}
    // FileBridge already gates on bufferedAmount() before queueing and returns
    // false only when the channel is gone; treating a full buffer as failure
    // would abort transfers on any slow or high-latency link.
    bool sendText(const std::string& text){
        std::lock_guard lock(mutex);
        if(!channel || !channel->isOpen())return false;
        try{channel->send(text);return true;}catch(const std::exception&){return false;}
    }
    bool sendBinary(const std::vector<uint8_t>& data){
        std::lock_guard lock(mutex);
        if(!channel || !channel->isOpen())return false;
        try{rtc::binary payload(data.size());if(!data.empty())std::memcpy(payload.data(),data.data(),data.size());channel->send(std::move(payload));return true;}
        catch(const std::exception&){return false;}
    }
};
// Keep the same DXGI order as Graphics and Capture, including other adapters.
// Device names remain local. A changed topology invalidates old menu indices.
static std::vector<std::wstring> attachedDisplays(){
    std::vector<std::wstring> result;
    ComPtr<IDXGIFactory1> factory;
    if(FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))))return {};
    for(UINT a=0;;++a){
        ComPtr<IDXGIAdapter1> adapter;
        auto hr=factory->EnumAdapters1(a,&adapter);
        if(hr==DXGI_ERROR_NOT_FOUND)break;
        if(FAILED(hr))return {};
        for(UINT o=0;;++o){
            ComPtr<IDXGIOutput> output;
            hr=adapter->EnumOutputs(o,&output);
            if(hr==DXGI_ERROR_NOT_FOUND)break;
            DXGI_OUTPUT_DESC desc{};
            if(FAILED(hr) || FAILED(output->GetDesc(&desc)))return {};
            if(desc.AttachedToDesktop)result.emplace_back(desc.DeviceName);
        }
    }
    return result;
}
struct Peer {
    std::shared_ptr<State> state=std::make_shared<State>();
    std::shared_ptr<rtc::PeerConnection> pc;
    std::shared_ptr<rtc::Track> track;
    std::shared_ptr<rtc::DataChannel> diagnostics,input,chat;
    std::shared_ptr<FileChannel> fileChannel;
    std::unique_ptr<SystemAudio> audio,micSend,micReceive;
    std::shared_ptr<rtc::DataChannel> tools;
    std::shared_ptr<Queue<std::string,12>> incomingTools=std::make_shared<Queue<std::string,12>>();
    std::string localGrant,remoteGrant;
    int64_t listeningUntil=0,nextListen=0;
    bool talking=false,toolsReady=false,micReady=false,micReported=false;
    std::shared_ptr<rtc::DataChannel> roomMedia;
    std::shared_ptr<RoomMediaQueue> roomInbox=std::make_shared<RoomMediaQueue>();
    int64_t systemUntil=0,remoteSystemUntil=0,nextSystem=0;
    CameraCapture camera;
    std::shared_ptr<rtc::DataChannel> cameraChannel;
    std::shared_ptr<Queue<std::string,2>> cameraIn=std::make_shared<Queue<std::string,2>>();
    std::string camLocal,camRemote;
    int64_t watchUntil=0,nextWatch=0,nextRender=0,camDeadline=0;
    bool camLive=false;
    void resetCamera(){
        camera.stop();camLocal.clear();camRemote.clear();cameraIn->clear();
        camLive=false;watchUntil=nextWatch=nextRender=0;
    }
    void updateCamera(bool ready,int64_t now,int64_t until,uint64_t epoch){
        if(!ready||!epoch||!toolsReady||!cameraChannel||!cameraChannel->isOpen()){
            if(!camLocal.empty()&&epoch)publishDesktop({{"type","session-tool"},{"signal","cam:off"},{"chatEpoch",epoch}});
            if(!camLocal.empty()||!camRemote.empty())resetCamera();
            return;
        }
        auto emit=[&](const std::string& signal){publishDesktop({{"type","session-tool"},{"signal",signal},{"chatEpoch",epoch}});};
        if(!camLocal.empty()&&now>camDeadline){resetCamera();tools->send(std::string("cam:off"));emit("cam:off");return;}
        const bool paired=!camLocal.empty()&&camLocal==camRemote;
        if(!host&&paired&&now>=nextWatch){
            tools->send(std::string(ui.cameraSelected?"cam:watch":"cam:pause"));nextWatch=now+200000;
        }
        bool active=paired&&(host?now<watchUntil:ui.cameraSelected.load());
        if(active!=camLive){
            camLive=active;
            emit(active?"cam:live":"cam:quiet");
        }
        if(!active){camera.stop();cameraIn->clear();return;}
        if(!camera.tick(std::min<int64_t>(until,now+600000))){
            resetCamera();tools->send(std::string("cam:off"));emit("cam:error");return;
        }
        if(auto jpeg=camera.pop();jpeg&&cameraChannel->bufferedAmount()<12000){
            auto packet=camLocal+*jpeg;
            cameraChannel->send(reinterpret_cast<const std::byte*>(packet.data()),packet.size());
        }
        if(auto packet=cameraIn->pop();packet&&packet->compare(0,32,camLocal)==0&&now>=nextRender){
            nextRender=now+65000;
            DWORD chars=13400;
            std::string data(chars,'\0');
            if(CryptBinaryToStringA(reinterpret_cast<const BYTE*>(packet->data()+32),static_cast<DWORD>(packet->size()-32),
                CRYPT_STRING_BASE64|CRYPT_STRING_NOCRLF,data.data(),&chars)){
                data.resize(chars);
                publishDesktop({{"type","camera-frame"},{"chatEpoch",epoch},{"token",camLocal},{"jpeg",data}});
            }
        }
    }
    int64_t nextHello=0;
    void updateTools(bool ready,bool selected,int64_t now,int64_t until){
        const auto epoch=state->chatEpoch.load();
        if(!tools || !audio || !micSend || !micReceive){resetCamera();return;}
        auto emit=[&](const std::string& signal){publishDesktop({{"type","session-tool"},{"signal",signal},{"chatEpoch",epoch}});};
        if(!ready || !epoch || !tools->isOpen()){
            if(toolsReady)emit("closed");
            systemUntil=remoteSystemUntil=0;ui.mediaPackets.clear();roomInbox->clear();
            toolsReady=false;localGrant.clear();remoteGrant.clear();listeningUntil=0;incomingTools->clear();
        }else{
            if(!toolsReady && now>=nextHello){tools->send(std::string("hello"));nextHello=now+1000000;}
            if(auto command=ui.sessionTools.pop();command && command->at("chatEpoch")==epoch){
                auto signal=command->at("signal").get<std::string>();
                if(signal=="sys:duck"){chatVoiceUntil=now+240000;signal.clear();}
                if(signal=="sys:start"||signal=="sys:stop"){
                    if(host)systemUntil=signal=="sys:start"?now+1400000:0;
                    signal.clear();
                }
                if(signal=="cam:off")resetCamera();
                if(signal.size()==39&&signal.starts_with("cam:on:")){camLocal=signal.substr(7);camDeadline=now+3000000;}
                if(signal=="off"){localGrant.clear();remoteGrant.clear();}
                if(signal.size()==35 && signal.substr(0,3)=="on:")localGrant=signal.substr(3);
                if(signal.starts_with("cam:keep:")){
                    if(!camLocal.empty()&&signal.substr(9)==camLocal)camDeadline=now+3000000;
                }else if(!signal.empty())tools->send(signal);
            }
            if(auto msg=incomingTools->pop()){
                if(*msg=="hello")tools->send(std::string("ready"));
                else if(*msg=="ready" && !toolsReady){toolsReady=true;emit("ready");}
                else if(*msg=="sys:live"&&!host)remoteSystemUntil=now+1400000;
                else if(*msg=="cam:watch"&&host)watchUntil=now+650000;
                else if(*msg=="cam:pause"&&host)watchUntil=0;
                else if(*msg=="cam:off"){resetCamera();emit(*msg);}
                else if(msg->size()==39&&msg->starts_with("cam:on:")){camRemote=msg->substr(7);emit(*msg);}
                else if(msg->size()==40&&msg->starts_with("cam:ask:"))emit(*msg);
                else if(*msg=="listen" && host)listeningUntil=now+650000;
                else if(*msg=="pause" && host)listeningUntil=0;
                else if(*msg=="off"){localGrant.clear();remoteGrant.clear();emit(*msg);}
                else if(msg->size()==35 && msg->substr(0,3)=="on:")remoteGrant=msg->substr(3);
                else if(msg->substr(0,4)=="ask:" || msg->substr(0,5)=="clip:")emit(*msg);
            }
            if(!host && !localGrant.empty() && (now>=nextListen || (!selected && talking))){
                tools->send(std::string(selected?"listen":"pause"));nextListen=now+200000;
            }
        }
        try{updateCamera(ready,now,until,epoch);}
        catch(...){resetCamera();emit("cam:error");}
        const bool routed=epoch&&ui.audioRoute.load()==static_cast<uint64_t>(epoch);
        if(!routed){systemUntil=remoteSystemUntil=0;}
        bool enabled=routed && ready && !localGrant.empty() && localGrant==remoteGrant && (host?now<listeningUntil:selected);
        if(ready&&epoch&&toolsReady&&roomMedia&&roomMedia->isOpen()){
            if(host&&systemUntil>now&&now>=nextSystem){
                nextSystem=now+400000;tools->send(std::string("sys:live"));
            }
            for(int i=0;i<8;i++){
                auto packet=ui.mediaPackets.pop(now);if(!packet)break;
                if(packet->epoch!=epoch||roomMedia->bufferedAmount()>(packet->stop?30000u:28000u))continue;
                const auto& text=packet->text;
                if(text.starts_with("2:")||host||(routed&&ui.cameraSelected.load())){
                    // A transient SCTP write failure is confined to this media
                    // burst. Do not retire both microphones and system audio.
                    try{roomMedia->send(text);}catch(const std::exception&){break;}
                }
            }
            for(int i=0;i<8;i++){
                auto packet=roomInbox->pop(now);if(!packet)break;
                if(packet->epoch!=epoch)continue;
                if(!host&&packet->speaker>=0&&(!routed||!ui.cameraSelected.load()||!selected))continue;
                publishDesktop({{"type","camera-frame"},{"chatEpoch",epoch},{"packet",std::move(packet->text)}});
            }
        }
        audio->tick(now,until,enabled||(routed&&ready&&toolsReady&&(host?now<systemUntil:selected&&now<remoteSystemUntil)));
        micSend->tick(now,until,enabled);
        micReceive->tick(now,until,enabled);
        if(talking!=enabled){talking=enabled;emit(enabled?"live":"quiet");}
        // An accepted audio session can still play sound with no local microphone.
        const bool capturing=enabled && micSend->started();
        if(enabled && (capturing!=micReady || !micReported)){
            micReady=capturing;
            emit(capturing?"mic:ready":"mic:waiting");
        }
        micReported=enabled;
    }
    std::shared_ptr<rtc::DataChannel> cursor;
    std::shared_ptr<Impairment> impairment;
    std::mutex channelMutex;
    bool alternateOnRetry=false;
    ResumeIceProgress resumeProgress;
    bool host;
    Peer(Signaling& signaling,const Json& config,const Json& approval,const std::string& profile,[[maybe_unused]] bool recovering,[[maybe_unused]] unsigned retry,bool preferRelay
#ifdef NOVA_ROUTE_CHECK
         ,const RouteTrial& trial
#endif
    ) :host(config.at("role")=="host") {
        const bool handoff=approval.value("controlHandoff",false);
        if(handoff && config.value("controlHandoffProtocol",0)!=1)throw std::runtime_error("Unnegotiated control handoff approval");
        state->controlScope.initialize(handoff,approval.value("controlToken",std::string{}),approval.value("controlEpoch",uint64_t{0}),approval.at("permission")=="view-control");
        state->controlHandoff=handoff;
        rtc::Configuration rtcConfig;rtcConfig.disableAutoNegotiation=true;rtcConfig.disableFingerprintVerification=false;rtcConfig.mtu=DataMtu;
        // Large custom cursors reach 256x256 BGRA plus the frame header.
        rtcConfig.maxMessageSize=CursorWireHeader+CursorMaxDimension*CursorMaxDimension*4+1024;
        rtcConfig.iceServers=configuredIceServers(approval.contains("iceServers")?approval:config,NOVA_ICE_UDP_ONLY!=0);
        if(config.value("relayOnly",false)||approval.value("relayOnly",false))rtcConfig.iceTransportPolicy=rtc::TransportPolicy::Relay;
#ifdef NOVA_ROUTE_CHECK
        trial.restrictIce(rtcConfig,approval);
#elif defined(NOVA_TURN_TLS_PILOT)
        const auto pilot=relayPilot(config);
        pilotIce(rtcConfig,pilot,approval,recovering,retry);
        // pilotIce validates both distinct TLS ports before this point.
        alternateOnRetry=recovering && retry==0 && pilot!=RelayPilot::Off &&
            pilot!=RelayPilot::TlsOnly && approval.contains("turnTlsServers") &&
            approval.at("turnTlsServers").size()==2;
#endif
        if(preferRelay && std::any_of(rtcConfig.iceServers.begin(),rtcConfig.iceServers.end(),
              [](const auto& r){return r.type==rtc::IceServer::Type::Turn;}))
            rtcConfig.iceTransportPolicy=rtc::TransportPolicy::Relay;
        if(config.contains("bindAddress"))rtcConfig.bindAddress=config.at("bindAddress").get<std::string>();
        if(config.contains("icePortBegin") || config.contains("icePortEnd")) {
            int first=config.at("icePortBegin"),last=config.at("icePortEnd");
            if(first<1024 || last>65535 || last<first || last-first>=32)throw std::runtime_error("ICE UDP range must contain 1..32 ports above 1023");
            rtcConfig.portRangeBegin=static_cast<uint16_t>(first);rtcConfig.portRangeEnd=static_cast<uint16_t>(last);
        }
        pc=std::make_shared<rtc::PeerConnection>(rtcConfig);
        auto weak=std::weak_ptr<State>(state);auto session=approval.at("sessionId"),nonce=approval.at("nonce");
        pc->onStateChange([weak](rtc::PeerConnection::State value){if(auto s=weak.lock()){std::cerr<<"PEER_STATE "<<value<<'\n';s->connected=value==rtc::PeerConnection::State::Connected;if(value!=rtc::PeerConnection::State::Connected)s->inputAuthorized=false;if(value==rtc::PeerConnection::State::Failed)s->failed=true;if(value==rtc::PeerConnection::State::Disconnected || value==rtc::PeerConnection::State::Closed)s->closed=true;}});
        pc->onLocalDescription([weak,&signaling,session,nonce](rtc::Description description){if(auto s=weak.lock();s && !s->closing){try{signaling.send({{"type","sdp"},{"sessionId",session},{"nonce",nonce},{"kind",description.typeString()},{"sdp",std::string(description)}});}catch(...){s->failed=true;}}});
        pc->onLocalCandidate([weak,&signaling,session,nonce](rtc::Candidate candidate){if(auto s=weak.lock();s && !s->closing){try{
            unsigned bit=candidate.type()==rtc::Candidate::Type::Host?1u:candidate.type()==rtc::Candidate::Type::ServerReflexive?2u:candidate.type()==rtc::Candidate::Type::Relayed?4u:0u;
            s->localCandidateTypes.fetch_or(bit);
            signaling.send({{"type","ice"},{"sessionId",session},{"nonce",nonce},{"candidate",std::string(candidate)},{"mid",candidate.mid()}});
        }catch(...){s->failed=true;}}});
        rtc::Description::Video video("video",host?rtc::Description::Direction::SendOnly:rtc::Description::Direction::RecvOnly);
        video.addH264Codec(96,"profile-level-id="+profile+";packetization-mode=1;level-asymmetry-allowed=1");
        if(host)video.addSSRC(424242,"3tview-host","desktop","desktop");
        track=pc->addTrack(video);
        state->hasTurnBackup=approval.contains("iceServers") && std::any_of(rtcConfig.iceServers.begin(),rtcConfig.iceServers.end(),
                [](const auto& route){return route.type==rtc::IceServer::Type::Turn;});
#ifdef NOVA_ROUTE_CHECK
        // restrictIce verified the backup in the fresh grant before isolating P2P.
        state->hasTurnBackup=true;
#endif
        if(host) {
            impairment=std::make_shared<Impairment>(config);
            auto packetConfig=std::make_shared<rtc::RtpPacketizationConfig>(uint32_t{424242},"3tview-host",uint8_t{96},uint32_t{90000});
            auto packetizer=std::make_shared<rtc::H264RtpPacketizer>(rtc::NalUnit::Separator::LongStartSequence,packetConfig,H264FragmentBytes);
            packetizer->addToChain(std::make_shared<PacketBoundary>(state));
            packetizer->addToChain(std::make_shared<rtc::RtcpSrReporter>(packetConfig));
            packetizer->addToChain(std::make_shared<NackHistory>(impairment));
            packetizer->addToChain(std::make_shared<rtc::PliHandler>([weak]{
                if(auto s=weak.lock()){s->keyframe=true;++s->plis;s->ready.notify();}
            }));
            packetizer->addToChain(std::make_shared<rtc::RembHandler>([weak](unsigned bitrate){if(auto s=weak.lock()){s->bitrate=bitrate;++s->rembs;}}));
            if(state->hasTurnBackup){
                state->reports=std::make_shared<ReceiverReports>();
                packetizer->addToChain(state->reports);
            }
            packetizer->addToChain(impairment);
            track->setMediaHandler(packetizer);
        } else {
            auto receiving=std::make_shared<Receiving>(state);
            // libdatachannel processes incoming chains from tail to head: validate RTP first,
            // then reassemble H264. Reversing this order treats decoded NAL bytes as RTP.
            auto depacketizer=std::make_shared<rtc::H264RtpDepacketizer>(rtc::NalUnit::Separator::LongStartSequence);
            depacketizer->addToChain(receiving);
            track->setMediaHandler(depacketizer);
            auto incoming=std::make_shared<AnnexB>();auto parserMutex=std::make_shared<std::mutex>();
            track->onFrame([incoming,parserMutex,weak](rtc::binary data,rtc::FrameInfo info){auto s=weak.lock();if(!s || s->closing)return;std::lock_guard lock(*parserMutex);try{
                if(data.size()>4*1024*1024)throw std::runtime_error("Remote access-unit limit");
                if(s->repair->damaged(info.timestamp) || (s->hasCorruptTimestamp && info.timestamp==s->corruptTimestamp.load()) ||
                   (s->hasPreviousCorruptTimestamp && info.timestamp==s->previousCorruptTimestamp.load())){s->frames.invalidate();return;}
                auto frame=incoming->normalize(std::span<const BYTE>(reinterpret_cast<const BYTE*>(data.data()),data.size()),true);
                frame.timestamp=info.timestamp;frame.receivedUs=microseconds();++s->receivedFrames;s->frames.push(std::move(frame));
                s->ready.notify();
            }catch(const std::exception&){if(!incoming->parametersReady())++s->missingParameterDrops;s->frames.invalidate(true);}});
        }
        if(approval.at("permission")=="view-control" && (!host || config.value("shareSystemAudio",false))){
            try{
                auto voice=std::make_shared<VoiceReturnGate>();
                audio=std::make_unique<SystemAudio>(*pc,host,[s=state,&signaling]{
                    return signaling.open && !s->closing && !s->failed && !s->closed && s->inputAuthorized && microseconds()<s->inputExpiresUs.load();
                },uint16_t{10},host?voice:nullptr);
                if(approval.value("chatAllowed",false)){
                    auto live=[s=state,&signaling]{return signaling.open && !s->closing && !s->failed && !s->closed && s->inputAuthorized && microseconds()<s->inputExpiresUs.load();};
                    micSend=std::make_unique<SystemAudio>(*pc,true,live,static_cast<uint16_t>(host?14:16));
                    micReceive=std::make_unique<SystemAudio>(*pc,false,live,static_cast<uint16_t>(host?16:14),voice);
                    rtc::DataChannelInit aux;aux.negotiated=true;aux.id=uint16_t{12};
                    tools=pc->createDataChannel("3tviewer.session-tools.v1",aux);
                    rtc::DataChannelInit cam;cam.negotiated=true;cam.id=uint16_t{18};
                    cam.reliability.unordered=true;cam.reliability.maxRetransmits=0;
                    auto media=cam;media.id=uint16_t{20};
                    roomMedia=pc->createDataChannel("3tviewer.room-media.v1",media);
                    roomMedia->onMessage(nullptr,[q=roomInbox,weak](rtc::string text){
                        auto s=weak.lock();
                        if(!s || s->closing || s->chatFailed)return;
                        const auto current=s->chatEpoch.load();
                        if(current)q->push(std::move(text),current,microseconds());
                    });
                    cameraChannel=pc->createDataChannel("3tviewer.camera.v1",cam);
                    cameraChannel->onMessage([q=cameraIn](rtc::message_variant message){
                        if(auto data=std::get_if<rtc::binary>(&message);data&&data->size()>34&&data->size()<=10032)
                            q->push(std::string(reinterpret_cast<const char*>(data->data()),data->size()));
                    });
                    tools->onMessage(nullptr,[q=incomingTools](rtc::string msg){if(msg.size()<=8192)q->push(std::move(msg));});
                }
            }catch(const std::exception&){audio.reset();}
        }
        rtc::DataChannelInit diagnosticInit;diagnosticInit.negotiated=true;diagnosticInit.id=uint16_t{0};
        diagnostics=pc->createDataChannel("nova.telemetry",diagnosticInit);configureDiagnostics(diagnostics);configureChat(approval);configureFile(approval);
        // Cursor shapes are only sent after the viewer negotiates local-cursor
        // rendering on an authenticated control session. Reliable and ordered so
        // the last shape always wins; frames are tiny and only sent on change.
        rtc::DataChannelInit cursorInit;cursorInit.negotiated=true;cursorInit.id=uint16_t{8};
        cursor=pc->createDataChannel("3tview.cursor.v1",cursorInit);
        cursor->onMessage([weak](rtc::binary data){
            // The shape may cross this channel before the local-cursor ack on the
            // diagnostics channel; storing it early is harmless because the shape
            // is only drawn while viewerLocalCursor is set.
            auto s=weak.lock();if(!s || s->closing)return;
            if(data.size()<4 || data.size()>CursorWireHeader+CursorMaxDimension*CursorMaxDimension*4)return;
            std::vector<uint8_t> wire(data.size());
            for(size_t i=0;i<data.size();++i)wire[i]=static_cast<uint8_t>(data[i]);
            RemoteCursorFrame frame;
            if(!decodeCursorFrame(wire.data(),wire.size(),frame))return;
            applyViewerCursorFrame(frame);
            if(s->window)PostMessageW(s->window,WM_APP+3,0,0);
        },nullptr);
        // Input is a separate, bounded channel. The host ignores every message
        // unless the current approval explicitly granted view-control.
        rtc::DataChannelInit inputInit;inputInit.negotiated=true;inputInit.id=uint16_t{2};
        input=pc->createDataChannel("nova.input",inputInit);
        input->onClosed([weak]{if(auto s=weak.lock();s && !s->closing){s->inputAuthorized=false;s->failed=true;}});
        input->onError([weak](rtc::string){if(auto s=weak.lock();s && !s->closing){s->inputAuthorized=false;s->failed=true;}});
        if(host) {
            // Authorized mouse/key transitions are applied on the data-channel
            // callback thread. The video loop may be inside a 10-16 ms software
            // encode, and queueing input behind it made clicks feel late even on
            // a low-latency link. Text commits stay queued because their result
            // is acknowledged through diagnostics with the request fence.
            input->onMessage(nullptr,[weak](rtc::string data) {
                auto s=weak.lock();if(!s || s->closing || !s->inputAuthorized)return;
                const auto nativeGeneration=remoteInput.generation();
                // Synchronous predicate only; the callback's local shared_ptr
                // retains state throughout apply(), without another owner copy.
                // Parse only bounded packets; malformed packets cannot carry
                // authenticated scope and therefore cannot release new keys.
                auto permitted=[&s]{return !s->closing && s->inputAuthorized && !s->closed && !s->failed && microseconds()<s->inputExpiresUs.load();};
                auto release=[&](const Json* authenticated=nullptr){
                    if(!s->controlHandoff){remoteInput.apply(Json{{"t","release"}},InputGate::clockMs(),permitted,nativeGeneration);return;}
                    if(!authenticated || !s->controlScope.accepts(*authenticated))return;
                    Json reset={{"t","release"},{"controlToken",authenticated->at("controlToken")},{"controlEpoch",authenticated->at("controlEpoch")}};
                    remoteInput.apply(reset,InputGate::clockMs(),[&]{return permitted() && s->controlScope.accepts(reset);},nativeGeneration);
                };
                if(data.size()>1024){++s->droppedInput;release();return;}
                Json value;
                try{value=Json::parse(data,[](int depth,Json::parse_event_t,Json&){if(depth>8)throw std::runtime_error("IPC depth");return true;});}
                catch(const std::exception&){++s->droppedInput;release();return;}
                if(s->controlHandoff && !s->controlScope.accepts(value)){++s->droppedInput;return;}
                auto scoped=[&]{return permitted() && (!s->controlHandoff || s->controlScope.accepts(value));};
                auto event=parseInput(value);
                if(!event){++s->droppedInput;release(&value);return;}
                if(event->kind==InputEvent::Kind::Text){
                    value["_nativeAuthority"]=nativeGeneration;
                    if(!s->inboundInput.push(std::move(value)))++s->droppedInput;
                    else s->ready.notify();
                    return;
                }
                if(microseconds()>=s->inputExpiresUs.load()){release(&value);return;}
                auto failures=remoteInput.releaseFailures.load();
                bool copied=false;
                DWORD owner=0,sequence=0;
                if(event->kind==InputEvent::Kind::Key && event->down && event->vk=='C'){
                    GetWindowThreadProcessId(GetForegroundWindow(),&owner);
                    sequence=GetClipboardSequenceNumber();
                }
                if(!remoteInput.apply(value,InputGate::clockMs(),scoped,nativeGeneration))++s->droppedInput;
                else if(copied && owner && sequence && scoped() && s->chatEpoch.load())
                    publishDesktop({{"type","session-tool"},{"signal","remote-copy"},{"chatEpoch",s->chatEpoch.load()},
                        {"sequence",sequence},{"owner",owner}});
                if(remoteInput.releaseFailures.load()!=failures)s->failed=true;
            });
        }
    }
    void configureChat(const Json& approval){
        if(!approval.value("chatAllowed",false))return;
        rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{4};
        chat=pc->createDataChannel("3tview.chat.v1",init); // reliable, ordered defaults
        auto weak=std::weak_ptr<State>(state);
        chat->onMessage(nullptr,[weak](rtc::string data){auto s=weak.lock();if(!s || s->closing || s->chatFailed)return;
            // DTLS may open slightly before the main worker verifies its peer.
            // Keep a bounded queue; never deliver until that verification finishes.
            if(data.size()>8192 || !s->inboundChatWire.push(std::move(data)))s->chatFailed=true;
        });
        chat->onClosed([weak]{if(auto s=weak.lock())s->chatFailed=true;});
        chat->onError([weak](rtc::string){if(auto s=weak.lock())s->chatFailed=true;});
    }
    // File data is authorized by the same manual session approval as chat, but
    // every individual file still needs an explicit receiver accept. A dedicated
    // reliable channel keeps 48 KiB chunks away from chat/input. The bridge only
    // attaches after DTLS fingerprint verification.
    void configureFile(const Json& approval){
        if(!approval.value("chatAllowed",false))return;
        auto channelState=std::make_shared<FileChannel>();
        rtc::DataChannelInit init;init.negotiated=true;init.id=uint16_t{6};
        channelState->channel=pc->createDataChannel("3tview.file.v1",init);
        fileChannel=channelState;
        auto weak=std::weak_ptr<State>(state);
        channelState->channel->onOpen([weak,channelState]{
            auto s=weak.lock();if(!s || !s->fileVerified || s->closing)return;
            fileBridge.attach([channelState](const std::string& text){return channelState->sendText(text);},
                [channelState](const std::vector<uint8_t>& data){return channelState->sendBinary(data);},
                [channelState]{return channelState->buffered();},[channelState]{return channelState->open();});
        });
        channelState->channel->onMessage([weak](rtc::binary data){
                auto s=weak.lock();if(!s || s->closing)return;
                if(data.size()>43+FileBridge::ChunkBytes)return;
                std::vector<uint8_t> frame(data.size());
                for(size_t i=0;i<data.size();++i)frame[i]=static_cast<uint8_t>(data[i]);
                fileBridge.receiveBinary(std::move(frame));
            },[weak](rtc::string text){
                auto s=weak.lock();if(!s || s->closing)return;
                if(text.size()>FileBridge::MaximumControlBytes)return;
                fileBridge.receiveText(std::move(text));
            });
        channelState->channel->onClosed([weak,channelState]{auto s=weak.lock();if(s)fileBridge.detach(s->fileEpoch.load());});
        channelState->channel->onError([weak,channelState](rtc::string){auto s=weak.lock();if(s)fileBridge.detach(s->fileEpoch.load());});
    }
    void attachFiles(){
        if(!fileChannel)return;
        auto channelState=fileChannel;
        fileBridge.attach([channelState](const std::string& text){return channelState->sendText(text);},
            [channelState](const std::vector<uint8_t>& data){return channelState->sendBinary(data);},
            [channelState]{return channelState->buffered();},[channelState]{return channelState->open();});
    }
    void configureDiagnostics(const std::shared_ptr<rtc::DataChannel>& channel) {
        auto weak=std::weak_ptr<State>(state);
        channel->onMessage(nullptr,[weak](rtc::string data){
            auto s=weak.lock();
            if(!s || s->closing)return;
            const auto arrived=microseconds();
            try{
                if(data.size()>8192){s->failed=true;return;}
                auto message=Json::parse(data);
                // Video data already has its own wake. Avoid a second one
                // for each timestamp announcement.
                const bool wake=message.value("type",std::string{})!="frame";
                if(!s->diagnostics.push({std::move(message),arrived}))s->failed=true;
                if(wake)s->ready.notify();
            }catch(...){s->failed=true;}
        });
    }
    bool diagnostic(const Json& value){std::lock_guard lock(channelMutex);if(!diagnostics || !diagnostics->isOpen() || diagnostics->bufferedAmount()>=65536)return false;diagnostics->send(value.dump());return true;}
    bool inputWritable(){std::lock_guard lock(channelMutex);return input && input->isOpen() && input->bufferedAmount()<16384;}
    bool sendInput(const Json& value){std::lock_guard lock(channelMutex);if(!input || !input->isOpen() || input->bufferedAmount()>=16384)return false;try{
        // libdatachannel send(false) means accepted into its reliable buffer,
        // not rejection. Never resend such an accepted key/button transition.
        if(state->controlHandoff){auto wire=value;if(!state->controlScope.stamp(wire))return false;input->send(wire.dump());}
        else input->send(value.dump());return true;
    }catch(const std::exception&){return false;}}
    ~Peer(){resetCamera();if(cameraChannel)cameraChannel->resetCallbacks();micSend.reset();micReceive.reset();audio.reset();state->closing=true;state->chatEpoch=0;state->fileVerified=false;chatBridge.close();fileBridge.detach(state->fileEpoch.load());if(impairment)impairment->stop();if(track){track->resetCallbacks();track->close();} {std::lock_guard lock(channelMutex);if(diagnostics){diagnostics->resetCallbacks();diagnostics->close();}if(input){input->resetCallbacks();input->close();}if(chat){chat->resetCallbacks();chat->close();}if(fileChannel&&fileChannel->channel){fileChannel->channel->resetCallbacks();fileChannel->channel->close();}if(cursor){cursor->resetCallbacks();cursor->close();}}pc->resetCallbacks();pc->close();}
};
}
void runAttempt(HWND window,const Json& config,Options requested,std::atomic_bool& stop,SessionRun& session,ResourceAudit& audit) {
    controlCommands.disable();
    struct ControlOwnerScope{~ControlOwnerScope(){controlCommands.disable();}} controlOwnerScope;
    lastFailureStage="session";
    audit.sample("before_attempt");
    session.retry=false;session.transition(SessionState::Connecting);
    rtc::InitLogger(rtc::LogLevel::Warning);
    if(!requested.result.parent_path().empty())std::filesystem::create_directories(requested.result.parent_path());
    // The proof worker owns only a config copy and a separate TLS socket.
    // Join after input cleanup, primary socket teardown and media release.
    std::future<void> proofWorker;
    bool proofStarted=false,confirmStream=false;
    int64_t streamRequest=0;
    Signaling signaling(config);
    audit.sample("after_signaling");
    session.transition(SessionState::Authenticating);
    struct Drain {~Drain(){rtc::Cleanup().wait();}} drain;
    std::unique_ptr<Peer> peer;std::unique_ptr<HostMedia> hostMedia;std::unique_ptr<ViewerMedia> viewerMedia;
    ChatSessionScope chatSession;bool chatReady=false;
    FileSessionScope fileSession;
    InputSessionScope inputSession; // Releases owned input on exceptions as well as normal returns.
    std::unique_ptr<HostControlLease> hostLease;
    std::shared_ptr<SharedHostInput> sharedInput;
    if(config.at("role")=="host" && config.value("hostPoolProtocol",0)==1)hostLease=std::make_unique<HostControlLease>(config.at("deviceId").get<std::string>());
    struct ReleaseControl {
        std::unique_ptr<HostControlLease>& lease;
        std::unique_ptr<Peer>& peer;
        std::shared_ptr<SharedHostInput>& shared;
        ~ReleaseControl(){auto fence=[this]{
            if(peer){peer->state->inputAuthorized=false;peer->state->inboundInput.clear();}
            return true;
        };if(shared)releaseController(remoteInput,*shared,fence);else if(lease)releaseController(remoteInput,*lease,fence);
        remoteInput.setInjector({});}
    };
    bool recoveringTransport=false;
    RelaySilence silence;
    bool selectedRelay=false,selectedDirect=false;
    Json approval,format,pendingLeaseApproval;int64_t confirmUntil=0;bool renewalSent=false;std::optional<Decision> localDecision;std::deque<Json> deferredLeaseMedia;std::string pending,permission="view-only";bool registered=false,host=config.at("role")=="host",verified=false,ended=false,passwordAccessSupported=false;
    // Password-authenticated requests skip the desktop consent step entirely;
    // these remember how to retry as view-only when control is already taken.
    bool pendingRenewable=false,pendingAutoApproved=false;
    LocalStopReceipt localStopReceipt;
    LocalStopNotice<Signaling> localStopNotice(signaling,stop,approval,pendingLeaseApproval,localStopReceipt);
    ReleaseControl releaseControl{hostLease,peer,sharedInput};
    if(!remoteInput.disable())throw std::runtime_error("Cannot resume: OS rejected prior input cleanup");
    const bool stayOnline=host && config.value("stayOnline",false);
    std::vector<std::wstring> displays;
    unsigned displayIndex=0;
    BackgroundVideo backgroundVideo;
    PathPressure pathPressure;
    auto observePath=[&](double ms,int64_t at){
        pathPressure.observe(ms,at);
        if(pathPressure.congested(at))fileBridge.easeTraffic(at);
    };
    int64_t nextVisibilityProbe=0,nextVisibilityHint=0;
    bool reportedHidden=false;
    bool displaySent=false,displayReceived=false;
    int64_t displayEpoch=0;
    auto restartListening=[&]{session.selectedOutput.clear();session.lastOutputChange=0;session.presentationRetries={};session.renewedVideoRetry={};session.lastPresentationUs=0;session.streamEstablished=false;session.grant=Json{};session.lease=SessionLease{};session.deadline=0;session.recoveryUntil=0;session.iceRetries=0;session.resumeRoutes=0;session.preferRelayOnce=false;session.attempts=0;++session.generation;session.cleanRestart=true;};
    if(!host && config.contains("performanceMode")){requested.profile=wide(config.at("performanceMode").get<std::string>());parseProfile(requested.profile);}
    const auto profileCeiling=profileSpec(parseProfile(requested.profile)).bitrate;
    ReceiverBitrate receiverBitrate(requested.bitrateExplicit?std::min(profileCeiling,requested.bitrate):profileCeiling);
    UINT hostBitrateCeiling=0;
    std::vector<Json> candidates;std::map<uint32_t,int64_t> captureTimes,presentTimes;
    double clockOffset=0,uncertainty=NAN,rtt=NAN;uint64_t samples=0,mediaFrames=0;int64_t connectionStarted=0,connectedAt=0,lastClock=0,lastPli=0,lastPing=0,lastStats=microseconds(),lastFrame=lastStats;
    auto began=microseconds();auto activeUntil=int64_t{0};auto negotiationUntil=int64_t{0};
    auto heartbeat=began;
    int64_t peerBrokenSince=0,emptyGatheringSince=0;
    VideoRecoveryWatchdog videoRecovery;
    const auto localComputerName=localPeerComputerName();bool peerNameSent=false,peerNameReceived=false;
    std::optional<unsigned> reportedProgress;bool reportedPresentation=false,reportedInputReady=false;
    int64_t inputBlockedSince=0;
    int64_t authorizationRequest=began,authorizationUntil=session.lease.until();
    // Measured from receipt, so this is an estimate, never a media/control deadline.
    int64_t turnEstimateMs=-1,lastShownUs=0;
    auto transportTiming=[&](const char* stage){
        if(!connectionStarted)return;
        const auto stamp=microseconds();
        const int64_t age=std::max<int64_t>(0,(stamp-connectionStarted)/1000);
        Json event={{"type","transport-timing"},{"stage",stage},{"role",host?"host":"viewer"},
            {"nativeQpcUs",stamp},{"transportAgeMs",age},{"generation",session.lease.generation()},
            {"leaseRemainingMs",std::max<int64_t>(0,(authorizationUntil-stamp)/1000)}};
        if(host){
            event["mouseApplied"]=remoteInput.mouseApplied.load();
            event["keyApplied"]=remoteInput.keyApplied.load();
            event["inputDropped"]=remoteInput.dropped.load();
            event["releaseFailures"]=remoteInput.releaseFailures.load();
        }
        if(!host && peer){
            auto rtp=peer->state->lastRtpUs.load(std::memory_order_relaxed);
            if(rtp>0 && stamp>=rtp)event["rtpGapMs"]=(stamp-rtp)/1000;
            if(lastShownUs>0)event["presentationGapMs"]=(stamp-lastShownUs)/1000;
        }
        if(turnEstimateMs>=0)event["turnEstimateMs"]=turnEstimateMs-age;
        publishDesktop(event);
    };
    std::ofstream csv(requested.result);if(!csv)throw std::runtime_error("Cannot open network telemetry");
    csv<<"elapsed_s,role,encoded_frames,received_frames,decoded_frames,presented_frames,queue_drops,rtp_received,rtp_lost,jitter_ms,diagnostic_rtt_ms,clock_uncertainty_ms,encoded_payload_bps,pli_requests,encoder_bitrate_target,capture_attempts,captured_frames,encoder_inputs,rtp_sent,rtp_bytes,nack_messages,repaired_packets,reorder_queue,impairment_queue,input_applied,input_dropped,input_key_applied,input_mouse_applied,input_release_failures,input_queue_resets,input_queue_coalesced,hidden_render_skips,input_wakeups,queue_age_drops,queue_idr_recoveries,receiver_target_bps,decode_errors,decoder_recovery_drops,decoder_buffered_inputs,decoder_timeouts,software_fallbacks,software_requested,dxgi_outputs,cpu_outputs,queue_overflows,dependency_drops\n";
    auto delaysPath=requested.result;delaysPath.replace_extension(L"delay.csv");std::ofstream delays(delaysPath);delays<<"rtp_timestamp,estimated_capture_to_present_return_ms,clock_uncertainty_ms\n";
    auto transportPath=requested.result;transportPath.replace_extension(L"transport-stages.csv");std::ofstream transportStages(transportPath);
    transportStages<<"qpc_us,metadata_ms,packetization_ms,send_frame_ms,encrypted_dispatch_ms,rtp_packets\n";
    ResourceTelemetry resources(requested.result);ThreadTelemetry threads(requested.result);PollWait pollWait;uint64_t previousEncodedBytes=0,inputWakeups=0;
    auto presentationPath=requested.result;presentationPath.replace_extension(L"presentations.csv");std::ofstream presentations(presentationPath);
    presentations<<"present_us,active_ms,gap_ms,decode_render_ms,frame_queue_age_ms,decode_ms,render_ms,received_us,rtp_timestamp,decoder_residence_ms\n";

    int64_t previousPresentation=session.lastPresentationUs;double maxPresentationGap=0,freezeMs=0;uint64_t freezes=0;
    auto send=[&](Json value){value["sessionId"]=approval.at("sessionId");value["nonce"]=approval.at("nonce");signaling.send(value);};
    int64_t roleEpoch=0;
    std::string currentInvite;
    std::string locallyAcceptedInvite;
    int64_t localInviteUntil=0;
    bool hostInvited=false;
    std::string reverseReady;
    Json reverseJoin;
    int64_t joinDeadline=0;
    std::string reversePeer,reverseInvitation;
    auto joinReverse=[&](const Json& cmd){
        if(!controlHex(cmd.value("sessionId",std::string{}),32) || !controlHex(cmd.value("inviteId",std::string{}),32) ||
           !controlHex(cmd.value("ticket",std::string{}),64) || !controlHex(cmd.value("peer",std::string{}),24))return;
        reverseJoin=cmd;joinDeadline=microseconds()+15000000;
        signaling.send({{"type","role-join"},{"sessionId",cmd.at("sessionId")},{"ticket",cmd.at("ticket")}});
        reverseJoin.erase("ticket");
    };
    struct PreparedControl{std::string id,token,intent;uint64_t epoch;};
    std::optional<PreparedControl> preparedControl;
    std::string pendingControlIntent;int64_t controlUntil=0;
    bool controlBusy=false,controlBlocked=false,controlRequested=false;
    auto controlAvailable=[&]{return approval.is_object() && approval.value("controlHandoff",false) && config.value("controlHandoffProtocol",0)==1;};
    auto publishControl=[&](const char* stage){
        const bool available=controlAvailable(),ready=available && verified && !controlBusy && !controlBlocked && !stop && microseconds()<authorizationUntil;
        uint64_t ownerEpoch=0;if(ready){ownerEpoch=controlCommands.epoch();if(!ownerEpoch)ownerEpoch=controlCommands.enable();}else controlCommands.disable();
        publishDesktop({{"type","control-state"},{"available",available},{"ready",ready},{"requested",controlRequested},{"ownerControlEpoch",ownerEpoch},{"stage",stage}});
    };
    auto publishPermission=[&](const std::string& value){
        permission=value;approval["permission"]=value;session.grant["permission"]=value;
        const auto epoch=host?uint64_t{0}:enableViewerControl(value=="view-control");
        publishDesktop({{"type","permission"},{"permission",value},{"inputEpoch",epoch},{"chatAllowed",approval.value("chatAllowed",false)},{"nativeLeaseReady",host && hostLease && hostLease->owns() && value=="view-control"}});
        if(approval.value("concurrentControl",false))publishDesktop({{"type","concurrent-input"},{"negotiated",value=="view-control"},{"role",host?"host":"viewer"},{"hostSlot",host?config.value("hostSlot",-1):-1}});
    };
    auto releaseNativeControl=[&](uint64_t epoch){
        ControlReleaseReceipt receipt;
        if(host && hostLease)receipt=releaseController(remoteInput,*hostLease,[&]{
            if(!peer || !peer->state->controlHandoff)return false;
            peer->state->inputAuthorized=false;
            const bool fenced=epoch?peer->state->controlScope.revoke(epoch):peer->state->controlScope.disable();
            peer->state->inboundInput.clear();return fenced;
        });
        else if(peer){peer->state->inputAuthorized=false;if(epoch)peer->state->controlScope.revoke(epoch);else peer->state->controlScope.disable();}
        approval["controlToken"]="";session.grant["controlToken"]="";
        if(peer){approval["controlEpoch"]=peer->state->controlScope.epoch();session.grant["controlEpoch"]=peer->state->controlScope.epoch();}
        publishPermission("view-only");
        if(host)publishDesktop({{"type","control-cleanup"},{"complete",receipt.complete()},{"nativeGeneration",receipt.nativeGeneration}});
        return receipt;
    };
    auto acknowledgeRelease=[&](const std::string& id,uint64_t epoch){
        auto receipt=releaseNativeControl(epoch);
        if(host)send({{"type","control-released"},{"handoffId",id},{"controlEpoch",epoch},{"nativeGeneration",receipt.nativeGeneration},
            {"epochFenced",receipt.epochFenced},{"keysReleased",receipt.keysReleased},{"buttonsReleased",receipt.buttonsReleased},{"osLeaseReleased",receipt.osLeaseReleased}});
    };
    auto configurePeer=[&] {
        if(peer || !format.is_object())return;
        diagnoseStage("peer-create",[&]{peer=std::make_unique<Peer>(signaling,config,approval,format.at("profile").get<std::string>(),recoveringTransport,session.resumeRoutes,
            recoveringTransport && session.preferRelayOnce && session.resumeRoutes==0
#ifdef NOVA_ROUTE_CHECK
            ,session.routeTrial
#endif
        );});
        if(recoveringTransport)++session.resumeRoutes;
        // New ICE peer, new counters and clock samples.
        silence=RelaySilence{};
        lastPing=lastClock=0;
        rtt=uncertainty=NAN;
        clockOffset=0;
        peer->state->window=window; // cursor frames refresh the viewer HWND
        audit.sample("after_peer_creation");
        if(peer->impairment)peer->impairment->notAfterUs=authorizationUntil;
        if(host)peer->pc->setLocalDescription(rtc::Description::Type::Offer);
    };
    DelayReservoir delaySamples;
    std::vector<double> sleepSamples;
    auto pauseInput=[&]{if(peer){peer->audio.reset();peer->state->inputAuthorized=false;peer->state->inboundInput.clear();}remoteInput.disable();resetViewerInput();resetViewerCursor();};
    auto suspendVideo=[&](const char* source,bool preferBackup=true){
        if(preferBackup && verified && selectedDirect && peer && peer->state->hasTurnBackup)session.preferRelayOnce=true;
        pauseInput();
        session.retry=true;
        session.transition(SessionState::Suspended);
        transportTiming("local-suspend");
        publishDesktop({{"type","interruption"},{"source",source}});
        try{send({{"type","suspend"}});}
        catch(const std::exception&){if(signaling.open)throw;}
    };
    while(!stop && signaling.open) {
        if(host && registered && !peer && pending.empty() && approval.is_null()){
            if(auto cmd=ui.roleInvitations.pop();cmd && cmd->value("type",std::string{})=="role-join" && microseconds()>joinDeadline)joinReverse(*cmd);
        }
        if(sharedInput && !sharedInput->healthy())throw std::runtime_error("Concurrent input cleanup unverified; close sharing and review Host");
        while(true) {
            std::optional<Json> message;
            if(pendingLeaseApproval.is_null() && !deferredLeaseMedia.empty()){message=std::move(deferredLeaseMedia.front());deferredLeaseMedia.pop_front();}
            else message=signaling.messages.pop();
            if(!message)break;
            auto& m=*message;std::string type=m.at("type");
            if(type=="role-join-ready"){
                if(reverseReady.empty() || m.at("inviteId")!=reverseReady || m.at("sessionId")!=approval.at("sessionId") ||
                   m.at("nonce")!=approval.at("nonce") || m.at("role")!=(host?"viewer":"host") || microseconds()>=authorizationUntil)continue;
                auto id=approval.at(host?"viewerId":"hostId").get<std::string>();
                if(id.size()!=26 || !controlHex(id.substr(0,24),24))continue;
                reverseReady.clear();
                publishDesktop({{"type","role-join-ready"},{"sessionId",m.at("sessionId")},{"inviteId",m.at("inviteId")},
                    {"ticket",m.at("ticket")},{"peer",id.substr(0,24)},{"expires",m.at("expires")}});
                continue;
            }
            if(type=="role-request"){
                if(!host || peer || !pending.empty() || reverseJoin.is_null() || microseconds()>=joinDeadline ||
                   m.at("previousSessionId")!=reverseJoin.at("sessionId") || m.at("inviteId")!=reverseJoin.at("inviteId") ||
                   m.at("viewerId")!=reverseJoin.at("peer").get<std::string>()+"_v")continue;
                reversePeer=m.at("viewerId");pending=m.at("sessionId");
                reverseInvitation=reverseJoin.at("inviteId");
                reverseJoin=nullptr;
                ui.autoDecide(pending,"view-control",m.value("chatAllowed",false),m.value("renewableAvailable",false));
                continue;
            }
            if(type=="role-release"){
                if(!host || !peer || !verified || !roleEpoch || permission!="view-control" ||
                   locallyAcceptedInvite.empty() || m.at("inviteId")!=locallyAcceptedInvite ||
                   m.at("sessionId")!=approval.at("sessionId") || m.at("nonce")!=approval.at("nonce") ||
                   microseconds()>=authorizationUntil)continue;
                auto fence=[&]{peer->state->inputAuthorized=false;peer->state->inboundInput.clear();return true;};
                ControlReleaseReceipt receipt;
                if(sharedInput && sharedInput->owns())receipt=releaseController(remoteInput,*sharedInput,fence);
                else if(!sharedInput && hostLease && hostLease->owns())receipt=releaseController(remoteInput,*hostLease,fence);
                else fence();
                if(sharedInput && receipt.complete()){
                    receipt.osLeaseReleased=sharedInput->healthy() && remoteInput.setInjector({});
                    if(receipt.osLeaseReleased)sharedInput.reset();
                }
                publishPermission("view-only");
                roleEpoch=0;
                send({{"type","role-released"},{"inviteId",locallyAcceptedInvite},{"nativeGeneration",receipt.nativeGeneration},
                      {"epochFenced",receipt.epochFenced},{"keysReleased",receipt.keysReleased},{"buttonsReleased",receipt.buttonsReleased},{"osLeaseReleased",receipt.osLeaseReleased}});
                if(receipt.complete())reverseReady=locallyAcceptedInvite;
                locallyAcceptedInvite.clear();
                continue;
            }
            if(type=="role-invited" || type=="role-invite-result"){
                if(!roleEpoch || !verified || permission!="view-control" || microseconds()>=authorizationUntil ||
                   m.at("sessionId")!=approval.at("sessionId") || m.at("nonce")!=approval.at("nonce"))continue;
                auto id=m.at("inviteId").get<std::string>();
                if(!controlHex(id,32))continue;
                if(type=="role-invited"){
                    locallyAcceptedInvite.clear();
                    hostInvited=m.value("hostInvited",false);
                    if(hostInvited && !approval.value("hostRoleInvite",false))continue;
                    currentInvite=id;
                    if(host==hostInvited && microseconds()<localInviteUntil)locallyAcceptedInvite=id;
                    localInviteUntil=0;
                    publishDesktop({{"type",type},{"roleEpoch",roleEpoch},{"inviteId",id},{"expires",m.at("expires")},{"hostInvited",hostInvited}});
                }else if(currentInvite==id){
                    currentInvite.clear();
                    if(!host && m.at("accepted")==true){
                        if(locallyAcceptedInvite!=id)continue;
                        reverseReady=id;
                        peer->state->inputAuthorized=false;
                        resetViewerInput();
                        publishPermission("view-only");
                    }
                    if(m.at("accepted")!=true)locallyAcceptedInvite.clear();
                    publishDesktop({{"type",type},{"roleEpoch",roleEpoch},{"inviteId",id},{"accepted",m.at("accepted")}});
                }
                continue;
            }
            if(type=="control-revoke" || type=="control-prepare" || type=="control-commit" || type=="control-status" || type=="control-requested"){
                if(!controlAvailable() || !peer || !verified || m.at("sessionId")!=approval.at("sessionId") || m.at("nonce")!=approval.at("nonce"))throw std::runtime_error("Unbound control message");
                auto epoch=[&]{if(!m.contains("controlEpoch") || !m.at("controlEpoch").is_number_unsigned())throw std::runtime_error("Invalid control epoch");auto value=m.at("controlEpoch").get<uint64_t>();if(!value || value>INT64_MAX)throw std::runtime_error("Invalid control epoch");return value;};
                auto id=[&]{auto value=m.at("handoffId").get<std::string>();if(!controlHex(value,32))throw std::runtime_error("Invalid control transaction");return value;};
                if(type=="control-revoke"){
                    const auto next=epoch();const auto transaction=id();if(next<peer->state->controlScope.epoch())continue;
                    controlBusy=true;publishControl("releasing");acknowledgeRelease(transaction,next);preparedControl.reset();pendingControlIntent.clear();controlUntil=0;continue;
                }
                if(type=="control-requested"){controlRequested=m.at("requested").get<bool>();publishControl("requested");continue;}
                if(type=="control-status"){
                    const auto stage=m.at("stage").get<std::string>();
                    if(stage=="blocked"){
                        controlBlocked=true;controlBusy=true;
                        // Stop locally now, but acknowledge only the server's
                        // bound revoke. An eager ACK here could race the revoke
                        // already queued by ReportBlockedControl and duplicate
                        // a completed cleanup transaction.
                        if(preparedControl){releaseNativeControl(preparedControl->epoch);preparedControl.reset();}
                        else if(permission=="view-control")releaseNativeControl(0);
                        pendingControlIntent.clear();controlUntil=0;publishControl("blocked");continue;
                    }
                    if(stage!="busy" && stage!="stale" && stage!="unchanged" && stage!="unsupported-controller" && stage!="view-only")throw std::runtime_error("Unknown control status");
                    if(preparedControl){auto current=*preparedControl;releaseNativeControl(current.epoch);preparedControl.reset();}
                    pendingControlIntent.clear();controlUntil=0;controlBusy=false;
                    if(stage=="view-only")controlBlocked=false;
                    publishControl(stage.c_str());continue;
                }
                const auto next=epoch();const auto transaction=id();
                if(type=="control-prepare"){
                    if(!host || microseconds()>=authorizationUntil)throw std::runtime_error("Invalid target preparation");
                    const auto intent=m.at("intentId").get<std::string>(),token=m.at("controlToken").get<std::string>();
                    bool ready=false;
                    if(preparedControl){
                        if(preparedControl->id!=transaction || preparedControl->epoch!=next || preparedControl->token!=token || preparedControl->intent!=intent)throw std::runtime_error("Conflicting control preparation");
                        ready=hostLease && hostLease->owns();
                    }else if(!pendingControlIntent.empty() && intent==pendingControlIntent && controlUntil>microseconds() && controlHex(token,64) && next>peer->state->controlScope.epoch() && permission=="view-only" && hostLease && hostMedia){
                        peer->state->inputAuthorized=false;peer->state->controlScope.disable();
                        if(remoteInput.disable())ready=hostLease->acquire();
                        if(ready)preparedControl=PreparedControl{transaction,token,intent,next};
                    }
                    send({{"type","control-ready"},{"handoffId",transaction},{"controlEpoch",next},{"nativeLeaseReady",ready}});continue;
                }
                const auto granted=m.at("permission").get<std::string>();
                if(granted=="view-control"){
                    const auto token=m.at("controlToken").get<std::string>();
                    if(microseconds()>=authorizationUntil || !controlHex(token,64))throw std::runtime_error("Expired live control grant");
                    if(host && (!preparedControl || preparedControl->id!=transaction || preparedControl->epoch!=next || preparedControl->token!=token || preparedControl->intent!=m.at("intentId").get<std::string>() || preparedControl->intent!=pendingControlIntent || !hostLease || !hostLease->owns() || !hostMedia))throw std::runtime_error("Live grant exceeds local Host intent");
                    peer->state->controlScope.commit(token,next);
                    if(host)remoteInput.configure(hostMedia->desktop(),true);
                    peer->state->inputAuthorized=true;peer->state->inputExpiresUs=authorizationUntil;
                    approval["controlToken"]=token;approval["controlEpoch"]=next;session.grant["controlToken"]=token;session.grant["controlEpoch"]=next;
                    publishPermission(granted);
                }else if(granted=="view-only"){
                    if(!m.at("controlToken").get<std::string>().empty())throw std::runtime_error("View-only control token rejected");
                    if(next<peer->state->controlScope.epoch())continue;
                    releaseNativeControl(next);
                }else throw std::runtime_error("Invalid live control permission");
                preparedControl.reset();pendingControlIntent.clear();controlUntil=0;controlBusy=controlBlocked=controlRequested=false;publishControl(granted=="view-control"?"controlling":"view-only");continue;
            }
            if(type=="lease-challenge" || type=="lease-advanced" || (type=="lease-confirmed" && confirmStream)){
                if(!verified || !peer || session.revoked || !session.lease.renewable() ||
                   !signaling.open || stop || microseconds()>=authorizationUntil ||
                   m.at("sessionId")!=approval.at("sessionId") || m.at("nonce")!=approval.at("nonce") ||
                   !m.at("leaseGeneration").is_number_unsigned())continue;
                const auto gen=m.at("leaseGeneration").get<uint64_t>();
                if(type=="lease-challenge"){
                    if(proofStarted || gen!=session.lease.generation() || !controlHex(m.at("challenge").get<std::string>(),64))continue;
                    if(proofWorker.valid() && proofWorker.wait_for(std::chrono::seconds(0))!=std::future_status::ready)continue;
                    try{
                        proofWorker=std::async(std::launch::async,[cfg=Json(config),request=Json(m)]{
                            try{
                                Signaling proof(cfg,nullptr,&request);
                                const auto deadline=microseconds()+2000000;
                                while(proof.open && microseconds()<deadline)Sleep(10);
                            }catch(const std::exception&){ /* server falls back to authenticated resume */ }
                        });
                        proofStarted=true;
                    }catch(const std::system_error&){ /* no local extension without confirmation */ }
                    continue;
                }
                if(!proofStarted || gen!=session.lease.generation()+1)continue;
                if(type=="lease-advanced"){
                    if(!confirmStream){
                        streamRequest=microseconds();
                        send({{"type","lease-confirm"}});
                        confirmStream=true;
                    }
                    continue;
                }
                const auto previous=authorizationUntil;
                authorizationUntil=session.lease.accept(true,gen,true,streamRequest,microseconds(),m.at("validForMs").get<int64_t>());
                activeUntil=authorizationUntil;
                peer->state->inputExpiresUs=authorizationUntil;
                if(peer->impairment)peer->impairment->notAfterUs=authorizationUntil;
                chatBridge.renew(peer->state->chatEpoch.load(),previous,authorizationUntil);
                fileBridge.renew(peer->state->fileEpoch.load(),previous,authorizationUntil);
                approval["leaseGeneration"]=session.grant["leaseGeneration"]=gen;
                renewalSent=proofStarted=confirmStream=false;
                transportTiming("renewed");
                publishDesktop({{"type","lease-progress"},{"stage","granted"},{"renewable",true},{"generation",gen}});
                publishDesktop({{"type","authorization-window"},{"remainingMs",std::max<int64_t>(0,(authorizationUntil-microseconds())/1000)}});
                continue;
            }
            bool leaseConfirmed=false;
            if(type=="lease-confirmed"){
                if(pendingLeaseApproval.is_null() || m.at("sessionId")!=pendingLeaseApproval.at("sessionId") || m.at("nonce")!=pendingLeaseApproval.at("nonce") || m.at("leaseGeneration")!=pendingLeaseApproval.at("leaseGeneration"))throw std::runtime_error("Unbound lease confirmation");
                pendingLeaseApproval["validForMs"]=m.at("validForMs");m=std::move(pendingLeaseApproval);pendingLeaseApproval=Json{};type="approved";leaseConfirmed=true;confirmUntil=0;
            }
            if(type=="approved" && m.value("renewable",false) && !leaseConfirmed){
                if(!pendingLeaseApproval.is_null() || m.at("sessionId")!=pending || (host?m.at("hostId"):m.at("viewerId"))!=config.at("deviceId"))throw std::runtime_error("Unbound renewable approval");
                pendingLeaseApproval=m;authorizationRequest=microseconds();confirmUntil=authorizationRequest+5000000;
                signaling.send({{"type","lease-confirm"},{"sessionId",m.at("sessionId")},{"nonce",m.at("nonce")}});continue;
            }
            // A fast Host may send format/offer/ICE before the Viewer's lease
            // confirmation arrives. Preserve bounded authenticated ordering.
            if(!pendingLeaseApproval.is_null() && (type=="format" || type=="sdp" || type=="ice")){
                if(m.at("sessionId")!=pendingLeaseApproval.at("sessionId") || m.at("nonce")!=pendingLeaseApproval.at("nonce") || deferredLeaseMedia.size()>=132)throw std::runtime_error("Deferred lease negotiation rejected");
                deferredLeaseMedia.push_back(std::move(m));continue;
            }
            if(type=="registered") {
                if(m.at("deviceId")!=config.at("deviceId") || m.at("role")!=config.at("role"))throw std::runtime_error("Registration identity mismatch");
                passwordAccessSupported=config.value("passwordAccessProtocol",0)==1 && m.value("passwordAccessProtocol",0)==1;
                if(config.at("role")=="host")publishDesktop({{"type","host-capacity"},{"capacity",m.value("hostPoolCapacity",1)},{"passwordAccessSupported",passwordAccessSupported},{"concurrentControl",m.value("concurrentInputProtocol",0)==1 && config.value("concurrentInputProtocol",0)==1}});
                heartbeat=microseconds();registered=true;std::cout<<"AUTHENTICATED device="<<config.at("deviceId")<<" role="<<config.at("role")<<'\n';
                if(host && hostLease && config.value("controlHandoffProtocol",0)==1 && m.contains("controlRecoveryChallenge") && m.at("controlRecoveryChallenge").is_string()){
                    const auto challenge=m.at("controlRecoveryChallenge").get<std::string>();if(!controlHex(challenge,64))throw std::runtime_error("Invalid control recovery challenge");
                    bool clean=false;try{if(hostLease->acquire())clean=releaseController(remoteInput,*hostLease,[]{return true;}).complete();}catch(const std::exception&){}
                    signaling.send({{"type","control-recovered"},{"challenge",challenge},{"nativeMutexBarrier",clean}});
                }
                if(stayOnline && session.grant.is_null())session.attempts=0;
                session.transition(SessionState::AwaitingApproval);
                authorizationRequest=microseconds();
                if(!session.grant.is_null()) {
                    pending=session.grant.at("sessionId");
                    signaling.send({{"type","resume"},{"sessionId",session.grant.at("sessionId")},{"nonce",session.grant.at("nonce")}});
                }else if(!host && config.contains("reverseJoin"))joinReverse(config.at("reverseJoin"));
                else if(!host){Json request={{"type","request"},{"hostId",config.at("hostId")}};if(config.contains("sessionPassword")){request["password"]=config.at("sessionPassword");request["pairResultProtocol"]=1;request["pairReason"]=true;}if(config.contains("performanceMode"))request["performanceMode"]=config.at("performanceMode");signaling.send(request);}
            } else if(type=="pair-rejected" && !host && registered && pending.empty() &&
                      session.grant.is_null() && config.contains("sessionPassword") && !config.contains("reverseJoin")){
                const auto reason=m.value("reason",std::string{});
                if(reason=="incorrect")throw std::runtime_error("Incorrect session password");
                if(reason=="expired")throw std::runtime_error("Expired session password");
                if(reason=="cooldown")throw std::runtime_error("Session password cooldown");
                throw std::runtime_error("Session password rejected");
            } else if(type=="pending") {
                if(!host && config.contains("reverseJoin") && (reverseJoin.is_null() || microseconds()>=joinDeadline ||
                    m.value("previousSessionId",std::string{})!=reverseJoin.at("sessionId").get<std::string>() || m.at("hostId")!=config.at("hostId")))
                    throw std::runtime_error("Reverse session request mismatch");
                pending=m.at("sessionId");std::cout<<"SESSION_PENDING no media/capture permitted\n";
            }
            else if(type=="request") {pending=m.at("sessionId");if(m.contains("performanceMode") && m.at("performanceMode").is_string()){requested.profile=wide(m.at("performanceMode").get<std::string>());parseProfile(requested.profile);requested.widthExplicit=false;requested.heightExplicit=false;}auto displayViewer=m.at("viewerId").get<std::string>();if(m.contains("viewerPublicId") && m.at("viewerPublicId").is_string()){const auto alias=m.at("viewerPublicId").get<std::string>();if(alias.size()==8 && alias[0]!='0' && alias.find_first_not_of("0123456789")==std::string::npos)displayViewer=alias;}pendingRenewable=m.value("renewableAvailable",false);pendingAutoApproved=passwordAccessSupported && config.value("passwordAccessEnabled",false) && m.value("passwordAccessAuthorized",false);if(pendingAutoApproved){ui.autoDecide(pending,"view-control",true,pendingRenewable);std::cout<<"HOST_AUTO_APPROVE viewer="<<m.at("viewerId")<<" capture_frames=0\n";}else if(config.value("passwordAccessOnly",false) || (passwordAccessSupported && config.value("passwordAccessEnabled",false))){
                    // The owner chose password access. A request without the per-request proof
                    // cannot open a consent dialog or inherit a previous grant.
                    if(!ui.decisions.push({pending,false,"view-only",false,false}))throw std::runtime_error("Host decision queue full");
                }else{ui.request(window,pending,displayViewer,pendingRenewable,false);std::cout<<"HOST_APPROVAL_REQUIRED viewer="<<m.at("viewerId")<<" capture_frames=0\n";}}
            else if(type=="control-unavailable") {
                if(!host || m.at("sessionId")!=pending)throw std::runtime_error("Unbound controller denial");
                if(pendingAutoApproved)ui.autoDecide(pending,"view-only",true,pendingRenewable);else ui.retryDecision(pending);
                publishDesktop({{"type","control-unavailable"}});
            }
            else if(type=="approved") {
                auto granted=m.at("permission").get<std::string>();
                if((!reversePeer.empty() && m.at("viewerId")!=reversePeer) || (!host && config.contains("reverseJoin") && m.at("hostId")!=config.at("hostId")))throw std::runtime_error("Reverse session peer mismatch");
                if((granted!="view-only" && granted!="view-control") || m.at("sessionId")!=pending || (host?m.at("hostId"):m.at("viewerId"))!=config.at("deviceId"))throw std::runtime_error("Approved session identity mismatch");
                permission=granted;
                const bool concurrent=m.value("concurrentControl",false);
                if(concurrent && (granted!="view-control" || config.value("concurrentInputProtocol",0)!=1 || m.value("controlHandoff",false)))throw std::runtime_error("Unnegotiated concurrent control");
                if(!session.grant.is_null() && concurrent!=session.grant.value("concurrentControl",false))throw std::runtime_error("Concurrent control mode changed on resume");
                if(!session.grant.is_null() && (m.at("hostId")!=session.grant.at("hostId") || m.at("viewerId")!=session.grant.at("viewerId") || m.at("nonce")==session.grant.at("nonce")))throw std::runtime_error("Invalid resumed authorization generation");
                const bool resumed=!session.grant.is_null();
                if(host && !resumed && (!localDecision || !hostConsentAllows(localDecision->approve,localDecision->permission=="view-control",localDecision->chatAllowed,localDecision->renewable,granted=="view-control",m.value("chatAllowed",false),m.value("renewable",false))))throw std::runtime_error("Grant exceeds local Host consent");
                const bool safeControlDowngrade=resumed && m.value("controlHandoff",false) && session.grant.value("controlHandoff",false) && session.grant.at("permission")=="view-control" && m.at("permission")=="view-only";
                if(resumed && ((!safeControlDowngrade && m.at("permission")!=session.grant.at("permission")) || m.value("chatAllowed",false)!=session.grant.value("chatAllowed",false)))throw std::runtime_error("Resumed permission changed");
                auto generation=m.value("leaseGeneration",Json(uint64_t{0}));if(!generation.is_number_unsigned())throw std::runtime_error("Lease generation rejected");
                auto previousGeneration=session.lease.generation();
                authorizationUntil=session.lease.accept(m.value("renewable",false),generation.get<uint64_t>(),resumed,authorizationRequest,microseconds(),m.at("validForMs").get<int64_t>());
#ifdef NOVA_ROUTE_CHECK
                session.routeTrial.grant(m,resumed,host);
#endif
                if(session.lease.renewable()){session.deadline=0;if(resumed && generation.get<uint64_t>()>previousGeneration)++session.generation;}
                if(!host && !resumed && config.contains("reverseJoin"))reverseInvitation=config.at("reverseJoin").at("inviteId");
                session.grant=m;session.transition(SessionState::Negotiating);
                publishDesktop({{"type","lease-progress"},{"stage","granted"},{"renewable",session.lease.renewable()},{"generation",session.lease.generation()}});
                if(microseconds()>=authorizationUntil)throw std::runtime_error("Authorization expired before media initialization");
                publishDesktop({{"type","authorization-window"},{"remainingMs",std::max<int64_t>(0,(authorizationUntil-microseconds())/1000)}});
                // A fresh approved resume rebuilds ICE even when it also advances
                // the lease. In-place lease confirmations above never rebuild ICE.
                recoveringTransport=resumed;
                approval=m;ui.request(window,"","");connectionStarted=microseconds();negotiationUntil=connectionStarted+30000000;
                turnEstimateMs=-1;
                if(auto ttl=m.find("turnEstimateMs");ttl!=m.end() && ttl->is_number_unsigned() && ttl->get<uint64_t>()<=172800000)
                    turnEstimateMs=ttl->get<int64_t>();
                transportTiming(resumed?"resume":"initial");
                std::cout<<"SESSION_APPROVED permission="<<permission<<'\n';
                if(host) {
                    if(concurrent){
                        if(config.value("hostPoolProtocol",0)!=1 || !hostLease)throw std::runtime_error("Concurrent input requires isolated host slots");
                        sharedInput=std::make_shared<SharedHostInput>(config.at("deviceId").get<std::string>(),config.at("hostSlot").get<unsigned>());
                        if(!sharedInput->acquire() || !remoteInput.setInjector(sharedInput->injector()))throw std::runtime_error("Concurrent input ownership unavailable");
                    }else if(permission=="view-control" && hostLease && !hostLease->acquire())throw std::runtime_error("Another viewer owns host control");
                    publishPermission(permission);
                    displays=attachedDisplays();
                    if(!resumed)session.selectedOutput.clear();
                    displayIndex=resolveDisplay(displays,session.selectedOutput,requested.output);
                    auto captureOptions=requested;
                    captureOptions.output=displayIndex;
                    auto initialization=microseconds();diagnoseStage("host-initialize",[&]{
                        try{hostMedia=std::make_unique<HostMedia>(captureOptions,config.value("diagnosticGpuTiming",false));}
                        catch(const std::exception&){
                            if(displayIndex==requested.output || stop || microseconds()>=authorizationUntil)throw;
                            session.selectedOutput.clear();displayIndex=requested.output;
                            hostMedia=std::make_unique<HostMedia>(requested,config.value("diagnosticGpuTiming",false));
                        }
                    });
                    hostBitrateCeiling=hostMedia->options.bitrate;
                    std::cout<<"STARTUP host_capture_encoder_init_ms="<<(microseconds()-initialization)/1000.0<<'\n';
                    audit.sample("after_host_media_creation");
                    auto until=std::min(microseconds()+3000000,authorizationUntil);while(hostMedia->profile().empty() && !stop){if(microseconds()>until)throw std::runtime_error("No authorized SPS/PPS before negotiation deadline");diagnoseStage("host-first-frame",[&]{hostMedia->next(stop);});}
                    format={{"type","format"},{"width",hostMedia->options.width},{"height",hostMedia->options.height},{"fps",hostMedia->options.fps},{"profile",hostMedia->profile()}};
                    std::cout<<"HOST_MEDIA_FORMAT "<<hostMedia->options.width<<'x'<<hostMedia->options.height<<" target_fps="<<hostMedia->options.fps<<" profile-level-id="<<hostMedia->profile()<<" hardware_encoder_mft="<<hostMedia->hardware<<'\n';
                    const RECT display=hostMedia->desktop();
                    Json codecInfo={{"type","codec"},{"hardwareMft",hostMedia->hardware},
                        {"width",hostMedia->options.width},{"height",hostMedia->options.height},
                        {"desktopWidth",display.right-display.left},{"desktopHeight",display.bottom-display.top},
#ifdef NOVA_WIN7
                        {"systemDpi",win7::systemDpi()},{"perMonitor",false}};
#else
                        {"systemDpi",GetDpiForSystem()},
                        {"perMonitor",GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext())==DPI_AWARENESS_PER_MONITOR_AWARE}};
#endif
                    MONITORINFOEXW monitor{};monitor.cbSize=sizeof(monitor);
                    DEVMODEW mode{};mode.dmSize=sizeof(mode);
                    if(GetMonitorInfoW(MonitorFromRect(&display,MONITOR_DEFAULTTONULL),&monitor) &&
                       EnumDisplaySettingsW(monitor.szDevice,ENUM_CURRENT_SETTINGS,&mode)){
                        codecInfo["physicalMatch"]=display.left==mode.dmPosition.x && display.top==mode.dmPosition.y &&
                            DWORD(display.right-display.left)==mode.dmPelsWidth && DWORD(display.bottom-display.top)==mode.dmPelsHeight;
                    }
                    publishDesktop(std::move(codecInfo));
                    remoteInput.configure(hostMedia->desktop(),permission=="view-control");
                    send(format);configurePeer();
                }else publishPermission(permission);
            } else if(type=="ended") {
                if(peer)peer->audio.reset();
                remoteInput.disable();resetViewerInput();resetViewerCursor();
                const auto reason=m.at("reason").get<std::string>();
                std::cout<<"SESSION_ENDED reason="<<reason<<'\n';
                publishDesktop({{"type","session-ended"},{"reason",reason}});
                ui.request(window,"","");
                // A normal host session end returns to listening in the same
                // process: this attempt's peer/capture/encoder is destroyed, the
                // signaling socket re-registers, and no PIN/activation is used.
                // Authorization failures still terminate and require activation.
                const bool cleanEnd=reason=="role-change-released" || reason=="peer-disconnected" || reason=="signaling-disconnected" || reason=="expired" || reason=="run-duration-reached" || reason=="denied" || reason=="relay-unavailable" || reason=="reconnect-timeout";
                const bool hadSession=peer || !session.grant.is_null();
                if(stayOnline && cleanEnd && hadSession) {
                    restartListening();session.retry=true;ended=true;break;
                }
                if(!host || peer || !session.grant.is_null()){session.terminate();ended=true;break;}
                pending.clear();
            } else if(type=="suspended") {
                if(session.grant.is_null() || m.at("sessionId")!=session.grant.at("sessionId") || m.at("nonce")!=session.grant.at("nonce"))throw std::runtime_error("Unbound suspension");
                controlCommands.disable();if(peer)peer->audio.reset();remoteInput.disable();resetViewerInput();resetViewerCursor();
                transportTiming("suspended");
                Json notice={{"type","interruption"},{"source","server-suspended"}};
                if(auto why=m.find("suspendCause");why!=m.end() && why->is_string()){
                    const auto& code=why->get_ref<const std::string&>();
                    if(code=="host-request" || code=="viewer-request" || code=="host-signal-lost" ||
                       code=="viewer-signal-lost" || code=="renewal-reconnect" || code=="renewal-proof-timeout" ||
                       code=="relay-rotation" || code=="relay-cancelled")notice["suspendCause"]=code;
                }
                publishDesktop(notice);
#ifdef NOVA_ROUTE_CHECK
                session.routeTrial.suspended(host,m.value("suspendCause",""));
#endif
                session.retry=true;session.transition(SessionState::Suspended);ended=true;break;
            } else {
                if(approval.is_null() || m.at("sessionId")!=approval.at("sessionId") || m.at("nonce")!=approval.at("nonce"))throw std::runtime_error("Unbound signaling envelope");
                if(type=="format") {
                    if(host)throw std::runtime_error("Unexpected remote format");format=m;configurePeer();
                    Options options=requested;options.width=m.at("width");options.height=m.at("height");options.fps=m.at("fps");validateMediaFormat(options);auto initialization=microseconds();diagnoseStage("viewer-initialize",[&]{viewerMedia=std::make_unique<ViewerMedia>(window,options);});
                    viewerSourceWidth=options.width;viewerSourceHeight=options.height;
                    publishDesktop({{"type","codec"},{"decode",true},{"width",options.width},{"height",options.height}});
                    std::cout<<"STARTUP viewer_decoder_renderer_init_ms="<<(microseconds()-initialization)/1000.0<<'\n';
                    audit.sample("after_viewer_media_creation");
                } else if(type=="sdp") {
                    if(!peer)throw std::runtime_error("Description before codec format");
                    rtc::Description description(m.at("sdp").get<std::string>(),m.at("kind").get<std::string>());
                    if(!description.fingerprint() || description.fingerprint()->algorithm!=rtc::CertificateFingerprint::Algorithm::Sha256)throw std::runtime_error("SHA256 peer fingerprint required");
                    peer->pc->setRemoteDescription(description);
                    for(auto& candidate:candidates){
                        peer->pc->addRemoteCandidate(rtc::Candidate(candidate.at("candidate"),candidate.at("mid")));
                        peer->resumeProgress.candidate();
                    }
                    candidates.clear();
                    if(!host)peer->pc->setLocalDescription(rtc::Description::Type::Answer);
                } else if(type=="ice") {
                    if(peer && peer->pc->remoteDescription()){
                        peer->pc->addRemoteCandidate(rtc::Candidate(m.at("candidate"),m.at("mid")));
                        peer->resumeProgress.candidate();
                    }
                    else {if(candidates.size()>=64)throw std::runtime_error("ICE queue limit");candidates.push_back(m);}
                }
            }
        }
        if(ended)break;
        if(auto decision=ui.decisions.pop();decision && decision->session==pending && host){localDecision=*decision;authorizationRequest=microseconds();Json reply={{"type",decision->approve?"approve":"deny"},{"sessionId",decision->session}};if(decision->approve){reply["permission"]=decision->permission;reply["chatAllowed"]=decision->chatAllowed;reply["renewable"]=decision->renewable;}signaling.send(reply);publishDesktop({{"type","consent-progress"},{"stage","signaling-sent"},{"approved",decision->approve},{"control",decision->permission=="view-control"}});}
        auto now=microseconds();
        bool frameDequeued=false, timingChanged=false;
        if(controlUntil && now>=controlUntil){
            controlBusy=controlBlocked=true;controlCommands.disable();
            if(preparedControl){releaseNativeControl(preparedControl->epoch);preparedControl.reset();}
            pendingControlIntent.clear();controlUntil=0;publishControl("blocked");
        }
        for(int work=0;work<4;++work){
            auto command=controlCommands.pop();if(!command)break;
            if(command->ownerEpoch!=controlCommands.epoch() || !controlAvailable() || !verified || controlBusy || controlBlocked || !peer || peerBrokenSince || !peer->state->connected || peer->state->failed || peer->state->closed || now>=authorizationUntil)continue;
            if(!host && command->action==ControlAction::Request){
                send({{"type","control-request"}});controlRequested=true;publishControl("requested");
            }else if(host && command->action!=ControlAction::Request){
                if(session.controlIntentSequence>=INT64_MAX)throw std::runtime_error("Control intent sequence exhausted");
                pendingControlIntent=controlIntent();++session.controlIntentSequence;
                controlBusy=true;controlUntil=now+8000000;publishControl("waiting");
                send({{"type","control-select"},{"action",command->action==ControlAction::Grant?"grant":"revoke"},{"intentId",pendingControlIntent},{"intentSequence",session.controlIntentSequence}});
            }
        }
        if(confirmUntil && now>=confirmUntil)throw std::runtime_error("Lease confirmation timeout");
        if(verified && host && session.lease.renewDue(now) && !renewalSent){send({{"type","renew"}});renewalSent=true;publishDesktop({{"type","lease-progress"},{"stage","renewal-requested"},{"renewable",true},{"generation",session.lease.generation()}});}
        if(authorizationUntil && now>=authorizationUntil){remoteInput.disable();resetViewerInput();resetViewerCursor();publishDesktop({{"type","session-ended"},{"reason","expired"}});
            if(stayOnline){restartListening();std::cout<<"AUTHORIZATION_EXPIRED media stopped; listening\n";break;}
            session.terminate();std::cout<<"AUTHORIZATION_EXPIRED media stopped\n";break;}
        if(session.recoveryUntil && now>=session.recoveryUntil)throw std::runtime_error("Reconnect window expired");
        if(!registered && now-began>10000000){
            if(!session.canRetryRegistration(stayOnline))throw std::runtime_error("Authentication timeout");
            publishDesktop({{"type","interruption"},{"source","registration-timeout"},{"nativeQpcUs",now}});
            session.retry=true;break;
        }
        const auto listenSeconds=host && requested.listenSeconds?requested.listenSeconds:requested.seconds;
        if(!peer && now-began>int64_t(listenSeconds+35)*1000000)break;
        const bool idleListener=stayOnline && !peer && pending.empty() && approval.is_null() && !verified;
        const auto heartbeatAge=now-std::max<int64_t>(heartbeat,signaling.lastHeartbeatUs.load());
        if(registered && session.heartbeatExpired(heartbeatAge,idleListener)){
            pauseInput();
            session.retry=session.canRetryRegistration(stayOnline);
            transportTiming("signal-lost");
            publishDesktop({{"type","interruption"},{"source","signaling-lease"},{"heartbeatGapMs",heartbeatAge/1000},{"idleListener",idleListener},{"nativeQpcUs",now}});
            signaling.interrupt();
            break;
        }
        if(peer) {
            const auto state=peer->pc->state();const auto ice=peer->pc->iceState();const auto gathering=peer->pc->gatheringState();
            const auto types=peer->state->localCandidateTypes.load();
            const auto snapshot=static_cast<unsigned>(state)|(static_cast<unsigned>(ice)<<4)|(static_cast<unsigned>(gathering)<<8)|(types<<12);
            if(!reportedProgress || *reportedProgress!=snapshot) {
                std::ostringstream peerText,iceText,gatherText;peerText<<state;iceText<<ice;gatherText<<gathering;
                publishDesktop({{"type","connection-progress"},{"peerState",peerText.str()},{"iceState",iceText.str()},{"gatheringState",gatherText.str()},{"localCandidateTypes",types}});
                reportedProgress=snapshot;
            }
        }
        if(peer && (peerBrokenSince || peer->state->failed || peer->state->closed || (peer->impairment && peer->impairment->failed))) {
            if(!peerBrokenSince && verified && selectedDirect && peer->state->hasTurnBackup)session.preferRelayOnce=true;
            if(!peerBrokenSince){peer->audio.reset();peerBrokenSince=now;remoteInput.disable();resetViewerInput();resetViewerCursor();if(peer->impairment)peer->impairment->stop();transportTiming("peer-lost");publishDesktop({{"type","interruption"},{"source",peer->state->failed?"peer-failed":"peer-closed"}});session.transition(SessionState::Suspended);}
            // Pause immediately, but let an authoritative revocation beat the ICE/DTLS
            // close callback. A normal remote disconnect must not start a resume loop.
            if(now-peerBrokenSince<250000){pollWait.pause();continue;}
            session.retry=true;try{send({{"type","suspend"}});}catch(...){}std::cout<<"PEER_INTERRUPTED capture stopped; reauthorization required\n";break;}
        if(peer && !verified){
            const auto ice=peer->pc->iceState();
            const bool checking=ice==rtc::PeerConnection::IceState::Checking;
            const bool gathered=peer->pc->gatheringState()==rtc::PeerConnection::GatheringState::Complete;
            const bool empty=checking && gathered && peer->state->localCandidateTypes.load()==0;
            const bool alternateDue=peer->resumeProgress.stalled(now,peer->alternateOnRetry,checking,gathered && !empty);
            if(!empty)emptyGatheringSince=0;
            else if(!emptyGatheringSince)emptyGatheringSince=now;
            // Allow late candidate callbacks to settle before abandoning an empty gather.
            const bool stalled=emptyGatheringSince && now-emptyGatheringSince>=1000000;
            if((stalled || alternateDue || now>negotiationUntil) && checking && !stop && !ended &&
               !peer->state->connected && now<authorizationUntil && session.retryIce(now)){
                suspendVideo(stalled?"resume-ice-empty":"resume-ice-timeout");
                break;
            }
            if(now>negotiationUntil)throw std::runtime_error("WebRTC connection timeout");
        }
        if(peer && peer->state->connected && peer->track->isOpen()) {
            auto s=peer->state;
            if(roleEpoch && verified && permission=="view-control" && s->inputAuthorized && now<authorizationUntil){
                if(auto cmd=ui.roleInvitations.pop();cmd && cmd->value("roleEpoch",int64_t{0})==roleEpoch){
                    if((!host || approval.value("hostRoleInvite",false)) && cmd->at("type")=="role-invite"){
                        localInviteUntil=now+30000000;
                        send({{"type","role-invite"}});
                    }
                    if(host!=hostInvited && cmd->at("type")=="role-answer" && !currentInvite.empty() && cmd->at("inviteId")==currentInvite){
                        if(cmd->at("accepted")==true)locallyAcceptedInvite=currentInvite;
                        send({{"type","role-answer"},{"inviteId",currentInvite},{"accepted",cmd->at("accepted")}});
                    }
                }
            }
            if(verified && now-connectedAt>2000000 && session.injected<config.value("testSignalingCuts",0u)) {
                ++session.injected;session.retry=true;signaling.interrupt();std::cout<<"TEST_SIGNALING_INTERRUPTION "<<session.injected<<'\n';break;
            }
            if(!verified) {
                auto remote=peer->pc->remoteDescription();auto fingerprint=peer->pc->remoteFingerprint();
                if(!remote || !remote->fingerprint() || fingerprint.value!=remote->fingerprint()->value)throw std::runtime_error("DTLS peer fingerprint mismatch");
                verified=true;session.streamEstablished=true;session.recoveryUntil=0;session.iceRetries=0;session.resumeRoutes=0;session.preferRelayOnce=false;session.attempts=0;peer->state->inputAuthorized=permission=="view-control";peer->state->inputExpiresUs=authorizationUntil;connectedAt=now;lastFrame=now;if(session.lease.renewable()){activeUntil=authorizationUntil;}else{if(!session.deadline)session.deadline=now+int64_t(requested.seconds)*1000000;activeUntil=session.deadline;}
                if(config.value("roleInviteProtocol",0)==2 && approval.value("roleInviteProtocol",0)==2 && permission=="view-control"){
                    roleEpoch=now;
                    publishDesktop({{"type","role-invite-ready"},{"roleEpoch",roleEpoch},{"hostRoleInvite",approval.value("hostRoleInvite",false)}});
                }
                transportTiming("connected");
                publishControl(permission=="view-control"?"controlling":"view-only");
                if(approval.value("chatAllowed",false))s->chatEpoch=chatBridge.open(approval.at("sessionId").get<std::string>(),approval.at("nonce").get<std::string>(),authorizationUntil);
                if(approval.value("chatAllowed",false) && peer->fileChannel){
                    s->fileEpoch=fileBridge.open(approval.at("sessionId").get<std::string>(),approval.at("nonce").get<std::string>(),authorizationUntil,
                        [](Json value){publishDesktop(std::move(value));});
                    s->fileVerified=true;peer->attachFiles();
                }                ++session.connections;session.transition(SessionState::Streaming);
                audit.sample("after_stream_connected");
                std::cout<<"PEER_AUTHENTICATED approved-session SDP fingerprint matches DTLS; connection_ms="<<(now-connectionStarted)/1000.0<<'\n';
                rtc::Candidate local,remoteCandidate;if(peer->pc->getSelectedCandidatePair(&local,&remoteCandidate)) {
                    auto port=[](const rtc::Candidate& c){auto p=c.port();return p?std::to_string(*p):std::string("unavailable");};
                    std::cout<<"ICE_SELECTED local="<<local.type()<<" remote="<<remoteCandidate.type()<<" local_address="<<local.address().value_or("unavailable")<<" local_port="<<port(local)<<" remote_address="<<remoteCandidate.address().value_or("unavailable")<<" remote_port="<<port(remoteCandidate)<<'\n';
                    // Report the selected path only; addresses and relay credentials
                    // stay out of the desktop IPC/UI.
                    bool relayed=local.type()==rtc::Candidate::Type::Relayed || remoteCandidate.type()==rtc::Candidate::Type::Relayed;
                    selectedRelay=relayed;
                    selectedDirect=!relayed;
                    publishDesktop({{"type","connection"},{"path",relayed?"relay":"direct"},{"relay",relayed},{"localType",candidateTypeName(local.type())},{"remoteType",candidateTypeName(remoteCandidate.type())}});
                }
                if(!host){peer->track->requestKeyframe();lastPli=microseconds();peer->track->requestBitrate(receiverBitrate.target());}
            }
            if(verified) {
#ifdef NOVA_ROUTE_CHECK
                if(!stop && !session.revoked && signaling.open && now<authorizationUntil){
                    rtc::Candidate here,there;
                    const auto valid=peer->pc->getSelectedCandidatePair(&here,&there);
                    session.routeTrial.tick(host,now,connectedAt,lastShownUs,
                        valid?here.type():rtc::Candidate::Type::Unknown,valid?there.type():rtc::Candidate::Type::Unknown,
                        [&](const Json& event){return peer->diagnostic(event);},
                        mediaFrames!=0,s->reports?s->reports->count.load():0);
                }
#endif
                try{peer->updateTools(chatReady && permission=="view-control" && !peerBrokenSince && s->inputAuthorized && signaling.open &&
                    !s->chatFailed && peer->chat && peer->chat->isOpen() && now<authorizationUntil,ui.playbackEnabled.load(),now,authorizationUntil);}
                catch(const std::exception&){
                    peer->micSend.reset();peer->micReceive.reset();peer->audio.reset();
                    if(peer->toolsReady)publishDesktop({{"type","session-tool"},{"signal","closed"},{"chatEpoch",s->chatEpoch.load()}});
                    peer->toolsReady=false;
                }
                // Capability is exchanged only on this authenticated peer. Old
                // engines never advertise it and cannot receive text commits.
                if(host && permission=="view-control" && now-s->textCapabilityAt>1000000){peer->diagnostic({{"type","input-text-capability"},{"version",1}});s->textCapabilityAt=now;}
                if(!host && permission=="view-control" && !viewerLocalCursor.load() && now-s->localCursorAt>1000000){peer->diagnostic({{"type","local-cursor-capability"},{"version",1},{"shapes",1}});s->localCursorAt=now;}
                const bool ready=peer->chat && peer->chat->isOpen() && !s->chatFailed && !stop && signaling.open && microseconds()<authorizationUntil;
                const bool room=approval.value("viewerRoomProtocol",0)==2 && config.value("viewerRoomProtocol",0)==2;
                if(ready!=chatReady){chatReady=ready;if(!ready)chatBridge.close();publishDesktop({{"type","chat-state"},{"ready",ready},{"reverseInvitation",ready?reverseInvitation:std::string{}},{"viewerRoom",ready && room},{"chatEpoch",ready?s->chatEpoch.load():uint64_t{0}}});}
                if(s->chatFailed){chatBridge.close();s->chatEpoch=0;}
                if(chatReady){
                    for(int i=0;i<4;++i){auto wire=s->inboundChatWire.pop();if(!wire)break;
                        if(!chatBridge.receive(s->chatEpoch,*wire,microseconds())){s->chatFailed=true;chatBridge.close();break;}
                        // A protocol ACK is only sent after the message entered the
                        // bounded application queue, never on SCTP buffering alone.
                        if(auto ack=chatBridge.acknowledgement(s->chatEpoch))try{if(peer->chat->bufferedAmount()<16384)peer->chat->send(ack->dump());}catch(const std::exception&){s->chatFailed=true;chatBridge.close();break;}
                    }
                    // Bound work per video iteration; SCTP backpressure never blocks capture.
                    for(int i=0;i<4 && !stop && signaling.open && microseconds()<authorizationUntil && peer->chat->bufferedAmount()<16384;++i){auto outgoing=chatBridge.outgoing(s->chatEpoch);if(!outgoing)break;
                        if(outgoing->contains("roomSender") && !room){s->chatFailed=true;chatBridge.close();break;}
                        try{peer->chat->send(outgoing->dump());Json event={{"type","chat-message"},{"local",true},{"text",outgoing->at("text")},{"sequence",outgoing->at("sequence")},{"chatEpoch",s->chatEpoch.load()}};
                            if(outgoing->contains("roomSender"))event["roomSender"]=outgoing->at("roomSender");
                            publishDesktop(std::move(event));}
                        catch(const std::exception&){s->chatFailed=true;chatBridge.close();publishDesktop({{"type","chat-error"},{"code","channel-closed"},{"chatEpoch",s->chatEpoch.load()}});break;}
                    }
                    for(int i=0;i<4;++i){auto message=chatBridge.incoming(s->chatEpoch);if(!message)break;
                        if(message->contains("roomSender") && !room)continue;
                        publishDesktop(std::move(*message));}
                }
                if(host && permission=="view-control"){while(auto event=s->inboundInput.pop()){
                    if(stop || !signaling.open || !s->inputAuthorized || microseconds()>=authorizationUntil){remoteInput.disable();s->inboundInput.clear();break;}
                    auto failures=remoteInput.releaseFailures.load();
                    // The callback stamps this local generation; never trust a
                    // packet-supplied value or apply a reset from an old queue.
                    if(!event->contains("_nativeAuthority") || !event->at("_nativeAuthority").is_number_unsigned()){
                        s->inputAuthorized=false;s->failed=true;remoteInput.disable();s->inboundInput.clear();break;
                    }
                    const auto nativeGeneration=event->at("_nativeAuthority").get<uint64_t>();
                    auto input=parseInput(*event);bool applied=false;
                    if(input && input->kind==InputEvent::Kind::Release && s->controlHandoff && nativeGeneration==remoteInput.generation() && !s->controlScope.accepts(*event)){
                        s->inputAuthorized=false;s->failed=true;remoteInput.disable();s->inboundInput.clear();break;
                    }
                    if(input && input->kind==InputEvent::Kind::Text){
                        if((!s->controlHandoff || s->controlScope.accepts(*event)) && s->textRequests.accept(input->request))applied=remoteInput.apply(*event,InputGate::clockMs(),[&]{return !stop && signaling.open && s->inputAuthorized && !s->closed && !s->failed && microseconds()<authorizationUntil && (!s->controlHandoff || s->controlScope.accepts(*event));},nativeGeneration);
                        peer->diagnostic({{"type","input-text-result"},{"request",input->request},{"epoch",input->epoch},{"applied",applied}});
                    }else applied=remoteInput.apply(*event,InputGate::clockMs(),[&]{return !stop && signaling.open && s->inputAuthorized && !s->closed && !s->failed && microseconds()<authorizationUntil && (!s->controlHandoff || s->controlScope.accepts(*event));},nativeGeneration);
                    if(remoteInput.releaseFailures.load()!=failures){s->inputAuthorized=false;s->failed=true;remoteInput.disable();s->inboundInput.clear();break;}
                }}
                else if(host){s->inboundInput.clear();}
                else if(permission=="view-control"){
                    const auto result=drainViewerInput(
                        [&]{return !stop && signaling.open && !session.revoked && s->inputAuthorized &&
                                   !s->closed && !s->failed && microseconds()<authorizationUntil;},
                        [&]{return peer->inputWritable();},
                        [&](const Json& value){return peer->sendInput(value);});
                    if(result==InputDrain::Blocked){
                        if(!inputBlockedSince){
                            inputBlockedSince=now;
                            fileBridge.easeTraffic(now);
                        }
                        // Do not silently lose an up transition on a stalled data
                        // channel. Retire this peer and revalidate before resuming.
                        if(now-inputBlockedSince>=InputQueue<>::MaxAgeUs)s->failed=true;
                    } else {
                        inputBlockedSince=0;
                        if(result==InputDrain::Inactive){resetViewerInput();resetViewerCursor();}
                        if(result==InputDrain::Failed)s->failed=true;
                    }
                }
                else viewerInputQueue.clear();
            }
            if(verified && now<authorizationUntil && !peerNameSent && !localComputerName.empty()){
                try{peerNameSent=peer->diagnostic({{"type","peer-name"},{"version",1},{"sessionId",approval.at("sessionId")},{"nonce",approval.at("nonce")},{"name",localComputerName}});}
                catch(const std::exception&){peerNameSent=true;} // Optional label never terminates video.
            }
            const bool displayAllowed=verified && !stop && !session.revoked && permission=="view-control" &&
                s->inputAuthorized && session.lease.renewable() && now<authorizationUntil && signaling.open;
            const bool displayStable=displayAllowed && !renewalSent && !proofStarted && !confirmStream &&
                pendingLeaseApproval.is_null() && currentInvite.empty() && locallyAcceptedInvite.empty();
            if(displayAllowed && host && !displaySent && displays.size()>1 && displays.size()<=32 && displayIndex<displays.size()){
                displayEpoch=connectionStarted;
                displaySent=peer->diagnostic({{"type","display-list"},{"version",1},{"sessionId",approval.at("sessionId")},
                    {"nonce",approval.at("nonce")},{"count",displays.size()},{"index",displayIndex},{"displayEpoch",displayEpoch}});
            }
            if(!host)if(auto cmd=ui.displayRequests.pop()){
                if(displayStable && displayReceived && cmd->at("displayEpoch")==displayEpoch && !fileBridge.busyForDisplaySwitch())
                    peer->diagnostic({{"type","select-display"},{"version",1},{"sessionId",approval.at("sessionId")},
                        {"nonce",approval.at("nonce")},{"displayEpoch",displayEpoch},{"index",cmd->at("index")}});
            }
            // Only a genuinely hidden/minimized surface, never an unfocused split pane.
            if(!host && verified && signaling.open && now<authorizationUntil && viewerMedia->decoded &&
               now>=nextVisibilityProbe){
                nextVisibilityProbe=now+50000;
                const bool hidden=!IsWindowVisible(window) || IsIconic(GetAncestor(window,GA_ROOT));
                if(hidden!=reportedHidden || (hidden && now>=nextVisibilityHint)){
                    try{
                        if(peer->diagnostic({{"type","background-video"},{"sessionId",approval.at("sessionId")},
                            {"nonce",approval.at("nonce")},{"hidden",hidden}})){
                            reportedHidden=hidden;nextVisibilityHint=now+1000000;
                        }
                    }catch(const std::exception&){ /* optional hint */ }
                }
            }
            bool changingDisplay=false;
            while(auto message=s->diagnostics.pop()) {
                auto& m=message->message;std::string type=m.value("type",std::string{});
#ifdef NOVA_ROUTE_CHECK
                if(type=="route-check-v1" && verified && !session.revoked && signaling.open && now<authorizationUntil){
                    session.routeTrial.receive(m,host);
                    continue;
                }
#endif
                if(type=="background-video"){
                    if(host && verified && signaling.open && now<authorizationUntil && m.contains("hidden") &&
                       m.at("hidden").is_boolean() && m.contains("sessionId") && m.at("sessionId")==approval.at("sessionId") &&
                       m.contains("nonce") && m.at("nonce")==approval.at("nonce"))
                        backgroundVideo.hint(m.at("hidden").get<bool>(),now);
                    continue;
                }
                if(type=="display-list" || type=="select-display"){
                    if(!displayAllowed || !validDisplayEnvelope(m,approval))continue;
                    const auto index=m.at("index").get<unsigned>();
                    if(!host && !displayReceived && type=="display-list" && m.contains("count") &&
                       m.at("count").is_number_unsigned() && m.at("count").get<uint64_t>()<=32 &&
                       m.at("count").get<unsigned>()>1 && index<m.at("count").get<unsigned>()){
                        displayEpoch=m.at("displayEpoch").get<int64_t>();displayReceived=true;
                        publishDesktop({{"type","display-list"},{"count",m.at("count")},{"index",index},{"displayEpoch",displayEpoch}});
                    }else if(host && type=="select-display" && displaySent && displayStable &&
                             m.at("displayEpoch")==displayEpoch && index<displays.size() && index!=displayIndex &&
                             (!session.lastOutputChange || now-session.lastOutputChange>=2000000) &&
                             !fileBridge.busyForDisplaySwitch() && displays==attachedDisplays()){
                        session.selectedOutput=displays[index];session.lastOutputChange=now;
                        changingDisplay=true;break;
                    }
                    continue;
                }
                if(type=="peer-name" && verified && now<authorizationUntil && !peerNameReceived){
                    if(auto name=receivePeerComputerName(m,approval)){peerNameReceived=true;publishDesktop({{"type","peer-name"},{"name",*name}});}
                }
                else if(type=="input-text-capability" && verified && !host && permission=="view-control" && m.value("version",0)==1){
                    viewerTextSupported=true;uint64_t epoch=0;{std::lock_guard lock(viewerInputMutex);epoch=viewerInputEpoch;}
                    publishDesktop({{"type","input-text-capability"},{"inputEpoch",epoch},{"supported",true}});
                }
                else if(type=="input-text-result" && verified && !host && permission=="view-control" && m.contains("request") && m.at("request").is_number_unsigned() && m.contains("epoch") && m.at("epoch").is_number_unsigned() && m.contains("applied") && m.at("applied").is_boolean()){
                    uint64_t epoch=0;{std::lock_guard lock(viewerInputMutex);epoch=viewerInputEpoch;}
                    if(viewerTextSupported && m.at("epoch").get<uint64_t>()==epoch)publishDesktop({{"type","input-text-result"},{"inputEpoch",epoch},{"request",m.at("request")},{"applied",m.at("applied")}});
                }
                else if(type=="local-cursor-capability" && verified && host && permission=="view-control" && m.value("version",0)==1){
                    const bool enabling=hostMedia && !hostMedia->localCursor();
                    if(hostMedia)hostMedia->localCursor(true);
                    s->cursorShapes=m.value("shapes",0)==1;
                    // The viewer starts with the arrow; resend the current shape
                    // immediately instead of waiting for the host cursor to change.
                    if(enabling && s->cursorShapes)s->cursorSampler.invalidate();
                    if(enabling){
                        // One fresh cursor-free keyframe replaces the last frame,
                        // which still has the host pointer baked into it.
                        s->keyframe=true;
                        cursorLog("MODE","host_local=1 shapes="+std::to_string(s->cursorShapes?1:0));
                    }
                    // Ack is idempotent; keep it cheap but timely for the first request.
                    if(s->cleanCursorFrame && now-s->localCursorAckAt>200000){peer->diagnostic({{"type","local-cursor"},{"enabled",true},{"firstCleanFrame",*s->cleanCursorFrame}});s->localCursorAckAt=now;}
                }
                else if(type=="local-cursor" && verified && !host && permission=="view-control" && m.contains("enabled") && m.at("enabled").is_boolean()){
                    const bool enabled=m.at("enabled").get<bool>();
                    if(enabled && m.contains("firstCleanFrame")){
                        if(!m["firstCleanFrame"].is_number_unsigned() || m["firstCleanFrame"].get<uint64_t>()>UINT32_MAX)continue;
                        s->cleanCursorFrame=m["firstCleanFrame"].get<uint32_t>();
                        if(!s->viewerPassedCleanFrame())continue;
                    }
                    const bool changed=viewerLocalCursor.exchange(enabled)!=enabled;
                    if(!enabled)resetViewerCursor();
                    // Apply the shape the host may already have sent before this
                    // ack; otherwise the viewer keeps the arrow until the next move.
                    else if(s->window)PostMessageW(s->window,WM_APP+3,0,0);
                    if(changed)cursorLog("MODE","viewer_local="+std::to_string(enabled?1:0));
                }
                else if(type=="ping" && !host){
#ifdef NOVA_ROUTE_CHECK
                    m["routeProbeV1"]=1;
#endif
                    m["type"]="pong";m["t2"]=message->arrived;m["t3"]=microseconds();peer->diagnostic(m);
                }
                else if(type=="pong" && host){
#ifdef NOVA_ROUTE_CHECK
                    session.routeTrial.observePong(m);
#endif
                    const auto arrived=message->arrived;
                    if(m.at("t1").is_number_integer())silence.pong(m.at("t1").get<int64_t>(),arrived);
                    double t1=m.at("t1"),t2=m.at("t2"),t3=m.at("t3"),t4=static_cast<double>(arrived);
                    rtt=(t4-t1-(t3-t2))/1000.0;clockOffset=((t2-t1)+(t3-t4))/2.0;uncertainty=std::max(0.0,rtt/2.0);
                    observePath(rtt,arrived);
                    peer->diagnostic({{"type","clock"},{"offsetUs",clockOffset},{"uncertaintyMs",uncertainty},{"rttMs",rtt}});
                }
                else if(type=="clock" && !host){timingChanged=true;clockOffset=m.at("offsetUs");uncertainty=m.at("uncertaintyMs");rtt=m.at("rttMs");lastClock=now;observePath(rtt,now);}
                else if(type=="frame" && !host){
                    const auto stamp=m.at("timestamp").get<uint32_t>();
                    const bool replay=m.value("recoveryReplay",false);
                    videoRecovery.source(stamp,microseconds(),replay);
                    if(!replay){
                        timingChanged=true;
                        if(captureTimes.size()>=64)captureTimes.erase(captureTimes.begin());
                        captureTimes[stamp]=m.at("captureUs");
                    }
                }
                else if(type=="recovery" && host){s->keyframe=true;}
            }
            if(changingDisplay){suspendVideo("display-switch",false);break;}
            if(host) {
                const auto pingAt=microseconds();
                if(pingAt-lastPing>1000000){
                    const bool sent=peer->diagnostic({{"type","ping"},{"t1",pingAt}});
                    lastPing=pingAt;
                    const bool transition=renewalSent || proofStarted || confirmStream || !pendingLeaseApproval.is_null() ||
                                          !currentInvite.empty() || !locallyAcceptedInvite.empty();
                    // Direct sessions with a granted TURN route may recover via
                    // the same authenticated resume path as relayed sessions.
                    const bool probe=sent && verified && canProbeRelay(selectedRelay || s->hasTurnBackup,session.lease.renewable(),transition,rtt);
                    if(s->reports && silence.missed(pingAt,peer->pc->bytesReceived(),probe,s->reports->count.load(),rtt<=350) &&
                       !stop && !session.revoked && microseconds()<authorizationUntil && signaling.open) {
                        const auto evidence=silence.evidence();
                        std::cout<<"RELAY_SILENCE threshold_s="<<evidence.required
                                 <<" silent_ms="<<evidence.silentUs/1000
                                 <<" prompt="<<evidence.consecutiveReplies<<" near="<<evidence.nearReplies<<'\n';
#ifdef NOVA_ROUTE_CHECK
                        session.routeTrial.suspended(host,"relay-peer-silent");
#endif
                        suspendVideo("relay-peer-silent");
                        break;
                    }
                }
                // The negotiated local-cursor mode removed the host-composited
                // pointer, so the real shape travels on its own reliable channel.
                if(hostMedia && hostMedia->localCursor() && s->cursorShapes && peer->cursor && peer->cursor->isOpen() && peer->cursor->bufferedAmount()<65536) {
                    std::vector<uint8_t> wire;
                    // DXGI's pointer-shape generation catches shapes that change
                    // without a new HCURSOR handle; the sampler still polls the
                    // handle itself at 50 Hz.
                    if(s->cursorSampler.sample(now,wire,hostMedia->cursorRevision()) && !wire.empty()) {
                        bool sent=false;
                        try{
                            rtc::binary payload(wire.size());std::memcpy(payload.data(),wire.data(),wire.size());
                            peer->cursor->send(std::move(payload));sent=true;
                        }catch(const std::exception&){}
                        // Only a delivery commits the sampler, so a failed send is
                        // retried instead of being lost until the shape changes.
                        if(sent)s->cursorSampler.confirm();
                        else s->cursorSampler.retry(now);
                    }
                }
                UINT bitrate=s->bitrate.exchange(0);if(bitrate)hostMedia->bitrate(clampFeedbackBitrate(bitrate,hostBitrateCeiling));
                // A periodic refresh belongs to the next captured frame. Only a
                // recovery request warrants encoding the retained desktop again.
                // Claim only the request known at entry. A PLI received
                // during capture/encode belongs to the following iteration.
                const bool keyframe=s->keyframe.exchange(false);
                const bool refreshOnCapture=now-lastPli>2000000 && !(hostMedia->localCursor() && hostMedia->encoded>0);
                std::optional<AccessUnit> frame;
                if(backgroundVideo.due(now,keyframe))
                    frame=diagnoseStage("host-encode",[&]{return hostMedia->next(stop,keyframe,refreshOnCapture);});
                if(!frame && keyframe)s->keyframe=true;
                if(frame){
                    if(!signaling.open || stop || microseconds()>=authorizationUntil)break;
                    if(s->closed || s->failed)continue;
                    if(keyframe || refreshOnCapture)lastPli=now;
                    auto metadataStart=microseconds();peer->diagnostic({{"type","frame"},{"timestamp",frame->timestamp},{"captureUs",frame->capturedUs},{"recoveryReplay",frame->recoveryReplay}});
                    auto sendStart=microseconds();auto dispatchBefore=peer->impairment->dispatchCpuUs.load(),packetsBefore=peer->impairment->sent.load();
                    try{peer->track->sendFrame(reinterpret_cast<const rtc::byte*>(frame->bytes.data()),frame->bytes.size(),rtc::FrameInfo(frame->timestamp));++mediaFrames;
                        if(hostMedia->localCursor() && !s->cleanCursorFrame && frame->idr && !frame->recoveryReplay){
                            s->cleanCursorFrame=frame->timestamp;
                            peer->diagnostic({{"type","local-cursor"},{"enabled",true},{"firstCleanFrame",frame->timestamp}});
                        }
                        transportStages<<sendStart<<','<<(sendStart-metadataStart)/1000.0<<','<<(s->packetizedUs.load()-sendStart)/1000.0<<','<<(microseconds()-sendStart)/1000.0<<','<<(peer->impairment->dispatchCpuUs.load()-dispatchBefore)/1000.0<<','<<peer->impairment->sent.load()-packetsBefore<<'\n';
                        if(mediaFrames==1)std::cout<<"STARTUP first_frame_transmitted_ms="<<(microseconds()-connectionStarted)/1000.0<<" idr="<<frame->idr<<'\n';}
                    catch(const std::exception&){if(!s->closed && !s->failed)throw;}
                }
            } else {
                // This measures local readiness only, not remote input delivery.
                if(!reportedInputReady && reportedPresentation && verified && signaling.open &&
                   permission=="view-control" && s->inputAuthorized && viewerControlEnabled && viewerFocused &&
                   !stop && now<authorizationUntil && peer->inputWritable()){
                    reportedInputReady=true;
                    transportTiming("input-ready");
                }
                if(videoStartupExpired(connectedAt,now,viewerMedia->decoded)){
                    if(!stop && verified && !session.revoked && session.lease.renewable() && now<authorizationUntil &&
                       session.renewedVideoRetry.take(session.lease.generation(),session.lastPresentationUs>0,s->receivedPackets.load(),recoveringTransport)){
                        suspendVideo(session.lease.generation()?"renewed-video-no-rtp":"resumed-video-no-rtp");
                        break;
                    }
                    throw std::runtime_error("Video startup timeout");
                }
                // With local cursor the desktop can legitimately be idle, so an
                // absent frame must not trigger periodic keyframe requests. Only
                // ask when the source is demonstrably producing frames we cannot
                // present, or before the first frame exists.
                const bool restored=videoRecovery.probeDue(now) && viewerMedia->canPresent(window) && videoRecovery.restored(now);
                if(restored)s->frames.pli=true; // recover an idle desktop once on restore
                bool moreFrames=false;
                if(auto frame=s->frames.pop(microseconds(),&moreFrames)) {
                    frameDequeued=true;
                    // One auto-reset wake may cover a whole burst. Return through
                    // the normal input, lease and cancellation checks for each AU.
                    if(moreFrames)s->ready.notify();
                    const auto beforePresent=viewerMedia->presented;
                    const bool catchUp=moreFrames && !reportedHidden && !restored && !videoRecovery.hidden();
                    const auto step=viewerMedia->consume(*frame,stop,catchUp?&s->frames:nullptr);
                    if(step==DecodeStep::Output){
                        if(viewerMedia->presented>beforePresent){
                            lastShownUs=microseconds();
                            if(!reportedPresentation)transportTiming("first-presentation");
                            viewerVideoPresented=true;s->lastShownFrame=frame->timestamp;
                            if(verified && permission=="view-control" && s->viewerPassedCleanFrame() && !viewerLocalCursor.exchange(true) && s->window)
                                PostMessageW(s->window,WM_APP+3,0,0);
                            const auto presented=lastShownUs;double gap=previousPresentation?(presented-previousPresentation)/1000.0:(presented-connectedAt)/1000.0;
                            maxPresentationGap=std::max(maxPresentationGap,gap);if(gap>250){++freezes;freezeMs+=gap;}
                            const auto& timing=viewerMedia->lastTiming;
                            presentations<<presented<<','<<(presented-connectedAt)/1000.0<<','<<gap<<','
                                         <<viewerMedia->lastDecodeMs+viewerMedia->lastRenderMs<<','<<timing.queueUs/1000.0<<','
                                         <<viewerMedia->lastDecodeMs<<','<<viewerMedia->lastRenderMs<<','<<frame->receivedUs<<','
                                         <<frame->timestamp<<','<<timing.decoderResidenceUs/1000.0<<'\n';
                            previousPresentation=presented;session.lastPresentationUs=presented;lastFrame=presented;videoRecovery.presented(frame->timestamp,presented);++mediaFrames;timingChanged=true;presentTimes[frame->timestamp]=presented;if(presentTimes.size()>64)presentTimes.erase(presentTimes.begin());
                            if(!reportedPresentation && viewerMedia->presented>0){reportedPresentation=true;std::cout<<"STARTUP first_frame_presented_approval_ms="<<(presented-connectionStarted)/1000.0<<" first_frame_presented_connected_ms="<<(presented-connectedAt)/1000.0<<'\n';
                                publishDesktop({{"type","video-progress"},{"leaseGeneration",session.lease.generation()},{"received",s->receivedFrames.load()},{"decoded",viewerMedia->decoded},{"presented",viewerMedia->presented},{"decodeErrors",viewerMedia->decodeErrors},{"rtpReceived",s->receivedPackets.load()},{"rtpLost",s->lostPackets.load()},{"missingParameterDrops",s->missingParameterDrops.load()},{"dependencyDrops",s->frames.dependencyDrops.load()},{"frameAgeDrops",s->frames.ageDrops.load()},{"nackPackets",s->repair->counters.nackPackets.load()},{"repairedPackets",s->repair->counters.repaired.load()}});}
                        }else{
                            videoRecovery.occluded(microseconds());
                        }
                    }
                    else if(step==DecodeStep::Recover){
                        ++s->decoderRecoveryDrops;s->frames.invalidate();
                        const auto at=microseconds();
                        if(at-lastPli>=250000){
                            peer->diagnostic({{"type","recovery"}});
                            lastPli=at;
                        }
                    }
                }
                // Give a newly arrived frame its decode/present opportunity
                // before evaluating recovery. Idle desktop time is not a stall.
                const auto recoveryCheck=microseconds();
                if(!moreFrames && verified && !stop && !session.revoked && signaling.open &&
                   recoveryCheck<authorizationUntil && recoveryCheck-lastPli>100000){
                    const bool stalled=videoRecovery.awaitingPresentation() &&
                        (viewerMedia->needsRefresh(recoveryCheck) ||
                         (recoveryCheck-lastFrame>500000 && (mediaFrames==0 || videoRecovery.needsRefresh(recoveryCheck))));
                    // Consume the request before sending: a concurrent invalidation
                    // must remain pending for the next iteration.
                    if(s->frames.takeKeyframeRequest(recoveryCheck-lastPli,stalled)){
                        peer->track->requestKeyframe();
                        ++s->plis;
                        lastPli=recoveryCheck;
                    }
                }
                if(!frameDequeued && verified && !stop && !session.revoked && signaling.open &&
                   recoveryCheck<authorizationUntil && recoveryCheck-lastPli>=250000 && videoRecovery.takeRepair(recoveryCheck)){
                    peer->diagnostic({{"type","recovery"}});lastPli=recoveryCheck;
                }
                if(videoRecovery.expired(recoveryCheck)){
                    if(!stop && verified && !session.revoked && recoveryCheck<authorizationUntil &&
                       viewerMedia->presented>0 && session.presentationRetries.take(recoveryCheck,lastShownUs)){
                        // The retry window survives ICE and lease renewals.
                        suspendVideo("video-presentation-stalled");
                        break;
                    }
                    if(!stop && verified && !session.revoked && recoveryCheck<authorizationUntil && lastShownUs)
                        transportTiming("stall-limit");
                    throw std::runtime_error("Video recovery timeout: source is encoding but viewer cannot decode/present");
                }
                // Unmatched timestamps cannot become a pair on a timer-only wake.
                if(timingChanged)for(auto i=presentTimes.begin();i!=presentTimes.end();) {
                    auto capture=captureTimes.find(i->first);
                    if(capture!=captureTimes.end() && std::isfinite(uncertainty) && now-lastClock<3000000) {
                        double delay=(i->second-capture->second-clockOffset)/1000.0;
                        delays<<i->first<<','<<delay<<','<<uncertainty<<'\n';delaySamples.observe(delay);resources.observe(delay);captureTimes.erase(capture);i=presentTimes.erase(i);
                    }else ++i;
                }
                if(now-lastStats>=1000000) {
                    // Receiver-driven conservative REMB. No claim of libwebrtc GCC/TWCC equivalence.
                    UINT target=receiverBitrate.sample(s->receivedPackets.load(),s->lostPackets.load(),s->frames.overflows.load(),s->frames.ageDrops.load(),pathPressure.congested(now),viewerMedia->health.failing(now));
                    peer->track->requestBitrate(target);
                }
            }
            auto frames=host?hostMedia->encoded:viewerMedia->presented;
            if(resources.sample(frames,host?hostMedia->bytes:s->payloadBytes.load())) {
                if(!host && mediaFrames==0)publishDesktop({{"type","video-progress"},{"leaseGeneration",session.lease.generation()},{"received",s->receivedFrames.load()},{"decoded",viewerMedia->decoded},{"presented",viewerMedia->presented},{"decodeErrors",viewerMedia->decodeErrors},{"rtpReceived",s->receivedPackets.load()},{"rtpLost",s->lostPackets.load()},{"missingParameterDrops",s->missingParameterDrops.load()},{"dependencyDrops",s->frames.dependencyDrops.load()},{"frameAgeDrops",s->frames.ageDrops.load()},{"nackPackets",s->repair->counters.nackPackets.load()},{"repairedPackets",s->repair->counters.repaired.load()}});
                publishDesktop({{"type","metrics"},{"fps",resources.lastFps},{"cpu",resources.lastCpu},{"privateBytes",resources.lastPrivate},{"frames",frames},{"rttMs",std::isfinite(rtt)?Json(rtt):Json(nullptr)}});
                std::wostringstream title;title<<L"ThreeTView | APPROVED VIEW ONLY | "<<(host?L"Host encoding ":L"Viewer presenting ")<<frames
                    <<L" | "<<std::fixed<<std::setprecision(1)<<resources.lastFps<<L" FPS | CPU "<<resources.lastCpu<<L"% | RAM "<<resources.lastPrivate/(1024*1024)<<L" MiB | Esc: disconnect";
                diagnosticTitle.publish(window,title.str());
            }
            if(now-lastStats>=1000000) {
                auto encodedBytes=host?hostMedia->bytes:0;double payloadBps=(encodedBytes-previousEncodedBytes)*8000000.0/(now-lastStats);previousEncodedBytes=encodedBytes;
                csv<<(now-began)/1000000.0<<','<<(host?"host":"viewer")<<','<<(host?hostMedia->encoded:0)<<','<<s->receivedFrames<<','<<(viewerMedia?viewerMedia->decoded:0)<<','<<(viewerMedia?viewerMedia->presented:0)<<','<<s->frames.dropped<<','<<s->receivedPackets<<','<<s->lostPackets<<','<<s->jitterMs<<',';
                if(std::isfinite(rtt))csv<<rtt;csv<<',';if(std::isfinite(uncertainty))csv<<uncertainty;
                csv<<','<<payloadBps<<','<<s->plis<<','<<(host?hostMedia->options.bitrate:0)<<','<<(host?hostMedia->captureAttempts:0)<<','<<(host?hostMedia->captured:0)<<','<<(host?hostMedia->submitted:0)<<','<<(peer->impairment?peer->impairment->sent.load():0)<<','<<(peer->impairment?peer->impairment->wireBytes.load():0)<<','<<s->repair->counters.nackMessages<<','<<s->repair->counters.repaired<<','<<s->repair->counters.queued<<','<<(peer->impairment?peer->impairment->queued.load():0)<<','<<remoteInput.applied<<','<<remoteInput.dropped<<','<<remoteInput.keyApplied<<','<<remoteInput.mouseApplied<<','<<remoteInput.releaseFailures<<','<<(host?s->inboundInput.resets.load():viewerInputQueue.resets.load())<<','<<(host?s->inboundInput.coalesced.load():viewerInputQueue.coalesced.load())<<','<<(viewerMedia?viewerMedia->hiddenRenderSkips:0)<<','<<inputWakeups<<','<<s->frames.ageDrops<<','<<s->frames.idrRecoveries<<','<<(host?0:receiverBitrate.target())
                   <<','<<(viewerMedia?viewerMedia->decodeErrors:0)<<','<<s->decoderRecoveryDrops
                   <<','<<(viewerMedia?viewerMedia->needInput:0)<<','<<(viewerMedia?viewerMedia->timeouts:0)
                   <<','<<(viewerMedia?viewerMedia->fallbacks:0)<<','<<(viewerMedia?viewerMedia->software():false)
                   <<','<<(viewerMedia?viewerMedia->dxgiOutputs:0)<<','<<(viewerMedia?viewerMedia->cpuOutputs:0)
                   <<','<<s->frames.overflows<<','<<s->frames.dependencyDrops<<'\n';++samples;lastStats=now;
            }
            if(now>=activeUntil){publishDesktop({{"type","session-ended"},{"reason","run-duration-reached"}});if(stayOnline)restartListening();break;}
        }
        threads.sample();auto sleepBegan=microseconds();
        // Wake only to run the normal guarded pump. Never bypass backpressure.
        const bool watchInput=!host && verified && permission=="view-control" && !inputBlockedSince;
        HANDLE ready=peer && verified ? peer->state->ready.handle() : nullptr;
        // Hidden Hosts are between sparse captures. Input, visibility,
        // recovery and feedback callbacks wake this same guarded pump.
        const bool background=host ? ready && !peer->state->keyframe.load() && backgroundVideo.waiting(sleepBegan)
                                   : reportedHidden || videoRecovery.hidden();
        const int interval=host && registered && !peer ? 50 : mediaPollMs(background,ready,frameDequeued);
        if(pollWait.pause(interval,watchInput?viewerInputWake():nullptr,ready))++inputWakeups;
        if(sleepSamples.size()<4096)sleepSamples.push_back((microseconds()-sleepBegan)/1000.0);
    }
    if(peer)peer->audio.reset();
    remoteInput.disable();resetViewerInput();resetViewerCursor();
    // The server removes a device only after its previous socket unwinds. A
    // reconnect arriving in that window is aborted before `registered`, so retry
    // within the bounded backoff budget instead of failing the whole session.
    if(!signaling.open && !registered && !session.revoked && !stop){
        publishDesktop({{"type","interruption"},{"source","registration-closed"}});
        session.retry=true;
    }
    if(!signaling.open && registered && session.canRetryRegistration(stayOnline) && !ended && !stop){
        const auto error=signaling.receiveError.load();const auto status=signaling.remoteCloseStatus.load();
        transportTiming("signal-lost");publishDesktop({{"type","interruption"},{"source","signaling-closed"},{"winHttpError",error?Json(error):Json(nullptr)},{"closeStatus",status?Json(status):Json(nullptr)}});
        session.retry=true;
    }
    if(stop)session.terminate();
    if(!stop && !session.retry && signaling.open){try{
        if(!pendingLeaseApproval.is_null()){signaling.send({{"type","disconnect"},{"sessionId",pendingLeaseApproval.at("sessionId")},{"nonce",pendingLeaseApproval.at("nonce")}});localStopReceipt.sent=true;}
        else if(!approval.is_null()){send({{"type","disconnect"}});localStopReceipt.sent=true;}
    }catch(...) {}}
    if(peer && peer->impairment)peer->impairment->stop();
    resources.finish(hostMedia?hostMedia->encoded:(viewerMedia?viewerMedia->presented:0),hostMedia?hostMedia->bytes:(peer?peer->state->payloadBytes.load():0));csv.flush();delays.flush();transportStages.flush();if(hostMedia)hostMedia->finishProfiling();
    if(!csv || !delays || !transportStages)throw std::runtime_error("Network telemetry write failed");
    std::cout<<"NETWORK_RESULT role="<<(host?"host":"viewer")<<" encoded="<<(hostMedia?hostMedia->encoded:0)<<" decoded="<<(viewerMedia?viewerMedia->decoded:0)<<" presented="<<(viewerMedia?viewerMedia->presented:0)<<" media_sent_or_consumed="<<mediaFrames<<" stats_samples="<<samples
        <<" permission="<<permission<<" input_applied="<<remoteInput.applied<<" input_dropped="<<remoteInput.dropped<<" input_released="<<remoteInput.released<<" input_release_failures="<<remoteInput.releaseFailures<<" input_keys="<<remoteInput.keyApplied<<" input_mouse="<<remoteInput.mouseApplied<<" input_queue_drops="<<(peer?peer->state->droppedInput.load():0);
    if(viewerMedia)std::cout<<" decoder_dxgi_outputs="<<viewerMedia->dxgiOutputs<<" decoder_cpu_outputs="<<viewerMedia->cpuOutputs<<" decode_errors="<<viewerMedia->decodeErrors;
    if(viewerMedia)std::cout<<" presentation_gaps_over_250ms="<<freezes<<" freeze_gap_total_ms="<<freezeMs<<" max_presentation_gap_ms="<<maxPresentationGap
                            <<" catch_up_skips="<<viewerMedia->catchUpSkips;
    if(hostMedia)std::cout<<" capture_attempts="<<hostMedia->captureAttempts<<" captured="<<hostMedia->captured<<" encoder_inputs="<<hostMedia->submitted<<" retained_recovery_frames="<<hostMedia->recoveryReplays
        <<" bitrate_requests="<<hostMedia->bitrateRequests<<" bitrate_unchanged="<<hostMedia->bitrateUnchanged
        <<" bitrate_applied="<<hostMedia->bitrateApplied<<" bitrate_failures="<<hostMedia->bitrateFailures;
    std::cout<<" poll_sleep_p50_ms="<<percentile(sleepSamples,.5)<<" poll_sleep_p95_ms="<<percentile(sleepSamples,.95);
    if(peer)std::cout<<" dropped="<<peer->state->frames.dropped<<" lost_packets="<<peer->state->lostPackets<<" injected_packet_drops="<<peer->state->injectedDrops<<" jitter_ms="<<peer->state->jitterMs<<" pli_requests="<<peer->state->plis<<" remb_received="<<peer->state->rembs;
    if(peer)std::cout<<" missing_parameter_drops="<<peer->state->missingParameterDrops<<" frame_age_drops="<<peer->state->frames.ageDrops<<" decoder_recovery_drops="<<peer->state->decoderRecoveryDrops<<" dependency_drops="<<peer->state->frames.dependencyDrops<<" frame_queue_overflows="<<peer->state->frames.overflows;
    if(peer){auto& c=peer->state->repair->counters;std::cout<<" nack_messages="<<c.nackMessages<<" nack_packets="<<c.nackPackets<<" repaired_packets="<<c.repaired<<" unrecoverable_packets="<<c.unrecoverable<<" reorder_max_packets="<<c.maxPackets<<" reorder_max_bytes="<<c.maxBytes<<" frame_queue_max="<<peer->state->frames.maxDepth<<" mean_repair_ms="<<(c.repaired?c.repairUs.load()/1000.0/c.repaired.load():NAN)<<" max_repair_ms="<<(c.repaired?c.maxRepairUs.load()/1000.0:NAN);}
    if(peer && peer->impairment){auto& i=*peer->impairment;std::cout<<" synthetic_drops="<<i.dropped<<" rtp_sent="<<i.sent<<" rtp_bytes="<<i.wireBytes<<" retransmissions="<<i.retransmitted<<" impairment_max_queue="<<i.maxQueued;}
    const double activeSeconds=connectedAt?(microseconds()-connectedAt)/1000000.0:0;
    std::cout<<" active_seconds="<<activeSeconds<<" media_fps="<<(activeSeconds>0?mediaFrames/activeSeconds:0)
        <<" delay_observations="<<delaySamples.count()<<" delay_samples="<<delaySamples.values().size()<<" rtt_ms="<<rtt<<" estimated_capture_to_present_p50_ms="<<percentile(delaySamples.values(),.5)<<" estimated_capture_to_present_p95_ms="<<percentile(delaySamples.values(),.95)<<" clock_uncertainty_ms="<<uncertainty<<" codec=H264 packetization=1 max_frame_queue=3\n";
    session.delivered+=mediaFrames;
    if(!stop && !mediaFrames && !session.retry && !session.cleanRestart && !(session.revoked && session.delivered))throw std::runtime_error("No real network media delivered; reconnection was not authorized");
}
// One stay-online engine writes one telemetry family per session generation.
// Keep the newest generations so an always-on host cannot grow diagnostics
// without bound; the support report only needs recent sessions.
static void pruneSessionTelemetry(const std::filesystem::path& base,unsigned keep) {
    if(base.empty() || base.parent_path().empty())return;
    std::error_code error;const auto prefix=base.stem().wstring()+L".g";
    std::map<unsigned,std::vector<std::filesystem::path>> generations;
    for(const auto& entry:std::filesystem::directory_iterator(base.parent_path(),error)) {
        if(error || !entry.is_regular_file(error))continue;
        const auto name=entry.path().filename().wstring();
        if(name.rfind(prefix,0)!=0)continue;
        const auto rest=name.substr(prefix.size());const auto dot=rest.find(L'.');
        if(!dot)continue;
        unsigned generation=0;try{generation=static_cast<unsigned>(std::stoul(rest.substr(0,dot)));}catch(const std::exception&){continue;}
        generations[generation].push_back(entry.path());
    }
    while(generations.size()>keep) {
        auto oldest=generations.begin();
        for(const auto& path:oldest->second)std::filesystem::remove(path,error);
        generations.erase(oldest);
    }
}
void runNetwork(HWND window,const Json& config,Options options,std::atomic_bool& stop) {
#ifdef NOVA_ROUTE_CHECK
    if(!desktopEvent || !config.value("routeTrial",false) || config.value("passwordAccessEnabled",false) ||
       config.value("stayOnline",false) || config.contains("reverseJoin") || relayPilot(config)!=RelayPilot::Adaptive)
        throw std::runtime_error("Attended view-only diagnostic required");
#endif
    (void)configuredIceServers(config,NOVA_ICE_UDP_ONLY!=0);
#ifdef NOVA_TURN_TLS_PILOT
    const auto pilot=relayPilot(config);
    if(pilot!=RelayPilot::Off)
        std::cout<<"ICE_BACKEND libjuice TURN_TLS_CAPABLE policy="
                 <<(pilot==RelayPilot::TlsOnly?"tls-only":pilot==RelayPilot::Adaptive?"adaptive":"fallback")<<'\n';
    else
#endif
    std::cout<<"ICE_BACKEND "<<(NOVA_ICE_UDP_ONLY?"libjuice TURN_UDP_ONLY":"libnice (separate transport qualification required)")
        <<" policy="<<(config.value("relayOnly",false)?"relay":"all")<<'\n';
    SessionRun session;
#ifdef NOVA_ROUTE_CHECK
    if(config.value("routeHostProbe",false))session.routeTrial.useHostProbe();
#endif
    if(!options.result.parent_path().empty())std::filesystem::create_directories(options.result.parent_path());
    ResourceAudit audit(config.value("diagnosticOwnership",false),options.result);
    // One same-thread COM/MF owner for the whole explicitly launched session.
    // Reinitializing MF on every retry retained Windows work-pool clusters in
    // the 50-cycle isolation test. Capture/codecs remain approval-gated below.
    auto runtime=std::make_unique<ComRuntime>();audit.sample("after_com_mf_startup");
    while(!stop) {
        if(session.recoveryUntil && microseconds()>=session.recoveryUntil)throw std::runtime_error("Reconnect window expired");
        auto attempt=options;
#ifdef NOVA_ROUTE_CHECK
        // runAttempt has already joined all RTC callbacks for the old peer.
        route_check::blocked=false;
#endif
        if(session.generation || session.attempts) {
            auto name=options.result.stem().wstring();
            if(session.generation)name+=L".g"+std::to_wstring(session.generation);
            if(session.attempts)name+=L".attempt"+std::to_wstring(session.attempts);
            name+=options.result.extension().wstring();
            attempt.result=options.result.parent_path()/name;
        }
        try{runAttempt(window,config,attempt,stop,session,audit);}
        catch(const Error& e){
            if(!stop && retryDesktopCaptureError(e,config.value("role","")=="host",session.grant.is_object(),session.revoked,session.lease.until(),microseconds())){
                session.retry=true;
                publishDesktop({{"type","interruption"},{"source","desktop-unavailable"},{"hresult",static_cast<uint32_t>(e.hr)}});
                std::cout<<"DESKTOP_CAPTURE_RETRY secure_desktop_not_accessed=1\n";
            }else{
            const auto code=static_cast<DWORD>(e.hr)&0xffff;
            const bool transport=code==ERROR_WINHTTP_CANNOT_CONNECT || code==ERROR_WINHTTP_TIMEOUT || code==ERROR_WINHTTP_CONNECTION_ERROR;
            // A host that opted into staying online may ride out a short server
            // outage while it is only listening. The bounded backoff budget still
            // ends the process instead of retrying forever.
            const bool listening=config.value("role","")=="host" && config.value("stayOnline",false) && session.grant.is_null() && !session.revoked;
            if(session.revoked || (session.grant.is_null() && !listening) || !transport)throw;
            session.retry=true;std::cout<<"SIGNALING_RETRY transport_error="<<code<<'\n';
            }
        }
        DWORD handles=0;PROCESS_MEMORY_COUNTERS_EX memory{};memory.cb=sizeof(memory);
        check(GetProcessHandleCount(GetCurrentProcess(),&handles)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Cleanup handle sample");
        check(GetProcessMemoryInfo(GetCurrentProcess(),reinterpret_cast<PROCESS_MEMORY_COUNTERS*>(&memory),sizeof(memory))?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Cleanup memory sample");
        std::cout<<"CLEANUP_SAMPLE attempt="<<session.attempts<<" handles="<<handles<<" private_bytes="<<memory.PrivateUsage<<" runtime_active=1\n";
        audit.sample("after_attempt_cleanup_runtime_active");
        // A clean host session end skips backoff and re-registers immediately,
        // even when the attempt ended locally and still owes the peer a
        // disconnect envelope (retry stays false on that path).
        if(session.lease.renewable())pruneSessionTelemetry(options.result,5);
        if(session.cleanRestart && !stop){pruneSessionTelemetry(options.result,5);session.cleanRestart=false;continue;}
        if(!session.retry || stop)break;
        if(session.deadline && microseconds()>=session.deadline)throw std::runtime_error("Session run deadline reached during reconnection");
        auto delay=session.backoff(microseconds(),GetCurrentProcessId());
        if(config.value("stayOnline",false) && session.grant.is_null()){
            const auto slot=std::clamp(config.value("hostSlot",0),0,3);
            delay+=static_cast<unsigned>(slot)*125;
        }
        session.transition(SessionState::Backoff);
        diagnosticTitle.publish(window,L"ThreeTView | Media paused | Reauthorizing session | Esc: disconnect");
        auto until=microseconds()+int64_t(delay)*1000;while(!stop && microseconds()<until)std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    session.terminate();std::cout<<"SESSION_RESULT connections="<<session.connections<<" retries="<<session.attempts<<" media_frames="<<session.delivered<<" revoked="<<session.revoked<<'\n';
    runtime.reset();audit.sample("after_full_cleanup");
}
}
