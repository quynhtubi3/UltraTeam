#pragma once
#include <cstdint>

namespace nova::net {
// Receipt is local evidence only. A future signaling adapter must bind it to
// the exact Host worker, session nonce and handoff transaction. Never accept a
// Viewer-supplied set of these flags as cleanup proof.
struct ControlReleaseReceipt {
    bool epochFenced=false,keysReleased=false,buttonsReleased=false,osLeaseReleased=false;
    uint64_t nativeGeneration=0;
    bool complete()const{return epochFenced && keysReleased && buttonsReleased && osLeaseReleased;}
};
// Called on the mutex-owning media worker, not the pipe reader. Fence all peer
// callbacks before releasing input. disable() independently fences the native
// generation under the input lock. A failed fence/release poisons the OS lease.
template<class Input,class Lease,class Fence>
ControlReleaseReceipt releaseController(Input& input,Lease& lease,Fence fence) noexcept {
    ControlReleaseReceipt receipt;
    try{receipt.epochFenced=fence();}catch(...){}
    bool clean=false;
    for(int attempt=0;attempt<3 && !clean;++attempt){try{clean=input.disable();}catch(...){}}
    receipt.keysReleased=receipt.buttonsReleased=clean;
    receipt.nativeGeneration=input.generation();
    try{
        lease.release(receipt.epochFenced && clean);
        receipt.osLeaseReleased=!lease.owns();
    }catch(...){}
    return receipt;
}
}
