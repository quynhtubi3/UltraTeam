#pragma once
#include <cstdint>
#include <optional>

namespace nova::net {
inline bool cursorFreeFramePresented(std::optional<uint32_t> firstClean, std::optional<uint32_t> shown) {
    return firstClean && shown && uint32_t(*shown - *firstClean) < 0x80000000u;
}
}
