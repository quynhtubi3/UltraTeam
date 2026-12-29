#pragma once
#include <atomic>
// Exactly one authenticated, view-only peer per diagnostic process. Drop
// datagrams only at that peer's ICE boundary. WSS, STUN and the OS are untouched.
namespace route_check {
inline std::atomic_bool blocked{false};
inline std::atomic<unsigned> discarded{0};
inline bool discard() noexcept {
    if(!blocked.load(std::memory_order_relaxed))return false;
    discarded.fetch_add(1,std::memory_order_relaxed);
    return true;
}
}
