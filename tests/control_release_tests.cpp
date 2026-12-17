#include "network/input.h"
#include "network/host_control_lease.h"
#include "network/control_release.h"
#include "network/control_scope.h"
#include <thread>
#include <iostream>
#include <set>
using namespace nova::net;
namespace {
void require(bool value){if(!value)throw std::runtime_error("Control release contract failed");}
// All injection functions are replaced. This executable never calls SendInput.
struct Sink {
    static inline std::set<WORD> keys;static inline std::set<int> buttons;
    static inline int moves=0,unicode=0,failUps=0;
    static bool move(POINT){++moves;return true;}
    static bool button(int b,bool down){if(!down && failUps){--failUps;return false;}if(down)buttons.insert(b);else buttons.erase(b);return true;}
    static bool wheel(int){return true;}
    static bool key(WORD k,bool down){if(!down && failUps){--failUps;return false;}if(down)keys.insert(k);else keys.erase(k);return true;}
    static UINT pair(WORD){++unicode;return 2;}
    static bool up(WORD){return true;}
    static InputInjector adapter(){return {move,button,wheel,key,pair,up};}
    static void reset(){keys.clear();buttons.clear();moves=unicode=failUps=0;}
};
Json key(int vk,bool down){return {{"t","key"},{"vk",vk},{"down",down}};}
Json mouse(const char* action){return {{"t","mouse"},{"a",action},{"x",0.5},{"y",0.5},{"b",0}};}
std::string identity(int n){return "handoff-fixture-"+std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64())+"-"+std::to_string(n);}
void contender(const std::string& id,bool expectSuccess){
    bool acquired=false,poisoned=false;
    std::thread worker([&]{HostControlLease lease(id);try{acquired=lease.acquire();if(acquired)lease.release(true);}catch(const std::runtime_error&){poisoned=true;}});
    worker.join();require(expectSuccess?acquired:!acquired&&poisoned);
}
}
int main(){try{
    {
        Sink::reset();RemoteInput input(Sink::adapter());InputControlScope scope,viewer;
        const std::string oldToken(64,'A'),nextToken(64,'B');scope.initialize(true,oldToken,0,true);viewer.initialize(true,oldToken,0,true);
        input.configure({0,0,1280,720},true);const auto oldGeneration=input.generation();
        auto old=key('A',true);require(viewer.stamp(old));require(input.apply(old,1000,[&]{return scope.accepts(old);},oldGeneration));
        require(scope.revoke(1));require(input.disable());scope.commit(nextToken,2);viewer.revoke(1);viewer.commit(nextToken,2);
        input.configure({0,0,1280,720},true);const auto current=input.generation();
        auto next=key('B',true);require(viewer.stamp(next));require(input.apply(next,2000,[&]{return scope.accepts(next);},current));
        // Neither a stale wire token with the CURRENT local generation nor a
        // fresh wire token with the OLD callback generation can inject/release.
        old["t"]="release";require(!input.apply(old,2000,[&]{return scope.accepts(old);},current));
        next["t"]="release";require(!input.apply(next,2000,[&]{return scope.accepts(next);},oldGeneration));
        require(Sink::keys.contains('B'));require(input.disable());require(Sink::keys.empty());
    }
    {
        Sink::reset();RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);
        auto generation=input.generation();require(input.apply(key('A',true)));
        auto stamped=[&](uint64_t epoch){return Json{{"t","text"},{"text","queued"},{"request",uint64_t{1}},{"epoch",uint64_t{1}},{"_nativeAuthority",epoch}};};
        InputQueue<1> queue;require(queue.push(stamped(generation),100));require(!queue.push(stamped(generation),101));
        auto reset=queue.pop(102);require(reset && reset->at("t")=="release" && reset->at("_nativeAuthority")==generation);
        require(input.apply(*reset,1000,[]{return true;},reset->at("_nativeAuthority").get<uint64_t>()));require(Sink::keys.empty());
        require(input.apply(mouse("down")));require(queue.push(stamped(generation),200));
        reset=queue.pop(200+InputQueue<1>::MaxAgeUs+1);require(reset && reset->at("_nativeAuthority")==generation);
        require(input.apply(*reset,2000,[]{return true;},generation));require(Sink::buttons.empty());
        require(queue.push(stamped(generation),300));require(!queue.push(stamped(generation+1),301));
        reset=queue.pop(302);require(reset && !reset->contains("_nativeAuthority")); // Mixed generations fail closed.
        require(queue.push(Json{{"t","release"},{"_nativeAuthority",generation}},400));
        reset=queue.pop(401);require(reset && reset->at("_nativeAuthority")==generation);
        require(input.disable());
    }
    {
        Sink::reset();RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);
        const auto old=input.generation();require(input.apply(key('A',true),1000,[]{return true;},old));
        require(input.disable());input.configure({0,0,1280,720},true);const auto current=input.generation();
        require(current>old);require(input.apply(key('B',true),2000,[]{return true;},current));require(input.apply(mouse("down"),2000,[]{return true;},current));
        const int moves=Sink::moves;
        // Old key-up/release must not release a newly owned key/button. An old
        // text commit must not type into the successor's authorization.
        for(auto event:{key('B',false),key('C',true),mouse("up"),mouse("move"),Json{{"t","release"}},Json{{"t","text"},{"text","old"},{"request",uint64_t{1}},{"epoch",uint64_t{1}}}})
            require(!input.apply(event,2000,[]{return true;},old));
        require(Sink::keys.contains('B') && Sink::buttons.contains(0) && Sink::moves==moves && !Sink::unicode);
        require(!input.apply(Json{{"t","release"}},2000,[]{return false;},current));
        require(Sink::keys.contains('B'));require(input.disable());require(Sink::keys.empty() && Sink::buttons.empty());
    }
    {
        Sink::reset();RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);
        std::atomic_bool captured=false,proceed=false;bool applied=true;
        std::thread callback([&]{auto generation=input.generation();captured=true;while(!proceed)std::this_thread::yield();applied=input.apply(key('A',true),1000,[]{return true;},generation);});
        while(!captured)std::this_thread::yield();require(input.disable());input.configure({0,0,1280,720},true);proceed=true;callback.join();
        require(!applied && Sink::keys.empty());require(input.disable());
    }
    {
        Sink::reset();auto id=identity(1);HostControlLease lease(id);require(lease.acquire());
        RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);require(input.apply(key('A',true)));require(input.apply(mouse("down")));
        bool fenced=false;auto receipt=releaseController(input,lease,[&]{require(Sink::keys.contains('A') && Sink::buttons.contains(0));fenced=true;return true;});
        require(fenced && receipt.complete() && !lease.owns() && receipt.nativeGeneration==input.generation());
        require(Sink::keys.empty() && Sink::buttons.empty());contender(id,true);
    }
    {
        Sink::reset();auto id=identity(2);HostControlLease lease(id);require(lease.acquire());
        RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);require(input.apply(key('A',true)));Sink::failUps=10;
        const auto generation=input.generation();auto receipt=releaseController(input,lease,[]{return true;});
        require(!receipt.complete() && !receipt.keysReleased && !receipt.buttonsReleased && receipt.osLeaseReleased);
        require(input.generation()==generation+3 && Sink::failUps==7);contender(id,false);
        Sink::failUps=0;require(input.disable()); // Retry does not clear poison.
        contender(id,false);
    }
    {
        Sink::reset();auto id=identity(3);HostControlLease lease(id);require(lease.acquire());
        RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);require(input.apply(key('A',true)));Sink::failUps=2;
        auto receipt=releaseController(input,lease,[]{return true;});require(receipt.complete());contender(id,true);
    }
    {
        Sink::reset();auto id=identity(4);HostControlLease lease(id);require(lease.acquire());
        RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);require(input.apply(key('A',true)));
        auto receipt=releaseController(input,lease,[]()->bool{throw std::runtime_error("fixture fence exception");});
        require(!receipt.complete() && !receipt.epochFenced && receipt.keysReleased && receipt.osLeaseReleased);contender(id,false);
    }
    {
        struct RejectedLease{bool owns()const noexcept{return true;}void release(bool){throw std::runtime_error("fixture release exception");}} lease;
        Sink::reset();RemoteInput input(Sink::adapter());input.configure({0,0,1280,720},true);
        auto receipt=releaseController(input,lease,[]{return true;});require(!receipt.complete() && !receipt.osLeaseReleased);
    }
    std::cout<<"CONTROL_RELEASE_PASS native generation fencing, stale callback/up/text rejection, bounded retries, real protected mutex/poison; fake injection only, no SendInput\n";
    return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
