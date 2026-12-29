#include "network/session_lease.h"
#include <array>
#include <iostream>
using nova::net::SessionLease;
void check(bool value){if(!value)throw std::runtime_error("Lease contract failed");}
template<class F> void rejects(F test){bool rejected=false;try{test();}catch(const std::runtime_error&){rejected=true;}check(rejected);}
int main(){try{
    check(nova::net::hostConsentAllows(true,false,true,true,false,true,true));
    check(!nova::net::hostConsentAllows(false,true,true,true,true,true,true));
    check(!nova::net::hostConsentAllows(true,false,true,true,true,true,true));
    check(!nova::net::hostConsentAllows(true,true,false,true,false,true,true));
    check(!nova::net::hostConsentAllows(true,true,true,false,false,true,true));
    SessionLease finite;check(finite.accept(false,0,false,1000000,1100000,60000)==61000000);check(!finite.renewDue(50000000));
    check(finite.accept(false,0,true,2000000,2100000,60000)==61000000);
    rejects([&]{finite.accept(false,1,true,3000000,3100000,60000);});
    rejects([&]{finite.accept(true,1,true,3000000,3100000,60000);});
    rejects([&]{finite.accept(false,0,true,61000000,61000000,60000);});
    SessionLease rolling;rolling.accept(true,0,false,1000000,1100000,60000);check(!rolling.renewDue(42000000));check(rolling.renewDue(43000000));
    check(rolling.accept(true,1,true,45000000,45100000,60000)==105000000);
    check(rolling.accept(true,1,true,50000000,50100000,60000)==105000000);
    rejects([&]{rolling.accept(true,0,true,50000000,50100000,60000);});
    rejects([&]{rolling.accept(true,3,true,50000000,50100000,60000);});
    rejects([&]{rolling.accept(true,2,true,105000000,105000000,60000);});
    // Resuming does not begin a shorter lease. With 25 s left, recomputing
    // lead time from the remainder postpones renewal until only 6.33 s
    // remain, forcing another reconnect on an otherwise healthy stream.
    for(int secondsLeft:{25,13,30,31,41,60,90,12,1}){
        SessionLease interrupted;
        constexpr int64_t expiry=600000000,due=570000000;
        interrupted.accept(true,0,false,0,0,600000);
        const auto resume=expiry-int64_t(secondsLeft)*1000000;
        check(interrupted.accept(true,0,true,resume,resume+100000,secondsLeft*1000)==expiry);
        const auto ready=std::max<int64_t>(resume+100000,due);
        if(resume<due)check(!interrupted.renewDue(due-1));
        if(!interrupted.renewDue(ready)){
            std::cerr<<"RENEWAL_POSTPONED remaining_seconds="<<secondsLeft<<" ready_us="<<ready<<"\n";
            check(false);
        }
        check(!interrupted.renewDue(expiry));
        rejects([&]{interrupted.accept(true,1,true,ready,expiry,600000);});
        // Only a validated successor generation can schedule a new cycle.
        check(interrupted.accept(true,1,true,ready,ready+100000,600000)==ready+expiry);
        check(!interrupted.renewDue(ready+due-1) && interrupted.renewDue(ready+due));
    }
    {
        SessionLease repeated;
        repeated.accept(true,0,false,0,0,60000);
        repeated.accept(true,0,true,35000000,35000001,25000);
        repeated.accept(true,0,true,39000000,39000001,21000);
        check(!repeated.renewDue(41999999) && repeated.renewDue(42000000));
        // A shorter confirmation still moves the deadline earlier.
        check(repeated.accept(true,0,true,43000000,43000001,5000)==48000000);
        check(repeated.renewDue(43000001) && !repeated.renewDue(48000000));
    }
    // Logical ten-hour sequence; this is NOT a ten-hour video/resource test.
    SessionLease sequence;int64_t now=1000000;sequence.accept(true,0,false,now,now,60000);
    for(uint64_t n=1;n<=900;++n){now+=43000000;check(sequence.renewDue(now));sequence.accept(true,n,true,now,now,60000);}
    check(sequence.until()>int64_t{3600}*1000000);
    // Twelve independent 10-minute leases, staggered by 1 s. A short
    // suspension must not extend an existing generation. One late reply
    // at the 6 h mark must never revive that lease or stop the other 11.
    std::array<SessionLease,12> peers;
    constexpr int64_t second=1000000;
    for(int64_t i=0;i<12;++i)peers[i].accept(true,0,false,i*second,i*second,600000);
    for(uint64_t generation=1;generation<=76;++generation){
        for(int64_t i=0;i<12;++i){
            auto& peer=peers[i];
            const auto before=peer.until();
            const int64_t start=(static_cast<int64_t>(generation)*570+i)*second;
            if(i==4 && generation>=38){
                check(!peer.renewDue(start+30*second));
                rejects([&]{peer.accept(true,38,true,start,start+30*second,600000);});
                check(peer.until()==before && peer.generation()==37);
                continue;
            }
            check(!peer.renewDue(start-1) && peer.renewDue(start));
            check(peer.accept(true,generation-1,true,start-5*second,start,600000)==before);
            check(peer.accept(true,generation,true,start,start+second,600000)==start+600*second);
        }
    }
    SessionLease fiveHours;check(fiveHours.accept(true,0,false,0,0,18000000)==18000000000LL);
    rejects([]{SessionLease x;x.accept(true,0,false,0,0,18000001);});
    rejects([]{SessionLease x;x.accept(true,0,false,0,0,0);});
    std::cout<<"SESSION_LEASE_PASS finite bounds, rolling generations, expiry, conservative confirmation and logical long run; no media/input\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 2;}}
