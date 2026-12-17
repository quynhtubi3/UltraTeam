#include "network/signaling.h"
#include "network/ownership.h"
#include "network/async_winhttp.h"
#include "network/local_stop_notice.h"
#include <iostream>
// TLS registration/teardown only. No capture, codecs, media or input injection.
namespace {
void saveProbe(const wchar_t* path,nova::net::Json& result){
    using namespace nova::net;const auto began=microseconds();
    while(asyncHttpContexts.load() && microseconds()-began<1000000)std::this_thread::sleep_for(std::chrono::milliseconds(2));
    result["callbackDrainMs"]=(microseconds()-began)/1000.0;result["callbackContextsLive"]=asyncHttpContexts.load();
    result["httpOpened"]=httpOpened.load();result["httpClosed"]=httpClosed.load();result["httpCloseFailures"]=httpCloseFailures.load();
    std::ofstream output{std::filesystem::path(path)};if(!output)throw std::runtime_error("Cannot write probe timing");output<<result.dump(2);
}
}
int wmain(int argc,wchar_t** argv){const char* stage="config";try{
    using namespace nova::net;
    if(argc!=3 && argc!=4)throw std::runtime_error("SignalingStopProbe config output.json [cycles]");
    const auto cycles=argc==4?std::stoul(argv[3]):1u;if(!cycles || cycles>10)throw std::runtime_error("Probe cycles must be 1..10");
    Json config;std::ifstream input{std::filesystem::path(argv[1])};input>>config;
    Json result,sample;desktopEvent=[&](Json event){if(event.value("type","")=="signaling-cleanup")sample["cleanup"]=std::move(event);};
    int64_t stopping=0;
    double maximum=0;
    for(unsigned cycle=0;cycle<cycles;++cycle){sample=Json::object();{
        stage="tls-constructor";Signaling signaling(config);stage="registration";const auto until=microseconds()+5000000;bool registered=false;
        while(signaling.open && microseconds()<until && !registered){
            while(auto message=signaling.messages.pop())if(message->value("type","")=="registered")registered=true;
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
        if(!registered)throw std::runtime_error("Probe registration unavailable");
        std::this_thread::sleep_for(std::chrono::milliseconds(200));
        stage="teardown";stopping=microseconds();
        if(config.value("testLocalStopNotice",false)){
            std::atomic_bool stop=true;Json grant={{"sessionId",std::string(32,'A')},{"nonce",std::string(64,'B')}},pending;LocalStopReceipt receipt;
            {LocalStopNotice<Signaling> notice(signaling,stop,grant,pending,receipt);}
            sample["localStopSent"]=receipt.sent;sample["localStopConfirmed"]=receipt.confirmed;
            sample["confirmationTimedOut"]=receipt.confirmationTimedOut;sample["connectionClosed"]=receipt.connectionClosed;
            sample["confirmationWaitUs"]=receipt.confirmationWaitUs;
        }
        signaling.interrupt();
    }
    sample["stopTotalMs"]=(microseconds()-stopping)/1000.0;maximum=std::max(maximum,sample["stopTotalMs"].get<double>());
    const auto drain=microseconds();while(asyncHttpContexts.load() && microseconds()-drain<1000000)std::this_thread::sleep_for(std::chrono::milliseconds(2));
    sample["callbackContextsLive"]=asyncHttpContexts.load();result["runs"].push_back(sample);
    }
    result["stopTotalMs"]=maximum;result["cleanup"]=sample.at("cleanup");
    saveProbe(argv[2],result);
    desktopEvent={};std::cout<<"SIGNALING_STOP_PROBE_COMPLETE no_capture=1 no_video=1 no_input=1\n";return 0;
}catch(const nova::Error& e){std::cerr<<"SIGNALING_STOP_PROBE_FAILED stage="<<stage<<" hresult="<<static_cast<unsigned long>(e.hr)<<" (configuration omitted)\n";if(argc>=3)try{auto result=nova::net::Json{{"failed",true},{"stage",stage}};saveProbe(argv[2],result);}catch(...){}return 1;}
catch(const std::exception&){std::cerr<<"SIGNALING_STOP_PROBE_FAILED stage="<<stage<<" (configuration omitted)\n";if(argc>=3)try{auto result=nova::net::Json{{"failed",true},{"stage",stage}};saveProbe(argv[2],result);}catch(...){}return 1;}}
