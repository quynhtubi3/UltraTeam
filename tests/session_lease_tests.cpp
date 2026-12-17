#include "network/session_lease.h"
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
    // Logical ten-hour sequence; this is NOT a ten-hour video/resource test.
    SessionLease sequence;int64_t now=1000000;sequence.accept(true,0,false,now,now,60000);
    for(uint64_t n=1;n<=900;++n){now+=43000000;check(sequence.renewDue(now));sequence.accept(true,n,true,now,now,60000);}
    check(sequence.until()>int64_t{3600}*1000000);
    SessionLease fiveHours;check(fiveHours.accept(true,0,false,0,0,18000000)==18000000000LL);
    rejects([]{SessionLease x;x.accept(true,0,false,0,0,18000001);});
    rejects([]{SessionLease x;x.accept(true,0,false,0,0,0);});
    std::cout<<"SESSION_LEASE_PASS finite bounds, rolling generations, expiry, conservative confirmation and logical long run; no media/input\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 2;}}
