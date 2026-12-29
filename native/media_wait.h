#pragma once
#include <windows.h>
#include <chrono>
#include <thread>

namespace nova {
// A worker-local one-shot timer. Leave the system timer period alone. If the
// platform lacks high-resolution timers, retain the ordinary sleep path.
class MediaWait {
    HANDLE timer_=nullptr;
    bool initialized_=false;
public:
    MediaWait()=default;
    MediaWait(const MediaWait&)=delete;
    MediaWait& operator=(const MediaWait&)=delete;
    ~MediaWait(){if(timer_)CloseHandle(timer_);}
    bool highResolution()const noexcept{return timer_!=nullptr;}
    void pause(std::chrono::microseconds duration){
        if(duration.count()<=0)return;
        if(!initialized_){
            initialized_=true;
            timer_=CreateWaitableTimerExW(nullptr,nullptr,0x2,TIMER_MODIFY_STATE|SYNCHRONIZE);
        }
        if(timer_){
            LARGE_INTEGER due{};
            due.QuadPart=-10*duration.count();
            if(SetWaitableTimer(timer_,&due,0,nullptr,nullptr,FALSE)){
                const DWORD timeout=static_cast<DWORD>(duration.count()/1000)+2;
                if(WaitForSingleObject(timer_,timeout)!=WAIT_FAILED)return;
            }
            CloseHandle(timer_);
            timer_=nullptr;
        }
        std::this_thread::sleep_for(duration);
    }
    void until(std::chrono::steady_clock::time_point deadline){
        pause(std::chrono::ceil<std::chrono::microseconds>(deadline-std::chrono::steady_clock::now()));
    }
};
}
