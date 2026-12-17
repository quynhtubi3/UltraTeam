#include "network/ownership.h"
#include "network/signaling.h"
#include "codec.h"
#include <rtc/rtc.hpp>
#include "handle_trace.h"
// Component isolation only: no Desktop Duplication, frame generation, media send,
// remote input, or media acceptance claim. Credential/TLS rules are unchanged.
int wmain(int argc,wchar_t** argv){try {
    using namespace nova;using namespace nova::net;
    if(argc<4)throw std::runtime_error("ResourceProbe <com|mf|gpu|encoder|encoder-shared|decoder|rtc|signaling> cycles output.csv [device-config]");
    std::wstring mode=argv[1];unsigned cycles=std::stoul(argv[2]);if(!cycles || cycles>50)throw std::runtime_error("Cycles must be 1..50");
    auto output=std::filesystem::path(argv[3]);if(!output.parent_path().empty())std::filesystem::create_directories(output.parent_path());ResourceAudit audit(true,output);HandleTrace trace(output,mode==L"signaling");
    Json config;if(mode==L"signaling"){if(argc!=5)throw std::runtime_error("Secure signaling configuration required");std::ifstream file(argv[4]);file>>config;}
    std::unique_ptr<ComRuntime> sharedRuntime;if(mode==L"encoder-shared")sharedRuntime=std::make_unique<ComRuntime>();
    std::cout<<"COMPONENT_ISOLATION no_capture=1 no_video=1\n";
    audit.sample("process_start");
    for(unsigned i=0;i<cycles;++i){
        auto before="before_"+std::to_string(i),inside="inside_"+std::to_string(i),after="after_"+std::to_string(i);audit.sample(before.c_str());
        if(mode==L"com"){check(CoInitializeEx(nullptr,COINIT_MULTITHREADED),"COM probe");audit.sample(inside.c_str());CoUninitialize();}
        else if(mode==L"mf" || mode==L"gpu" || mode==L"encoder" || mode==L"encoder-shared" || mode==L"decoder") {
            std::unique_ptr<ComRuntime> runtime;if(!sharedRuntime)runtime=std::make_unique<ComRuntime>();
            if(mode==L"mf")audit.sample(inside.c_str());
            else {Graphics graphics;graphics.initialize(0);Options options;options.allowSoftware=true;
                if(mode==L"gpu")audit.sample(inside.c_str());
                else {Codec codec;if(mode==L"encoder" || mode==L"encoder-shared")codec.encoder(graphics,options);else {auto type=Codec::h264Type(options);codec.decoder(graphics,options,type.Get());}audit.sample(inside.c_str());}
            }
        } else if(mode==L"rtc") {
            {rtc::Configuration configuration;configuration.disableFingerprintVerification=false;configuration.disableAutoNegotiation=true;auto pc=std::make_shared<rtc::PeerConnection>(configuration);audit.sample(inside.c_str());pc->close();}
            rtc::Cleanup().wait();
        } else if(mode==L"signaling") {
            Signaling signaling(config,&audit);auto until=microseconds()+5000000;bool registered=false;
            while(!registered && signaling.open && microseconds()<until){while(auto message=signaling.messages.pop())if(message->at("type")=="registered")registered=true;std::this_thread::sleep_for(std::chrono::milliseconds(5));}
            if(!registered)throw std::runtime_error("Probe registration failed");audit.sample(inside.c_str());
        } else throw std::runtime_error("Unknown isolation mode");
        std::this_thread::sleep_for(std::chrono::milliseconds(200));audit.sample(after.c_str());
    }
    sharedRuntime.reset();audit.sample("after_runtime_shutdown");
    std::this_thread::sleep_for(std::chrono::seconds(3));audit.sample("idle_after_3s");
    if(mode==L"signaling"){std::this_thread::sleep_for(std::chrono::seconds(27));audit.sample("idle_after_30s");}
    trace.dump(audit.events());return 0;
}catch(const std::exception& e){std::cerr<<"RESOURCE PROBE FAILED: "<<e.what()<<'\n';return 2;}}
