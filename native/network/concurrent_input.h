#pragma once
#include "input.h"
#include "concurrent_input_state.h"
#include <array>
#include <functional>

namespace nova::net {
// Fixed-size native ownership ledger. The caller must serialize an entire input
// operation (including move + click/text + cleanup), not just individual calls.
// Never put pointers, std containers or credentials in the shared backing store.
class ConcurrentInputParticipant {
    ConcurrentInputLedger& state_;unsigned slot_;uint64_t generation_=0;
    InputInjector os_;
    bool current()const{return generation_ && state_.participants[slot_].generation==generation_;}
    static WORD canonical(WORD vk){return vk==VK_SHIFT?VK_LSHIFT:vk==VK_CONTROL?VK_LCONTROL:vk==VK_MENU?VK_LMENU:vk;}
    bool otherKey(WORD key)const {
        const auto mapped=canonical(key);
        const WORD generic=mapped==VK_LSHIFT?VK_SHIFT:mapped==VK_LCONTROL?VK_CONTROL:mapped==VK_LMENU?VK_MENU:mapped;
        for(unsigned i=0;i<4;++i)for(WORD alias:{mapped,generic})if((i!=slot_ || alias!=key) && state_.participants[i].keys[alias])return true;
        return false;
    }
    bool otherButton(unsigned button)const {for(unsigned i=0;i<4;++i)if(i!=slot_ && state_.participants[i].buttons[button])return true;return false;}
    bool modifiersOrButtons()const {
        for(const auto& p:state_.participants){for(auto key:{VK_SHIFT,VK_CONTROL,VK_MENU,VK_LSHIFT,VK_RSHIFT,VK_LCONTROL,VK_RCONTROL,VK_LMENU,VK_RMENU,VK_LWIN,VK_RWIN})if(p.keys[key])return true;for(auto b:p.buttons)if(b)return true;if(p.unicode)return true;}return false;
    }
public:
    ConcurrentInputParticipant(ConcurrentInputLedger& state,unsigned slot,InputInjector injector):state_(state),slot_(slot),os_(std::move(injector)){
        if(slot>=4)throw std::invalid_argument("Concurrent input slot must be 0..3");
    }
    bool acquire(){
        if(current())return !state_.poisoned;
        if(state_.poisoned || state_.participants[slot_].generation || state_.nextGeneration==UINT64_MAX)return false;
        generation_=++state_.nextGeneration;state_.participants[slot_].generation=generation_;return true;
    }
    bool owns()const{return current();}
    bool key(WORD vk,bool down){
        if(!current() || !vk || vk>255)return false;
        // Generic modifier VKs map to the left scan code in injectKey. They
        // must share ownership with the explicit left modifier VKs.
        auto& held=state_.participants[slot_].keys[vk];
        if(down){
            if(state_.poisoned)return false;
            // Auto-repeat belongs to an already holding participant. A second
            // participant's first down joins ownership without another OS down.
            if(!held && otherKey(vk)){held=1;return true;}
            if(!os_.key(canonical(vk),true))return false;held=1;return true;
        }
        if(!held)return true; // Never release a key owned only by somebody else.
        if(otherKey(vk)){held=0;return true;}
        if(!os_.key(canonical(vk),false)){state_.poisoned=true;return false;}held=0;return true;
    }
    bool button(int button,bool down){
        if(!current() || button<0 || button>2)return false;
        auto& held=state_.participants[slot_].buttons[button];
        if(down){if(state_.poisoned)return false;if(held)return true;if(otherButton(button)){held=1;return true;}if(!os_.button(button,true))return false;held=1;return true;}
        if(!held)return true;if(otherButton(button)){held=0;return true;}
        if(!os_.button(button,false)){state_.poisoned=true;return false;}held=0;return true;
    }
    bool move(POINT point){return current() && !state_.poisoned && os_.move(point);}
    bool wheel(int delta){return current() && !state_.poisoned && delta && delta>=-1200 && delta<=1200 && os_.wheel(delta);}
    UINT unicodePair(WORD unit){
        if(!current() || state_.poisoned || modifiersOrButtons())return 0;
        UINT sent=os_.unicodePair(unit);if(sent==1)state_.participants[slot_].unicode=uint32_t(unit)+1;
        return sent;
    }
    bool unicodeUp(WORD unit){
        if(!current())return false;auto& held=state_.participants[slot_].unicode;
        if(held!=uint32_t(unit)+1)return held==0;
        if(!os_.unicodeUp(unit)){state_.poisoned=true;return false;}held=0;return true;
    }
    bool release(){
        if(!current())return generation_==0;
        auto& p=state_.participants[slot_];bool clean=true;
        if(p.unicode && !unicodeUp(static_cast<WORD>(p.unicode-1)))clean=false;
        for(unsigned i=1;i<256;++i)if(p.keys[i] && !key(static_cast<WORD>(i),false))clean=false;
        for(int i=0;i<3;++i)if(p.buttons[i] && !button(i,false))clean=false;
        if(clean){p={};generation_=0;}else state_.poisoned=true;return clean;
    }
};
}
