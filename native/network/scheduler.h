#pragma once
#include "shared.h"
#include <tlhelp32.h>
#include <random>
namespace nova::net {
// Auto-reset, owned by the shared peer state. A late callback can only
// signal its original peer. Allocation failure retains normal polling.
class PeerWake {
    HANDLE event_=CreateEventW(nullptr,FALSE,FALSE,nullptr);
public:
    PeerWake()=default;
    PeerWake(const PeerWake&)=delete;
    PeerWake& operator=(const PeerWake&)=delete;
    ~PeerWake(){if(event_)CloseHandle(event_);}
    HANDLE handle()const noexcept{return event_;}
    void notify()const noexcept{if(event_)SetEvent(event_);}
};
// One short follow-up after a dequeue drains bursts even when several
// callbacks coalesced into a single auto-reset event.
inline int mediaPollMs(bool hiddenViewer,HANDLE ready,bool dequeued=false) noexcept {
    return hiddenViewer && ready && !dequeued ? 8 : 1;
}
// Session-wide diagnostic percentiles: reservoir sampling keeps every
// observation equally likely without retaining a vector per hour of video.
class DelayReservoir {
    static constexpr size_t capacity=8192;
    uint64_t seen_=0;
    std::minstd_rand rng_{42};
    std::vector<double> values_;
public:
    void observe(double value) {
        ++seen_;
        if(seen_<=capacity){values_.push_back(value);return;}
        auto slot=std::uniform_int_distribution<uint64_t>(0,seen_-1)(rng_);
        if(slot<capacity)values_[static_cast<size_t>(slot)]=value;
    }
    const std::vector<double>& values()const noexcept{return values_;}
    uint64_t count()const noexcept{return seen_;}
};
class PollWait {
    HANDLE timer_=nullptr;
public:
    PollWait(){timer_=CreateWaitableTimerExW(nullptr,nullptr,0x2,TIMER_MODIFY_STATE|SYNCHRONIZE);bool highResolution=timer_!=nullptr;if(!timer_)timer_=CreateWaitableTimerExW(nullptr,nullptr,0,TIMER_MODIFY_STATE|SYNCHRONIZE);if(!timer_)throw Error(HRESULT_FROM_WIN32(GetLastError()),"Network waitable timer");std::cout<<"NETWORK_TIMER high_resolution="<<highResolution<<'\n';}
    ~PollWait(){CloseHandle(timer_);}
    // Media and negotiation need a 1 ms cadence; an idle registered host has no
    // frames to pump, so a longer wait keeps it responsive without waking 1000x/s.
    bool pause(int milliseconds=1,HANDLE wake=nullptr,HANDLE ready=nullptr){
        LARGE_INTEGER due{};due.QuadPart=-static_cast<LONGLONG>(milliseconds)*10000;
        check(SetWaitableTimer(timer_,&due,0,nullptr,nullptr,FALSE)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Network timer schedule");
        const DWORD timeout=static_cast<DWORD>(milliseconds)+1000;
        HANDLE handles[3];DWORD count=0;
        if(wake)handles[count++]=wake;
        if(ready)handles[count++]=ready;
        handles[count++]=timer_;
        const auto result=count>1?WaitForMultipleObjects(count,handles,FALSE,timeout):WaitForSingleObject(timer_,timeout);
        if(result<count)return wake && result==WAIT_OBJECT_0;
        throw std::runtime_error("Network timer wait failed");
    }
};
class ThreadTelemetry {
    std::map<DWORD,uint64_t> previous_;int64_t last_=microseconds();std::ofstream file_;
    DWORD mediaThread_=GetCurrentThreadId();std::thread collector_;std::mutex mutex_;std::condition_variable wake_;bool stopping_=false;std::atomic_bool failed_=false;
public:
    explicit ThreadTelemetry(std::filesystem::path path){path.replace_extension(L"threads.csv");file_.open(path);if(!file_)throw std::runtime_error("Thread telemetry open failed");file_<<"qpc_us,threads,busiest_thread_core_pct,media_worker_core_pct,collection_ms\n";
        collector_=std::thread([this]{nameThread(L"thread-telemetry");try{std::unique_lock lock(mutex_);while(!wake_.wait_for(lock,std::chrono::seconds(1),[&]{return stopping_;})){lock.unlock();collect();lock.lock();}}catch(...){failed_=true;}});
    }
    ~ThreadTelemetry(){{std::lock_guard lock(mutex_);stopping_=true;}wake_.notify_all();if(collector_.joinable())collector_.join();}
    void sample(){if(failed_)throw std::runtime_error("Thread telemetry collector failed");}
private:
    using NextThreadFunction=long(__stdcall*)(HANDLE,HANDLE,ACCESS_MASK,ULONG,ULONG,PHANDLE);
    static NextThreadFunction nextThread(){
        // NtGetNextThread enumerates only this process. Toolhelp snapshots the
        // whole system, which cost ~6% of a core every second on an idle host.
        static auto function=[]{
            auto ntdll=GetModuleHandleW(L"ntdll.dll");
            return ntdll?reinterpret_cast<NextThreadFunction>(GetProcAddress(ntdll,"NtGetNextThread")):nullptr;
        }();
        return function;
    }
    void record(std::map<DWORD,uint64_t>& next,DWORD id,HANDLE thread,double now,double& peak,double& worker){
        FILETIME c{},e{},k{},u{};
        if(!GetThreadTimes(thread,&c,&e,&k,&u))return;
        auto value=[](FILETIME f){return (uint64_t(f.dwHighDateTime)<<32)|f.dwLowDateTime;};
        auto ticks=value(k)+value(u);next[id]=ticks;
        if(previous_.count(id) && ticks>=previous_.at(id)){
            double pct=double(ticks-previous_.at(id))*10.0/(now-last_);
            peak=std::isfinite(peak)?std::max(peak,pct):pct;
            if(id==mediaThread_)worker=pct;
        }
    }
    void collect(){
        auto now=microseconds();unsigned count=0;double peak=NAN,worker=NAN;std::map<DWORD,uint64_t> next;
        if(auto enumerate=nextThread()) {
            HANDLE previous=nullptr;
            for(;;){
                HANDLE thread=nullptr;
                if(enumerate(GetCurrentProcess(),previous,THREAD_QUERY_LIMITED_INFORMATION,0,0,&thread)!=0)break;
                if(previous)CloseHandle(previous);
                previous=thread;
                DWORD id=GetThreadId(thread);if(!id)continue;
                ++count;record(next,id,thread,now,peak,worker);
            }
            if(previous)CloseHandle(previous);
        }else{
            HANDLE snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD,0);if(snapshot==INVALID_HANDLE_VALUE){std::cerr<<"THREAD_TELEMETRY_UNAVAILABLE error="<<GetLastError()<<'\n';return;}
            THREADENTRY32 entry{};entry.dwSize=sizeof(entry);
            if(Thread32First(snapshot,&entry))do{if(entry.th32OwnerProcessID!=GetCurrentProcessId())continue;++count;
                HANDLE thread=OpenThread(THREAD_QUERY_LIMITED_INFORMATION,FALSE,entry.th32ThreadID);if(!thread)continue;
                record(next,entry.th32ThreadID,thread,now,peak,worker);CloseHandle(thread);
            }while(Thread32Next(snapshot,&entry));CloseHandle(snapshot);
        }
        file_<<now<<','<<count<<','<<peak<<','<<worker<<','<<(microseconds()-now)/1000.0<<'\n';if(!file_)throw std::runtime_error("Thread telemetry write failed");previous_=std::move(next);last_=now;
    }
};
}
