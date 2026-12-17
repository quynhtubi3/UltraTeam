#pragma once
#include <array>
#include <cstdint>
#include <type_traits>
namespace nova::net {
// Versioned, pointer-free native shared layout; no credentials or desktop data.
struct ConcurrentInputLedger {
    struct Participant {
        uint64_t generation=0;
        std::array<uint8_t,256> keys{};
        std::array<uint8_t,3> buttons{};
        uint32_t unicode=0;
    };
    std::array<Participant,4> participants{};
    uint64_t nextGeneration=0;
    bool poisoned=false;
};
struct ConcurrentInputStorage {
    uint64_t magic=0;
    ConcurrentInputLedger ledger;
    struct Owner {uint32_t pid=0;uint64_t created=0;} owners[4];
};
inline constexpr uint64_t ConcurrentInputMagic=0x31504e495433;
static_assert(std::is_trivially_copyable_v<ConcurrentInputStorage> && sizeof(ConcurrentInputStorage)<=4096);
}
