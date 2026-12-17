#include "network/control_scope.h"
#include "network/input.h"
#include "network/control_commands.h"
#include <iostream>
using namespace nova::net;
namespace {
void require(bool ok){if(!ok)throw std::runtime_error("Wire control scope contract failed");}
template<class F>void rejects(F f){bool rejected=false;try{f();}catch(const std::runtime_error&){rejected=true;}require(rejected);}
}
int main(){try{
    ControlCommandBridge commands;require(!commands.submit(1,ControlAction::Grant));auto first=commands.enable();
    for(int i=0;i<4;++i)require(commands.submit(first,ControlAction::Request));require(!commands.submit(first,ControlAction::Request));
    commands.disable();require(!commands.pop());auto next=commands.enable();require(next>first);require(!commands.submit(first,ControlAction::Grant));
    require(commands.submit(next,ControlAction::Revoke));auto command=commands.pop();require(command && command->ownerEpoch==next && command->action==ControlAction::Revoke);
    require(!controlAction("execute"));auto intent=controlIntent();require(controlHex(intent,32));require(intent!=controlIntent());
    const std::string oldToken(64,'A'),newToken(64,'B');
    InputControlScope cold;require(!cold.accepts(Json{{"t","release"}}));
    InputControlScope legacy;legacy.initialize(false,"",0,true);Json plain={{"t","release"}};require(legacy.stamp(plain) && plain==Json{{"t","release"}});require(legacy.accepts(plain));
    InputControlScope host,viewer;host.initialize(true,oldToken,0,true);viewer.initialize(true,oldToken,0,true);
    Json old={{"t","key"},{"vk",65},{"down",true}};require(viewer.stamp(old) && host.accepts(old));
    for(auto bad:{Json{{"t","release"}},Json{{"t","release"},{"controlToken",newToken},{"controlEpoch",uint64_t{0}}},Json{{"t","release"},{"controlToken",oldToken},{"controlEpoch",-1}}})require(!host.accepts(bad));
    require(host.revoke(1));require(!host.accepts(old));Json release={{"t","release"},{"controlToken",oldToken},{"controlEpoch",uint64_t{0}}};require(!host.accepts(release));
    require(viewer.revoke(1));require(!viewer.stamp(plain));host.commit(newToken,2);viewer.commit(newToken,2);
    Json current={{"t","mouse"},{"a","up"},{"x",0.5},{"y",0.5},{"b",0}};require(viewer.stamp(current) && host.accepts(current));
    require(!host.revoke(1));require(host.accepts(current));require(!host.accepts(old));
    rejects([&]{host.commit(oldToken,2);});rejects([&]{host.commit("invalid",3);});rejects([&]{host.initialize(false,"",0,false);});
    InputControlScope viewOnly;viewOnly.initialize(true,"",0,false);require(!viewOnly.accepts(current));require(!viewOnly.stamp(plain));
    rejects([&]{InputControlScope x;x.initialize(true,oldToken,0,false);});rejects([&]{InputControlScope x;x.initialize(true,"",0,true);});
    rejects([&]{InputControlScope x;x.initialize(false,oldToken,0,true);});
    rejects([&]{host.commit(newToken,UINT64_MAX);});
    InputQueue<1> queue;Json text={{"t","text"},{"text","fixture"},{"request",uint64_t{1}},{"epoch",uint64_t{1}},{"_nativeAuthority",uint64_t{9}}};
    require(viewer.stamp(text));require(queue.push(text,100));require(!queue.push(text,101));
    auto reset=queue.pop(102);require(reset && reset->at("t")=="release" && reset->at("_nativeAuthority")==9 && host.accepts(*reset));
    require(queue.push(text,200));reset=queue.pop(200+InputQueue<1>::MaxAgeUs+1);require(reset && host.accepts(*reset));
    require(queue.push(text,300));auto mixed=text;mixed["controlToken"]=oldToken;require(!queue.push(mixed,301));reset=queue.pop(302);require(reset && !host.accepts(*reset));
    std::cout<<"CONTROL_SCOPE_PASS initial/legacy admission, per-packet scope, revoke/regrant, stale ups and homogeneous queue resets; no transport or SendInput\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
