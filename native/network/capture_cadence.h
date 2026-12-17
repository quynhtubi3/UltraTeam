#pragma once
#include <chrono>

namespace nova::net {
// Keep the regular sampling grid. An empty DXGI poll (including a cursor-only
// update) may precede the next desktop frame by just a few milliseconds.
class CaptureCadence {
    using Clock = std::chrono::steady_clock;
    Clock::time_point next_;
    Clock::time_point retry_{};
    bool retryPending_ = false;
    bool regular_ = false;
public:
    explicit CaptureCadence(Clock::time_point start = Clock::now()) : next_(start) {}
    bool begin(Clock::time_point now, Clock::duration interval, double& lateMs) {
        if (now >= next_) {
            auto late = now - next_;
            lateMs = std::chrono::duration<double,std::milli>(late).count();
            next_ += interval * (late / interval + 1);
            retryPending_ = false;
            regular_ = true;
            return true;
        }
        if (!retryPending_ || now < retry_) return false;
        retryPending_ = regular_ = false;
        lateMs = std::chrono::duration<double,std::milli>(now - retry_).count();
        return true;
    }
    bool retrying() const { return !regular_; }
    void missed(Clock::time_point now, Clock::duration interval) {
        if (!regular_) return;
        retry_ = now + interval / 4;
        retryPending_ = retry_ < next_;
    }
};
}
