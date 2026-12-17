#include <rtc/rtc.hpp>
#include <chrono>
#include <condition_variable>
#include <iostream>
#include <memory>
#include <mutex>

// Explicit external-network diagnostic. Uses the installed WebRTC ICE stack;
// no signaling credentials, media capture, custom STUN packets or peer session.
int main() {
    struct State {
        std::mutex mutex;
        std::condition_variable changed;
        unsigned host=0,reflexive=0;
        bool complete=false;
    };
    auto state=std::make_shared<State>();
    const auto begin=std::chrono::steady_clock::now();
    bool success=false;
    try {
        rtc::Configuration config;
        config.iceServers.emplace_back("stun:stun.cloudflare.com:3478");
        config.disableAutoNegotiation=true;
        auto peer=std::make_shared<rtc::PeerConnection>(config);
        peer->onLocalCandidate([state](rtc::Candidate candidate) {
            std::lock_guard lock(state->mutex);
            if(candidate.type()==rtc::Candidate::Type::Host)++state->host;
            if(candidate.type()==rtc::Candidate::Type::ServerReflexive)++state->reflexive;
            state->changed.notify_all();
        });
        peer->onGatheringStateChange([state](rtc::PeerConnection::GatheringState value) {
            std::lock_guard lock(state->mutex);
            if(value==rtc::PeerConnection::GatheringState::Complete)state->complete=true;
            state->changed.notify_all();
        });
        auto channel=peer->createDataChannel("diagnostic-no-peer");
        peer->setLocalDescription();
        {
            std::unique_lock lock(state->mutex);
            state->changed.wait_until(lock,begin+std::chrono::seconds(20),[&]{return state->complete || state->reflexive>0;});
            success=state->reflexive>0;
            std::cout<<"STUN_PROBE host_candidates="<<state->host<<" srflx_candidates="<<state->reflexive
                <<" elapsed_ms="<<std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-begin).count()
                <<" result="<<(success?"PASS":"FAIL")<<"\n";
        }
        channel->close();peer->close();channel.reset();peer.reset();
    } catch(const std::exception&) {
        std::cerr<<"STUN_PROBE failed; no credentials or candidate addresses printed\n";
    }
    rtc::Cleanup().wait();
    std::cout<<"Diagnostic only; Internet peer connection and video remain UNVERIFIED\n";
    return success?0:1;
}
