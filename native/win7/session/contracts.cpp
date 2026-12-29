#include "network/signaling.h"
using namespace nova::net;
static bool reply(Signaling& s,const char* expected) {
    auto until=microseconds()+5000000;
    while(microseconds()<until && s.open) {
        auto value=s.messages.pop();
        if(value)return value->at("type")==expected;
        Sleep(10);
    }
    return false;
}
int wmain(int argc,wchar_t** argv){
    if(argc!=3)return 2;
    try{
        Signaling::bindOwner(argv[1],std::stoul(argv[2]));
        Json cfg={{"role","viewer"},{"url","wss://test.invalid/ws"},{"token","fixture"},{"deviceId","dummy"}};
        Signaling first(cfg);
        if(!reply(first,"registered"))return 3;
        Json dummy={{"nonce","local-only"}};
        {
            Signaling second(cfg,nullptr,&dummy);
            if(!reply(second,"reply"))return 4;
        }
        first.send({{"type","again"}});
        if(!reply(first,"still-open"))return 5;
        try{first.send({{"type",std::string(65536,'x')}});return 6;}catch(const std::runtime_error&){}
        first.interrupt();
        return 0;
    }catch(...){return 7;}
}
