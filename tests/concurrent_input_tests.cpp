#include "network/shared_host_input.h"
#include "network/host_control_lease.h"
#include "network/control_release.h"
#include <iostream>
using namespace nova::net;
namespace {
void require(bool value,const char* label){if(!value)throw std::runtime_error(label);}
struct Fake {
    unsigned downs=0,ups=0,moves=0,buttonsDown=0,buttonsUp=0,text=0,unicodeUps=0;
    bool failUp=false;UINT textResult=2;
    InputInjector injector(){InputInjector i;
        i.move=[this](POINT){++moves;return true;};i.wheel=[](int){return true;};
        i.key=[this](WORD,bool down){if(down)++downs;else{++ups;if(failUp)return false;}return true;};
        i.button=[this](int,bool down){if(down)++buttonsDown;else{++buttonsUp;if(failUp)return false;}return true;};
        i.unicodePair=[this](WORD){++text;return textResult;};i.unicodeUp=[this](WORD){++unicodeUps;return !failUp;};return i;
    }
};
void policy(){
    Fake os;ConcurrentInputLedger state;std::vector<std::unique_ptr<ConcurrentInputParticipant>> clients;
    for(unsigned slot=0;slot<4;++slot){clients.push_back(std::make_unique<ConcurrentInputParticipant>(state,slot,os.injector()));require(clients.back()->acquire(),"four controllers admitted");}
    ConcurrentInputParticipant duplicate(state,0,os.injector());require(!duplicate.acquire(),"duplicate slot rejected");
    for(unsigned i=0;i<4;++i)require(clients[i]->key(i%2?VK_LCONTROL:VK_CONTROL,true),"shared modifier down");
    require(os.downs==1,"one physical down for four owners");
    require(clients[0]->key(VK_CONTROL,false),"generic/left ownership alias");
    require(os.ups==0,"one release preserves three holders");
    require(clients[0]->key('Z',false) && os.ups==0,"unowned up does not release local or peer key");
    require(clients[0]->unicodePair(L'a')==0 && os.text==0,"text cannot use another participant modifier");
    for(unsigned i=1;i<4;++i)require(clients[i]->release(),"independent cleanup");
    require(os.ups==1,"last holder releases OS modifier");
    require(clients[0]->unicodePair(L'a')==2 && os.text==1,"text after cleanup");
    require(clients[0]->release(),"last participant cleanup");
    require(duplicate.acquire(),"fresh generation can reuse clean slot");
    require(!clients[0]->key('A',true),"old generation cannot inject after replacement");require(duplicate.release(),"replacement release");
    require(!state.poisoned,"clean sequence remains healthy");
}
void buttonsAndFailure(){
    Fake os;ConcurrentInputLedger state;ConcurrentInputParticipant a(state,0,os.injector()),b(state,1,os.injector());require(a.acquire()&&b.acquire(),"two slots");
    for(int button=0;button<3;++button){require(a.button(button,true)&&b.button(button,true),"both own button");require(a.button(button,false),"one release");}
    require(os.buttonsDown==3 && os.buttonsUp==0,"three shared buttons retained");require(a.release() && b.release(),"buttons cleanup");require(os.buttonsUp==3,"last button ups");
    require(a.acquire() && b.acquire() && a.key('A',true),"fresh ownership");os.failUp=true;
    require(!a.release() && state.poisoned,"failed OS up poisons cohort");require(!b.key('B',true),"poison blocks other controller presses");
    os.failUp=false;require(a.release() && b.release(),"bounded explicit cleanup can finish");require(state.poisoned,"cleanup never resets poison");require(!b.acquire(),"poison survives reacquisition");
}
void unicodeFailure(){
    Fake os;ConcurrentInputLedger state;ConcurrentInputParticipant a(state,0,os.injector()),b(state,1,os.injector());require(a.acquire()&&b.acquire(),"text slots");
    os.textResult=1;require(a.unicodePair(L'X')==1,"partial Unicode recorded");require(b.unicodePair(L'Y')==0,"partial Unicode excludes another commit");
    require(b.unicodeUp(L'X') && os.unicodeUps==0,"non-owner cannot release Unicode");
    require(a.release() && os.unicodeUps==1,"owner partial Unicode cleaned");require(b.release(),"text peer cleanup");
}
void mapped(){
    std::string host="ConcurrentFixture-"+std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64());Fake os;
    std::array<std::shared_ptr<SharedHostInput>,4> leases;std::array<std::unique_ptr<RemoteInput>,4> input;
    for(unsigned slot=0;slot<4;++slot){leases[slot]=std::make_shared<SharedHostInput>(host,slot,os.injector());require(leases[slot]->acquire(),"mapped slot admitted");input[slot]=std::make_unique<RemoteInput>(leases[slot]->injector());input[slot]->configure({0,0,1920,1080},true);}
    HostControlLease legacy(host);require(!legacy.acquire(),"legacy exclusive control blocked by cohort");
    for(auto& i:input)require(i->apply(Json{{"t","key"},{"vk",VK_SHIFT},{"down",true}}),"mapped RemoteInput down");
    require(os.downs==1,"cross-instance shared map deduplicates downs");
    for(unsigned slot=0;slot<3;++slot){require(input[slot]->disable(),"individual disable");leases[slot]->release(true);require(os.ups==0,"disable preserves remaining owner");}
    require(input[3]->disable(),"last disable");leases[3]->release(true);require(os.ups==1,"all-up after final disconnect");
    require(legacy.acquire(),"exclusive lease possible after clean cohort");legacy.release(true);
    require(input[0]->setInjector(os.injector()),"injector reset after cleanup");
}
void orphan(const std::string& host){Fake os;auto lease=std::make_shared<SharedHostInput>(host,1,os.injector());require(lease->acquire(),"orphan slot admitted");RemoteInput input(lease->injector());input.configure({0,0,100,100},true);require(input.apply(Json{{"t","key"},{"vk",'A'},{"down",true}}),"orphan fake key");ExitProcess(0);}
void orphanIdle(const std::string& host){Fake os;auto lease=std::make_shared<SharedHostInput>(host,1,os.injector());require(lease->acquire(),"idle orphan slot admitted");ExitProcess(0);}
void blockedTransaction(){
    Fake os;auto host="ConcurrentBlocked-"+std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64());
    auto a=std::make_shared<SharedHostInput>(host,0,os.injector()),b=std::make_shared<SharedHostInput>(host,1,os.injector());require(a->acquire()&&b->acquire(),"blocked fixture slots");RemoteInput input(b->injector());input.configure({0,0,100,100},true);
    std::atomic_bool entered=false,leave=false;bool acquired=false;
    std::thread holder([&]{auto injector=a->injector();acquired=injector.begin(false);entered=true;while(!leave)std::this_thread::sleep_for(std::chrono::milliseconds(1));if(acquired)injector.end();});
    while(!entered)std::this_thread::sleep_for(std::chrono::milliseconds(1));
    auto began=std::chrono::steady_clock::now();bool applied=input.apply(Json{{"t","key"},{"vk",'X'},{"down",true}});auto elapsed=std::chrono::steady_clock::now()-began;
    leave=true;holder.join();require(acquired && !applied && elapsed<std::chrono::seconds(2),"bounded lock wait fails closed");require(!b->healthy() && os.downs==0,"blocked transaction poisons without injecting");require(input.disable(),"blocked fixture cleanup");a->release(true);b->release(true);
}
void precreatedObject(){
    HANDLE token=nullptr;require(OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token)!=FALSE,"token for precreation fixture");DWORD bytes=0;GetTokenInformation(token,TokenUser,nullptr,0,&bytes);std::vector<BYTE> data(bytes);require(GetTokenInformation(token,TokenUser,data.data(),bytes,&bytes)!=FALSE,"fixture SID");CloseHandle(token);
    LPWSTR rawSid=nullptr;require(ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(data.data())->User.Sid,&rawSid)!=FALSE,"fixture SID text");std::wstring sid(rawSid);LocalFree(rawSid);
    auto host="ConcurrentAcl-"+std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64());auto name=L"Local\\3TView.HostControl."+sid+L"."+std::wstring(host.begin(),host.end())+L".shared-input-v1";
    PSECURITY_DESCRIPTOR descriptor=nullptr;require(ConvertStringSecurityDescriptorToSecurityDescriptorW(L"D:P(A;;GA;;;WD)",SDDL_REVISION_1,&descriptor,nullptr)!=FALSE,"world ACL fixture");SECURITY_ATTRIBUTES attributes{sizeof(attributes),descriptor,FALSE};
    HANDLE map=CreateFileMappingW(INVALID_HANDLE_VALUE,&attributes,PAGE_READWRITE,0,4096,name.c_str());LocalFree(descriptor);require(map!=nullptr,"precreated mapping");
    Fake os;bool rejected=false;try{auto lease=std::make_shared<SharedHostInput>(host,0,os.injector());}catch(const std::runtime_error&){rejected=true;}CloseHandle(map);require(rejected && os.downs==0,"world-accessible precreated mapping rejected before input");
}
void crash(){
    Fake os;auto host="ConcurrentCrash-"+std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64());
    auto lease=std::make_shared<SharedHostInput>(host,0,os.injector());require(lease->acquire(),"parent active");RemoteInput input(lease->injector());input.configure({0,0,100,100},true);
    wchar_t exe[MAX_PATH]{};GetModuleFileNameW(nullptr,exe,MAX_PATH);auto command=L"\""+std::wstring(exe)+L"\" --orphan "+std::wstring(host.begin(),host.end());
    STARTUPINFOW startup{sizeof(startup)};PROCESS_INFORMATION process{};
    require(CreateProcessW(nullptr,command.data(),nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,nullptr,&startup,&process)!=FALSE,"fixture child spawn");CloseHandle(process.hThread);
    DWORD wait=WaitForSingleObject(process.hProcess,10000),exit=1;if(wait==WAIT_TIMEOUT)TerminateProcess(process.hProcess,2);GetExitCodeProcess(process.hProcess,&exit);CloseHandle(process.hProcess);
    require(wait==WAIT_OBJECT_0 && exit==0,"fixture child exited without destructors");
    require(!input.apply(Json{{"t","key"},{"vk",'B'},{"down",true}}),"dead owner blocks new input");require(!lease->healthy() && os.downs==0,"poison signaled without guessing key up");
    require(input.disable(),"healthy participant clears its own state");lease->release(true);
    auto replacement=std::make_shared<SharedHostInput>(host,1,os.injector());require(!replacement->acquire(),"automatic replacement cannot reset poison");
}
void crashIdle(){
    Fake os;auto host="ConcurrentIdleCrash-"+std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64());
    auto lease=std::make_shared<SharedHostInput>(host,0,os.injector());require(lease->acquire(),"survivor active");RemoteInput input(lease->injector());input.configure({0,0,100,100},true);
    wchar_t exe[MAX_PATH]{};GetModuleFileNameW(nullptr,exe,MAX_PATH);auto command=L"\""+std::wstring(exe)+L"\" --orphan-idle "+std::wstring(host.begin(),host.end());
    STARTUPINFOW startup{sizeof(startup)};PROCESS_INFORMATION process{};
    require(CreateProcessW(nullptr,command.data(),nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,nullptr,&startup,&process)!=FALSE,"idle child spawn");CloseHandle(process.hThread);
    DWORD wait=WaitForSingleObject(process.hProcess,10000);if(wait==WAIT_TIMEOUT)TerminateProcess(process.hProcess,2);DWORD exit=1;GetExitCodeProcess(process.hProcess,&exit);CloseHandle(process.hProcess);
    require(wait==WAIT_OBJECT_0 && exit==0,"idle child exited without destructors");
    require(input.apply(Json{{"t","key"},{"vk",'C'},{"down",true}}),"idle dead slot is reclaimed");require(lease->healthy() && os.downs==1,"idle exit never poisons the cohort");
    require(input.disable(),"idle survivor cleanup");lease->release(true);
    auto replacement=std::make_shared<SharedHostInput>(host,1,os.injector());require(replacement->acquire(),"reclaimed slot is reusable");replacement->release(true);
}
}
int wmain(int argc,wchar_t** argv){try{
    if(argc==3 && std::wstring(argv[1])==L"--orphan"){std::wstring host(argv[2]);orphan(std::string(host.begin(),host.end()));return 2;}
    if(argc==3 && std::wstring(argv[1])==L"--orphan-idle"){std::wstring host(argv[2]);orphanIdle(std::string(host.begin(),host.end()));return 2;}
    if(argc==3 && std::wstring(argv[1])==L"--parent-map"){
        std::wstring wideHost(argv[2]);std::string host(wideHost.begin(),wideHost.end());Fake os;
        auto lease=std::make_shared<SharedHostInput>(host,0,os.injector());require(lease->acquire(),"managed keeper map accepted");RemoteInput input(lease->injector());input.configure({0,0,100,100},true);
        require(input.apply(Json{{"t","key"},{"vk",'A'},{"down",true}}),"parent-map fake input");require(input.disable(),"parent-map cleanup");lease->release(true);require(os.downs==1&&os.ups==1,"parent-map fake transition counts");std::cout<<"MANAGED_PARENT_MAP_PASS fake_injectors_only\n";return 0;
    }
    policy();buttonsAndFailure();unicodeFailure();mapped();blockedTransaction();crash();crashIdle();precreatedObject();
    std::cout<<"CONCURRENT_INPUT_CONTRACTS_PASS four owners, aliases, cleanup, stale generations, partial Unicode, protected mapping, orphan fencing, idle slot reclaim; fake injectors only\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
