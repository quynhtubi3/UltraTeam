#include "network/cursor_presentation.h"
#include "network/input.h"
#include "network/scheduler.h"
#include "media_wait.h"
#include <limits>
#include <thread>

using namespace nova::net;
namespace {
// Test adapter only. These tests never call SendInput or manipulate the OS cursor.
struct Sink {
    static inline std::set<WORD> keys;
    static inline std::set<int> buttons;
    static inline int moveCalls=0,releaseFailures=0;
    static inline bool rejectMove=false;
    static inline std::wstring unicode;static inline UINT pairResult=2;
    static inline POINT lastMove{};
    static bool move(POINT point){lastMove=point;++moveCalls;return !rejectMove;}
    static bool button(int value,bool down){if(!down && releaseFailures){--releaseFailures;return false;}if(down)buttons.insert(value);else buttons.erase(value);return true;}
    static bool wheel(int){return true;}
    static bool key(WORD value,bool down){if(!down && releaseFailures){--releaseFailures;return false;}if(down)keys.insert(value);else keys.erase(value);return true;}
    static UINT unicodePair(WORD unit){if(pairResult==2)unicode.push_back(static_cast<wchar_t>(unit));return pairResult;}
    static bool unicodeUp(WORD){if(releaseFailures){--releaseFailures;return false;}return true;}
    static void reset(){keys.clear();buttons.clear();moveCalls=0;releaseFailures=0;rejectMove=false;unicode.clear();pairResult=2;}
    static InputInjector adapter(){return {move,button,wheel,key,unicodePair,unicodeUp};}
};
Json key(int vk,bool down){return {{"t","key"},{"vk",vk},{"down",down}};}
Json mouse(const char* action,double x=0.5,double y=0.5){return {{"t","mouse"},{"a",action},{"x",x},{"y",y},{"b",0}};}
}
int main(int argc,char** argv){try{
    if(argc==2 && std::string_view(argv[1])=="--measure-media-wait"){
        using namespace std::chrono;
        nova::MediaWait wait;
        // Interleave the two waits. Treat timing as an observation, never
        // make a correctness test depend on local scheduler load.
        for(int requested:{1,4}){
            std::vector<int64_t> measured[2];
            for(int i=0;i<160;++i)for(int j=0;j<2;++j){
                const auto kind=(i+j)%2;
                const auto start=steady_clock::now();
                if(kind)wait.pause(milliseconds(requested));
                else std::this_thread::sleep_for(milliseconds(requested));
                measured[kind].push_back(duration_cast<std::chrono::microseconds>(steady_clock::now()-start).count());
            }
            for(int j=0;j<2;++j){
                auto& v=measured[j];
                std::sort(v.begin(),v.end());
                std::cout<<"MEDIA_WAIT mode="<<(j?"worker":"sleep")<<" requested_ms="<<requested
                         <<" high_resolution="<<(j && wait.highResolution())<<" samples="<<v.size()
                         <<" median_us="<<v[v.size()/2]<<" p95_us="<<v[(v.size()*95-1)/100]
                         <<" max_us="<<v.back()<<'\n';
            }
        }
        return 0;
    }
    if(argc==2 && std::string_view(argv[1])=="--measure-four-pumps"){
        // One visible Viewer and three occluded Viewers. No device input,
        // capture, codec or network. Keep input notification in both runs.
        struct Sample {
            PeerWake frame;
            std::atomic<int64_t> posted{0};
            std::vector<int64_t> waits;
            unsigned loops=0;
        };
        for(bool events:{false,true,true,false}){
            Sample pumps[4],input;
            std::atomic<bool> done=false;
            std::atomic<unsigned> started=0;
            std::vector<std::jthread> workers;
            for(int i=0;i<4;++i)workers.emplace_back([&,i](std::stop_token stop){
                PollWait wait;
                auto& p=pumps[i];
                HANDLE ready=events?p.frame.handle():nullptr;
                bool dequeued=false;
                ++started;
                while(!done && !stop.stop_requested()){
                    wait.pause(mediaPollMs(i!=0,ready,dequeued),i==0?input.frame.handle():nullptr,ready);
                    ++p.loops;
                    auto collect=[](Sample& s){
                        auto t=s.posted.exchange(0);
                        if(t)s.waits.push_back(microseconds()-t);
                        return t!=0;
                    };
                    if(i==0)collect(input);
                    dequeued=collect(p);
                }
            });
            while(started!=4)std::this_thread::yield();
            auto post=[](Sample& s,bool signal){
                int64_t zero=0;
                if(s.posted.compare_exchange_strong(zero,microseconds()) && signal)s.frame.notify();
            };
            // Avoid coarse Sleep ticks bunching two simulated inputs together.
            PollWait source;
            auto start=microseconds();
            auto waitUntil=[&](int64_t target){
                const auto left=target-microseconds();
                if(left>0)source.pause(static_cast<int>((left+999)/1000));
            };
            for(int j=1;j<=360;++j){
                const auto target=start+j*1000000LL/120;
                waitUntil(target);
                post(input,true);
                if(j%4==0){
                    // Frame arrivals must not piggyback on the input wake.
                    waitUntil(target+4000);
                    for(auto& p:pumps)post(p,events);
                }
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
            done=true;
            for(auto& worker:workers)worker.join();
            unsigned loops=0;
            std::vector<int64_t> hidden;
            for(auto& p:pumps){
                loops+=p.loops;
                if(&p!=pumps)hidden.insert(hidden.end(),p.waits.begin(),p.waits.end());
            }
            auto report=[](const char* name,std::vector<int64_t>& samples){
                if(samples.empty())throw std::runtime_error("No pump measurements");
                std::sort(samples.begin(),samples.end());
                std::cout<<" "<<name<<"_n="<<samples.size()<<" "<<name<<"_p95_us="<<samples[(samples.size()-1)*95/100];
            };
            std::cout<<"PUMP events="<<events<<" loops="<<loops;
            report("input",input.waits);report("visible",pumps[0].waits);report("hidden",hidden);
            std::cout<<std::endl;
        }
        return 0;
    }
    if(argc==2 && std::string_view(argv[1])=="--measure-ready-wait"){
        // Isolate only the wait after an event arrived during media processing.
        // No actual input, transport, codec or desktop capture in this measurement.
        PollWait timer;
        auto wake=viewerInputWake();
        if(!wake)throw std::runtime_error("No test event");
        std::vector<int64_t> regular,ready;
        for(int i=0;i<128;++i){
            auto sample=[&](bool signal){
                if(signal && !SetEvent(wake))throw std::runtime_error("Test wake failed");
                auto start=microseconds();
                timer.pause(1,signal?wake:nullptr);
                (signal?ready:regular).push_back(microseconds()-start);
            };
            sample(i%2==0);sample(i%2!=0);
        }
        for(auto list:{&regular,&ready}){
            std::sort(list->begin(),list->end());
            std::cout<<(list==&regular?"timer":"ready")<<" n=128 median_us="<<(*list)[64]<<" p95_us="<<(*list)[121]<<'\n';
        }
        return 0;
    }
    for(WORD vk: {VK_LEFT,VK_UP,VK_RIGHT,VK_DOWN,VK_HOME,VK_END,VK_PRIOR,VK_NEXT,VK_INSERT,VK_DELETE}){
        for(bool down: {false,true}){
            const auto input=detail::keyEvent(vk,down,0x48);
            if(!(input.ki.dwFlags&KEYEVENTF_EXTENDEDKEY) || bool(input.ki.dwFlags&KEYEVENTF_KEYUP)==down)return 1;
        }
    }
    if(detail::keyEvent(VK_NUMPAD8,true,0x48).ki.dwFlags&KEYEVENTF_EXTENDEDKEY)return 1;
    {
        if(cursorFreeFramePresented({},123) || cursorFreeFramePresented(123,{}) ||
           cursorFreeFramePresented(123,122) || !cursorFreeFramePresented(123,123) ||
           !cursorFreeFramePresented(0xfffffff0u,10u) || cursorFreeFramePresented(10u,0xfffffff0u))
            throw std::runtime_error("Cursor must wait for presentation of a clean RTP frame");
        auto hide=[](bool embedded,bool presented,bool client,int x,int y){return hideLocalVideoCursor(embedded,presented,client,x,y,1920,1080,1000,1000);};
        if(!hide(true,true,true,500,500)||hide(true,false,true,500,500)||hide(false,true,true,500,500)||hide(true,true,false,500,500)||hide(true,true,true,500,10)||hide(true,true,true,-1,500))throw std::runtime_error("Local cursor viewport policy failed");
        viewerVideoPresented=true;viewerLocalCursor=true;resetViewerInput();if(viewerVideoPresented||viewerLocalCursor)throw std::runtime_error("Cursor state survived reset");
        enableViewerControl(true);viewerLocalCursor=true;enableViewerControl(true);if(viewerLocalCursor)throw std::runtime_error("Local cursor survived re-authorization");resetViewerInput();
        if(!skipPointerOnlyFrame(true,true,false,true)||skipPointerOnlyFrame(true,true,true,true)||
           skipPointerOnlyFrame(true,false,false,true)||skipPointerOnlyFrame(false,true,false,true)||
           skipPointerOnlyFrame(true,true,false,false))throw std::runtime_error("Pointer-only frame policy failed");
    }
    int checks=0;auto require=[&](bool ok){++checks;if(!ok)throw std::runtime_error("Input contract failed at check "+std::to_string(checks));};
    {
        auto epoch=enableViewerControl(true);
        require(setViewerFocused(true,10));
        PollWait wait;
        PeerWake frame,other;
        require(frame.handle() && other.handle());
        require(mediaPollMs(true,nullptr)==1 && mediaPollMs(false,frame.handle())==1 && mediaPollMs(true,frame.handle())==8);
        require(mediaPollMs(true,frame.handle(),true)==1);
        DelayReservoir measurements;
        for(int i=0;i<8192;++i)measurements.observe(i);
        require(measurements.values().size()==8192 && measurements.values().back()==8191);
        for(int i=8192;i<2592000;++i)measurements.observe(i); // 24 hours at 30 fps
        require(measurements.values().size()==8192 && measurements.count()==2592000);
        const auto median=nova::percentile(measurements.values(),0.5);
        require(median>1200000 && median<1400000);
        frame.notify();frame.notify();
        require(WaitForSingleObject(other.handle(),0)==WAIT_TIMEOUT);
        require(!wait.pause(100,nullptr,frame.handle()));
        require(WaitForSingleObject(frame.handle(),0)==WAIT_TIMEOUT);
        other.notify();frame.notify();
        require(wait.pause(100,other.handle(),frame.handle()));
        require(WaitForSingleObject(frame.handle(),0)==WAIT_OBJECT_0);
        auto wake=viewerInputWake();require(wake!=nullptr);
        require(wait.pause(1000,wake));
        require(!wait.pause(1,wake)); // auto reset, no busy loop
        require(queueViewerInput(key('A',true),900,epoch,10));
        require(wait.pause(1000,wake));
        require(setViewerFocused(false,11));
        require(wait.pause(1000,wake));
        require(!queueViewerInput(key('A',true),900,epoch,10));
        require(!wait.pause(1,wake)); // stale input must not wake the worker
        require(!setViewerFocused(true,10));require(!viewerFocused);
        require(setViewerFocused(true,12));
        require(!queueViewerInput(key('A',true),900,epoch,10)); // late command after reselect
        require(!queueViewerInput(key('A',false),900,epoch,10));
        require(queueViewerInput(key('A',true),900,epoch,12));
        require(viewerInputQueue.pop()->at("t")=="release");
        require(viewerInputQueue.pop()->at("t")=="key");
        require(queueViewerInput(key('B',true),900,epoch,12));auto popped=viewerInputQueue.pop();require(popped.has_value());
        require(setViewerFocused(false,13));require(setViewerFocused(true,14));
        int sends=0;auto send=[&](const Json& wire){++sends;require(!wire.contains("ownerFocus"));return true;};
        require(dispatchViewerInput(*popped,send)==InputDispatch::Stale);require(sends==0);
        require(dispatchViewerInput(Json{{"t","release"}},send)==InputDispatch::Sent);
        require(queueViewerInput(key('C',true),900,epoch,14));viewerInputQueue.pop(); // release barrier
        auto current=viewerInputQueue.pop();require(current.has_value());
        require(dispatchViewerInput(*current,send)==InputDispatch::Sent);require(sends==2);
        // A congested file transfer may fill SCTP after a key-down. The
        // key-up stays queued and gets exactly one dispatch when writable.
        auto live=[] {return true;};
        require(queueViewerInput(key('D',true),901,epoch,14));
        require(queueViewerInput(key('D',false),902,epoch,14));
        std::vector<bool> transitions;
        auto record=[&](const Json& value){
            require(value.at("vk")=='D' && !value.contains("ownerFocus"));
            transitions.push_back(value.at("down").get<bool>());return true;
        };
        require(drainViewerInput(live,[&]{return transitions.empty();},record)==InputDrain::Blocked);
        require(viewerInputQueue.size()==1 && transitions==std::vector<bool>{true});
        require(drainViewerInput(live,live,record)==InputDrain::Drained);
        require(viewerInputQueue.size()==0 && transitions==std::vector<bool>({true,false}));
        require(queueViewerInput(key('E',true),903,epoch,14));
        require(drainViewerInput([]{return false;},live,send)==InputDrain::Inactive && sends==2);
        require(setViewerFocused(false,15));
        require(drainViewerInput(live,live,[&](const Json& value){
            require(value.at("t")=="release");return true;
        })==InputDrain::Drained);
        viewerInputQueue.requestRelease();
        require(drainViewerInput(live,live,[](const Json&){return false;})==InputDrain::Failed);
        require(viewerInputQueue.size()==1 && viewerInputQueue.pop()->at("t")=="release");
        resetViewerInput();setViewerFocused(true);
    }
    {
        auto text=[](std::string value,uint64_t request=1,uint64_t epoch=1){return Json{{"t","text"},{"text",value},{"request",request},{"epoch",epoch}};};
        std::string vietnamese="Ti\xe1\xba\xbfng Vi\xe1\xbb\x87t";
        require(unicodeInputText(vietnamese)==std::optional<std::wstring>(L"Ti\x1ebfng Vi\x1ec7t"));
        require(!parseInput(text("\xc0\xaf")));require(!parseInput(text("\xed\xa0\x80")));
        require(!parseInput(text("a\n")));require(!parseInput(text(std::string(129,'a'))));
        require(!parseInput(text("")));require(!parseInput(text("a",0)));require(!parseInput(text("a",1,0)));
        require(unicodeInputText("\xf0\x9f\x98\x80")->size()==2);
        auto events=detail::unicodePairEvents(0x1ec7);
        require(events[0].type==INPUT_KEYBOARD && events[0].ki.wVk==0 && events[0].ki.wScan==0x1ec7 && events[0].ki.dwFlags==KEYEVENTF_UNICODE);
        require(events[1].ki.dwFlags==(KEYEVENTF_UNICODE|KEYEVENTF_KEYUP) && events[0].ki.dwExtraInfo==0x33545649 && events[1].ki.dwExtraInfo==0x33545649);
        Sink::reset();RemoteInput input(Sink::adapter(),300,100,5); // Text budget 5: vietnamese + 4 commits, then saturated.
        require(!input.apply(text(vietnamese),1000));require(Sink::unicode.empty());
        input.configure({0,0,1920,1080},true);require(input.apply(key(VK_CONTROL,true),1000));
        require(input.apply(text(vietnamese),1000));require(Sink::keys.empty());require(Sink::unicode==L"Ti\x1ebfng Vi\x1ec7t");
        for(int i=0;i<4;++i)require(input.apply(text("a"),1000));
        require(!input.apply(text("a"),1000));require(input.disable());
        require(!input.apply(text("a"),2000));
        Sink::reset();RemoteInput partial(Sink::adapter());partial.configure({0,0,1,1},true);
        Sink::pairResult=1;Sink::releaseFailures=1;require(!partial.apply(text("a"),3000));require(partial.releaseFailures==1);require(partial.disable());
        Sink::reset();RemoteInput zero(Sink::adapter());zero.configure({0,0,1,1},true);Sink::pairResult=0;require(!zero.apply(text("a"),3000));require(zero.disable());
        Sink::reset();RemoteInput cancelled(Sink::adapter());cancelled.configure({0,0,1,1},true);int permissionChecks=0;
        require(!cancelled.apply(text("abc"),3000,[&]{return ++permissionChecks<2;}));require(Sink::unicode==L"a");require(cancelled.disable());
        TextRequestFence fence;require(fence.accept(1));require(!fence.accept(1));require(!fence.accept(0));require(fence.accept(3));require(!fence.accept(2));
        InputQueue<2> q;require(q.push(text(vietnamese),100));require(q.pop(101)->at("text")==vietnamese);
        require(q.push(text("old"),200));require(q.pop(200+InputQueue<2>::MaxAgeUs+1)->at("t")=="release");
        auto epoch=enableViewerControl(true);require(!queueViewerInput(text("a",1,epoch),5000,epoch));
        viewerTextSupported=true;require(queueViewerInput(text("a",1,epoch),5000,epoch));
        resetViewerInput();auto fresh=enableViewerControl(true);viewerTextSupported=true;
        require(!queueViewerInput(text("a",2,epoch),5000,fresh));require(viewerInputQueue.size()==0);resetViewerInput();
    }
    {
        Sink::reset();RemoteInput input(Sink::adapter(),1,1);
        require(!input.apply(key(VK_SHIFT,true),1000));require(Sink::keys.empty());
        input.configure({0,0,1920,1080},true);
        require(input.apply(key(VK_SHIFT,true),1000));
        require(!input.apply(key('A',true),1000)); // Saturate the down/repeat budget.
        require(input.apply(key(VK_SHIFT,false),1000));require(Sink::keys.empty());
        require(input.apply(mouse("down"),1000));require(Sink::buttons.contains(0));
        require(!input.apply(mouse("move"),1000));
        Sink::rejectMove=true;
        require(input.apply(mouse("up"),1000)); // Release even if reposition fails.
        require(Sink::buttons.empty());require(input.disable());
    }
    {
        Sink::reset();RemoteInput input(Sink::adapter());input.configure({0,0,1920,1080},true);
        require(input.apply(mouse("down"),1000));Sink::releaseFailures=1;
        require(!input.disable());require(!Sink::buttons.empty());
        int moves=Sink::moveCalls;
        require(input.apply(mouse("up",0,0),1000)); // Cleanup only after revoke.
        require(Sink::moveCalls==moves && Sink::buttons.empty());
        require(!input.apply(key('A',true),1000));require(input.releaseFailures==1);
    }
    {
        Sink::reset();RemoteInput input(Sink::adapter());
        try{
            InputSessionScope scope(input);input.configure({-1920,0,0,1080},true);
            require(input.apply(key(VK_CONTROL,true),1000));require(input.apply(mouse("down"),1000));
            enableViewerControl(true);viewerSourceWidth=1920;viewerSourceHeight=1080;
            require(queueViewerInput(key('A',true),1000));Sink::releaseFailures=1;
            throw std::runtime_error("simulated worker exception");
        }catch(const std::runtime_error& e){if(std::string(e.what())!="simulated worker exception")throw;}
        require(Sink::keys.empty() && Sink::buttons.empty());
        require(!viewerControlEnabled && !viewerSourceWidth && !viewerSourceHeight && viewerInputQueue.size()==0);
        require(!input.apply(key('A',true),1000));require(input.releaseFailures==1);
    }
    {
        InputQueue<4> q;
        for(int i=0;i<1000;++i)require(q.push(mouse("move",i/1000.0,0.5),100+i));
        require(q.size()==1 && q.coalesced==999);
        auto latest=q.pop(1100);require(latest && latest->at("x").get<double>()==0.999);
        require(q.push(mouse("move",0.1),2000));require(q.push(mouse("down",0.2),2001));
        require(q.push(mouse("move",0.3),2002));require(q.push(mouse("up",0.4),2003));
        require(q.size()==4);require(q.pop(2004)->at("x")==0.1);
        require(q.pop(2004)->at("a")=="down");require(q.pop(2004)->at("x")==0.3);require(q.pop(2004)->at("a")=="up");
    }
    {
        Sink::reset();RemoteInput input(Sink::adapter());input.configure({0,0,1920,1080},true);
        require(input.apply(key(VK_SHIFT,true),1000));
        InputQueue<2> q;require(q.push(key('A',true),100));require(q.push(key('B',true),101));
        require(!q.push(key(VK_SHIFT,false),102));require(q.size()==1 && q.overflows==1);
        auto reset=q.pop(103);require(reset && reset->at("t")=="release");require(input.apply(*reset,1000));
        require(Sink::keys.empty() && !q.pop(103));
        require(q.push(key('A',true),200));require(q.push(key('A',false),201));
        require(!q.push(mouse("move"),202)); // Obsolete movement cannot evict transitions.
        require(q.pop(203)->at("down")==true);require(q.pop(203)->at("down")==false);
        require(q.push(key('A',true),300));require(q.push(Json{{"t","release"}},301));
        require(q.size()==1 && q.pop(302)->at("t")=="release");
        require(q.push(key('A',true),400));require(q.push(key('A',false),401));
        require(q.pop(400+InputQueue<2>::MaxAgeUs+1)->at("t")=="release");
        require(q.size()==0 && q.expired==1);require(input.disable());
    }
    {
        resetViewerInput();require(!queueViewerInput(key('A',true),3000));
        enableViewerControl(true);
        for(int i=0;i<100;++i)require(queueViewerInput(key('A',true),3000));
        require(!queueViewerInput(key('A',true),3000));
        require(queueViewerInput(key('A',false),3000));
        require(queueViewerInput(Json{{"t","release"}},3000));
        require(viewerInputQueue.size()==1 && viewerInputQueue.pop()->at("t")=="release");
        resetViewerInput();enableViewerControl(true);
        std::atomic_bool began=false;
        std::thread producer([&]{began=true;for(int i=0;i<5000;++i)queueViewerInput(key('A',false),3000);});
        while(!began)std::this_thread::yield();resetViewerInput();producer.join();
        require(viewerInputQueue.size()==0 && !viewerControlEnabled);
        enableViewerControl(true);require(viewerInputQueue.size()==0);resetViewerInput();
    }
    {
        auto oldEpoch=enableViewerControl(true);
        require(queueViewerInput(key('A',false),4000,oldEpoch));
        resetViewerInput();auto currentEpoch=enableViewerControl(true);
        require(currentEpoch!=oldEpoch && viewerInputQueue.size()==0);
        require(!queueViewerInput(key('A',true),4000,oldEpoch));
        require(queueViewerInput(key('A',true),4000,currentEpoch));
        require(!queueViewerInput(Json{{"t","release"}},4000,oldEpoch));
        require(viewerInputQueue.size()==1);resetViewerInput();
        double nx=0,ny=0;
        // Host at 125% (120 DPI), independent of Viewer scale and 1600x900 video.
        // Only physical Host pixels enter the native input pipeline.
        for(const SIZE logical:{SIZE{1536,864},SIZE{2048,1152},SIZE{3072,1728}}){
            const int w=MulDiv(logical.cx,120,96),h=MulDiv(logical.cy,120,96);
            Sink::reset();
            RemoteInput host125(Sink::adapter());
            host125.configure({0,0,w,h},true);
            for(int y:{0,450,899})for(int x:{0,800,1599}){
                require(viewerPointToNormalized(x,y,1600,900,1600,900,nx,ny));
                require(host125.apply(mouse("down",nx,ny),1000));
                require(Sink::lastMove.x==MulDiv(x,w-1,1599) && Sink::lastMove.y==MulDiv(y,h-1,899));
                require(host125.apply(mouse("up",nx,ny),1001));
                require(Sink::buttons.empty());
            }
            require(host125.disable());
        }
        // Vary the physical position of a Host UI target in DIPs without
        // scaling the desktop itself. Round the click to a Viewer pixel.
        constexpr int scales[]={100,110,115,120,125,130,140,150,160,175,180,200,225,250,275,300,325,350,375,400,425,450,475,500};
        for(const SIZE screen:{SIZE{1280,720},SIZE{1366,768},SIZE{1920,1080},SIZE{2560,1440},SIZE{3840,2160},SIZE{1080,1920},SIZE{3440,1440}}){
            const int w=screen.cx,h=screen.cy;
            for(int hostScale:scales)for(int viewerScale:scales){
                const int hd=MulDiv(96,hostScale,100),vd=MulDiv(96,viewerScale,100);
                const int cw=MulDiv(801,vd,96),ch=MulDiv(603,vd,96);
                const int sw=w>h?1600:900,sh=MulDiv(h,sw,w);
                const RECT v=nova::fitRect(sw,sh,cw,ch);
                const int dx=v.right-v.left-1,dy=v.bottom-v.top-1;
                Sink::reset();
                RemoteInput target(Sink::adapter());
                target.configure({-w,0,0,h},true);
                for(int y:{0,MulDiv(41,hd,96),h-1})for(int x:{0,MulDiv(87,hd,96),w-1}){
                    const int vx=v.left+MulDiv(x,dx,w-1),vy=v.top+MulDiv(y,dy,h-1);
                    require(viewerPointToNormalized(vx,vy,sw,sh,cw,ch,nx,ny));
                    require(target.apply(mouse("down",nx,ny),1000));
                    // Half a Viewer pixel plus half a Host pixel for rounding.
                    require(2*dx*std::abs(Sink::lastMove.x+w-x)<=w-1+dx);
                    require(2*dy*std::abs(Sink::lastMove.y-y)<=h-1+dy);
                    require(target.apply(mouse("up",nx,ny),1001));
                    require(Sink::buttons.empty());
                }
                // Click the centre of the compact Host chat button on an offset monitor.
                const int chatX=w-MulDiv(16,hd,96),chatY=h-MulDiv(61,hd,96);
                ViewerPointer cursor;
                for(auto msg:{WM_LBUTTONDOWN,WM_LBUTTONUP}){
                    auto event=cursor.translate(msg,v.left+MulDiv(chatX,dx,w-1),v.top+MulDiv(chatY,dy,h-1),0,sw,sh,cw,ch);
                    require(event.has_value());
                    require(target.apply(*event,1100));
                    require(std::abs(Sink::lastMove.x+w-chatX)<MulDiv(14,hd,96));
                    require(std::abs(Sink::lastMove.y-chatY)<MulDiv(19,hd,96));
                }
                require(!cursor.held() && Sink::buttons.empty());
                require(target.disable());
            }
        }
        for(LONG extent:{768,1080,1366,1536,1600,1920,2560,3840,5760,7680}){
            for(LONG pixel=0;pixel<extent;++pixel){
                const LONG absolute=nova::net::detail::absolutePixel(pixel-1920,-1920,extent);
                require(absolute>=0 && absolute<=65535 && (int64_t(absolute)*extent)/65536==pixel);
            }
        }
        for(UINT dpi:{96u,115u,116u,120u,144u,192u}){
            const UINT cw=MulDiv(960,dpi,96),ch=MulDiv(900,dpi,96);
            const auto v=nova::fitRect(1600,900,cw,ch);
            const RECT monitor{-1920,0,0,1080};
            require(!viewerPointToNormalized(v.left,v.top-1,1600,900,cw,ch,nx,ny));
            require(viewerPointToNormalized(v.left,v.top,1600,900,cw,ch,nx,ny));
            auto start=remotePixel(monitor,nx,ny);require(start.x==-1920 && start.y==0);
            require(viewerPointToNormalized(v.right-1,v.bottom-1,1600,900,cw,ch,nx,ny));
            auto end=remotePixel(monitor,nx,ny);require(end.x==-1 && end.y==1079);
            require(viewerPointToNormalized((v.left+v.right)/2,(v.top+v.bottom)/2,1600,900,cw,ch,nx,ny));
            auto centre=remotePixel(monitor,nx,ny);
            require(std::abs(centre.x+960)<=1 && std::abs(centre.y-540)<=1);
        }
        require(viewerPointToNormalized(3839,2159,1920,1080,3840,2160,nx,ny));
        require(nx==1 && ny==1);auto edge=remotePixel({-1920,-1080,0,0},nx,ny);
        require(edge.x==-1 && edge.y==-1);
        require(!viewerPointToNormalized(-1,0,1920,1080,3840,2160,nx,ny));
        require(!parseInput(mouse("move",std::numeric_limits<double>::quiet_NaN(),0.5)));
        require(!parseInput(mouse("move",std::numeric_limits<double>::infinity(),0.5)));
    }
    {
        require(viewerFocused); // Standalone/older owners retain the original default.
        Sink::reset();RemoteInput input(Sink::adapter());input.configure({0,0,1920,1080},true);
        require(input.apply(key(VK_CONTROL,true),10000));require(input.apply(mouse("down"),10000));
        auto epoch=enableViewerControl(true);viewerTextSupported=true;viewerLocalCursor=true;
        Json text={{"t","text"},{"text","pending"},{"request",uint64_t{1}},{"epoch",epoch}};
        require(queueViewerInput(key('A',true),10000,epoch));
        require(queueViewerInput(mouse("down"),10000,epoch));require(queueViewerInput(text,10000,epoch));
        setViewerFocused(false);
        require(!viewerFocused && viewerControlEnabled && viewerTextSupported && viewerLocalCursor);
        require(viewerInputEpoch==epoch && viewerInputQueue.size()==1);
        // All ordinary transitions, including up and Unicode, are fenced. Only
        // the release barrier bypasses focus (and still requires a current epoch).
        require(!queueViewerInput(key('A',true),10000,epoch));require(!queueViewerInput(key('A',false),10000,epoch));
        for(auto action:{"move","down","up"})require(!queueViewerInput(mouse(action),10000,epoch));
        auto wheel=mouse("wheel");wheel["d"]=120;
        require(!queueViewerInput(wheel,10000,epoch));require(!queueViewerInput(text,10000,epoch));
        require(!queueViewerInput(key('B',true),10000)); // Native child has no IPC epoch argument.
        require(!queueViewerInput(Json{{"t","release"}},10000,uint64_t{0}));
        require(!queueViewerInput(Json{{"t","release"}},10000,epoch-1));
        require(queueViewerInput(Json{{"t","release"}},10000,epoch));
        auto release=viewerInputQueue.pop();require(release && release->at("t")=="release");
        require(input.apply(*release,10000));require(Sink::keys.empty() && Sink::buttons.empty());
        require(!viewerInputQueue.pop() && Sink::unicode.empty());
        setViewerFocused(false);setViewerFocused(false);require(viewerInputQueue.size()==1);
        setViewerFocused(true);require(viewerInputEpoch==epoch && viewerControlEnabled);
        require(queueViewerInput(key('B',true),11000,epoch));
        setViewerFocused(true); // Duplicate gain must not discard input or its barrier.
        require(viewerInputQueue.size()==2 && viewerInputQueue.pop()->at("t")=="release");
        auto press=viewerInputQueue.pop();require(press && press->at("vk")=='B' && press->at("down")==true);
        require(queueViewerInput(text,11000,epoch));require(viewerInputQueue.pop()->at("text")=="pending");
        require(input.disable());resetViewerInput();
    }
    {
        auto epoch=enableViewerControl(true);
        // Fill the bounded queue using rate-limit-exempt ups, then replace it.
        for(int i=0;i<256;++i)require(queueViewerInput(key('A',false),12000,epoch));
        require(viewerInputQueue.size()==256);auto overflows=viewerInputQueue.overflows.load();
        setViewerFocused(false);
        for(int i=0;i<1000;++i){setViewerFocused(false);require(viewerInputQueue.size()==1);}
        require(viewerInputQueue.overflows==overflows && viewerInputEpoch==epoch);
        // Reauthorization/reset must not focus an inactive session or grant input.
        resetViewerInput();require(!viewerFocused && !viewerControlEnabled && viewerInputQueue.size()==0);
        auto fresh=enableViewerControl(true);require(fresh!=epoch && !viewerFocused);
        require(!queueViewerInput(key('A',true),12000,fresh));
        setViewerFocused(true);require(!queueViewerInput(key('A',true),12000,epoch));
        require(queueViewerInput(key('A',true),12000,fresh));
        enableViewerControl(false);setViewerFocused(false);auto viewOnlyEpoch=viewerInputEpoch;
        require(queueViewerInput(Json{{"t","release"}},12000,viewOnlyEpoch));
        setViewerFocused(true);require(!viewerControlEnabled && viewerInputEpoch==viewOnlyEpoch);
        require(!queueViewerInput(key('A',true),12000,viewOnlyEpoch));resetViewerInput();
    }
    {
        auto epoch=enableViewerControl(true);
        std::atomic_bool began=false,lost=false,acceptedAfterLoss=false;
        std::thread producer([&]{
            began=true;
            for(int i=0;i<5000;++i)queueViewerInput(key('A',false),13000,epoch);
            while(!lost)std::this_thread::yield();
            for(int i=0;i<1000;++i)if(queueViewerInput(key('A',false),13000,epoch))acceptedAfterLoss=true;
        });
        while(!began)std::this_thread::yield();setViewerFocused(false);lost=true;producer.join();
        require(!acceptedAfterLoss && !viewerFocused && viewerInputEpoch==epoch);
        require(viewerInputQueue.size()==1 && viewerInputQueue.pop()->at("t")=="release");
        setViewerFocused(true);resetViewerInput();
    }
    {
        // This is the native child's pre-translation policy: even view-only tiles
        // may ask WPF to select them, but must never forward the activation click.
        auto epoch=enableViewerControl(false);setViewerFocused(false);viewerInputQueue.pop();
        std::vector<Json> events;desktopEvent=[&](Json event){events.push_back(std::move(event));};
        for(UINT message:{WM_MOUSEMOVE,WM_LBUTTONDOWN,WM_LBUTTONUP,WM_RBUTTONDOWN,WM_RBUTTONUP,
                          WM_MBUTTONDOWN,WM_MBUTTONUP,WM_MOUSEWHEEL})require(swallowUnfocusedViewerMouse(message));
        require(events.size()==3);
        for(const auto& event:events)require(event==Json{{"type","activate-request"}});
        require(!swallowUnfocusedViewerMouse(WM_KEYDOWN));
        require(!viewerFocused && !viewerControlEnabled && viewerInputEpoch==epoch && viewerInputQueue.size()==0);
        setViewerFocused(true);require(!swallowUnfocusedViewerMouse(WM_LBUTTONDOWN));require(events.size()==3);
        setViewerFocused(false);viewerInputQueue.pop();
        desktopEvent=[&](Json event){events.push_back(std::move(event));setViewerFocused(true);};
        require(swallowUnfocusedViewerMouse(WM_LBUTTONDOWN)); // Synchronous selection still swallows this press.
        require(viewerFocused && events.size()==4 && viewerInputQueue.size()==0 && !viewerControlEnabled);
        desktopEvent={};resetViewerInput();
    }
    std::cout<<"Input contracts checks="<<checks<<" passed; fake injection adapter only, no OS input or physical-network acceptance\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
