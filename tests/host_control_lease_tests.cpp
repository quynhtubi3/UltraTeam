#include "network/host_control_lease.h"
#include <thread>
#include <iostream>
#include <atomic>
using nova::net::HostControlLease;
void require(bool value){if(!value)throw std::runtime_error("Host control lease contract failed");}
int main(){try{
    const auto key="fixture-"+std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64());
    HostControlLease first(key);require(first.acquire());
    std::atomic_bool entered=false;
    std::thread contender([&]{HostControlLease other(key);entered=other.acquire();if(entered)other.release(true);});contender.join();require(!entered);
    first.release(true);
    std::thread successor([&]{HostControlLease other(key);entered=other.acquire();if(entered)other.release(true);});successor.join();require(entered);
    require(first.acquire());first.release(false);
    bool rejected=false;try{first.acquire();}catch(const std::runtime_error&){rejected=true;}require(rejected);
    std::atomic_bool poisoned=false;std::thread rejectedPeer([&]{HostControlLease other(key);try{other.acquire();}catch(const std::runtime_error&){poisoned=true;}});rejectedPeer.join();require(poisoned);
    std::cout<<"HOST_CONTROL_LEASE_PASS contention, clean release, sticky rejected cleanup; no SendInput\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 2;}}
