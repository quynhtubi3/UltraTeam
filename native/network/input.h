#pragma once
#include "shared.h"
#include <chrono>
#include <set>
#include <array>
namespace nova::net {
// Authorized remote input. Messages are accepted only after the host explicitly
// grants "view-control"; this adapter never runs on the view-only path.
struct InputEvent {
    enum class Kind {Mouse,Key,Release,Text} kind;
    std::string action;int button=-1;double x=0,y=0;int delta=0,vk=0;bool down=false;
    std::wstring text;uint64_t request=0,epoch=0;
};
// Bounded, strict UTF-8. Control characters are sent as ordinary key transitions,
// not hidden inside a text commit. No clipboard or keyboard-layout mutation.
inline std::optional<std::wstring> unicodeInputText(const std::string& bytes){
    if(bytes.empty() || bytes.size()>256)return {};
    int size=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes.data(),static_cast<int>(bytes.size()),nullptr,0);
    if(size<1 || size>128)return {};
    std::wstring text(size,L'\0');
    if(MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes.data(),static_cast<int>(bytes.size()),text.data(),size)!=size)return {};
    for(auto unit:text)if(unit<32 || (unit>=127 && unit<=159))return {};
    return text;
}
inline std::optional<InputEvent> parseInput(const Json& value) {
    try {
        if(!value.is_object())return {};
        auto type=value.at("t").get<std::string>();
        if(type=="release")return InputEvent{InputEvent::Kind::Release};
        if(type=="text"){
            if(!value.at("text").is_string() || !value.at("request").is_number_unsigned() || !value.at("epoch").is_number_unsigned())return {};
            auto text=unicodeInputText(value.at("text").get<std::string>());
            auto request=value.at("request").get<uint64_t>(),epoch=value.at("epoch").get<uint64_t>();
            if(!text || !request || !epoch || request>INT64_MAX || epoch>INT64_MAX)return {};
            InputEvent event{InputEvent::Kind::Text};event.text=std::move(*text);event.request=request;event.epoch=epoch;return event;
        }
        if(type=="key") {
            auto down=value.at("down"),vk=value.at("vk");
            if(!down.is_boolean() || !vk.is_number_integer())return {};
            int code=vk.get<int>();if(code<1 || code>255)return {};
            InputEvent event{InputEvent::Kind::Key};event.vk=code;event.down=down.get<bool>();return event;
        }
        if(type!="mouse")return {};
        InputEvent event{InputEvent::Kind::Mouse};event.action=value.at("a").get<std::string>();
        if(event.action!="move" && event.action!="down" && event.action!="up" && event.action!="wheel")return {};
        auto x=value.at("x"),y=value.at("y");
        if(!x.is_number() || !y.is_number())return {};
        event.x=x.get<double>();event.y=y.get<double>();
        if(!(event.x>=0 && event.x<=1 && event.y>=0 && event.y<=1))return {};
        if(event.action=="down" || event.action=="up") {
            auto button=value.at("b");
            if(!button.is_number_integer())return {};
            event.button=button.get<int>();if(event.button<0 || event.button>2)return {};
        }
        if(event.action=="wheel") {
            auto delta=value.at("d");
            if(!delta.is_number_integer())return {};
            event.delta=delta.get<int>();if(!event.delta || event.delta<-1200 || event.delta>1200)return {};
        }
        return event;
    }catch(const std::exception&){return {};}
}
class TextRequestFence {
    uint64_t last_=0;
public:
    bool accept(uint64_t request){if(!request || request<=last_)return false;last_=request;return true;}
};
inline bool viewerPointToNormalized(int x,int y,UINT sourceWidth,UINT sourceHeight,UINT clientWidth,UINT clientHeight,double& nx,double& ny) {
    if(!sourceWidth || !sourceHeight || !clientWidth || !clientHeight)return false;
    RECT view=fitRect(sourceWidth,sourceHeight,clientWidth,clientHeight);
    if(x<view.left || x>=view.right || y<view.top || y>=view.bottom)return false;
    nx=std::clamp(static_cast<double>(x-view.left)/std::max<LONG>(1,view.right-view.left-1),0.0,1.0);
    ny=std::clamp(static_cast<double>(y-view.top)/std::max<LONG>(1,view.bottom-view.top-1),0.0,1.0);
    return true;
}
inline bool hideLocalVideoCursor(bool embedded,bool presented,bool clientHit,int x,int y,UINT sw,UINT sh,UINT cw,UINT ch){
    double nx=0,ny=0;
    return embedded && presented && clientHit && viewerPointToNormalized(x,y,sw,sh,cw,ch,nx,ny);
}
inline POINT remotePixel(RECT desktop,double nx,double ny) {
    LONG width=std::max<LONG>(1,desktop.right-desktop.left),height=std::max<LONG>(1,desktop.bottom-desktop.top);
    return {desktop.left+static_cast<LONG>(std::llround(std::clamp(nx,0.0,1.0)*(width-1))),
            desktop.top+static_cast<LONG>(std::llround(std::clamp(ny,0.0,1.0)*(height-1)))};
}
inline bool viewerMouseMessage(UINT message) {
    switch(message) {
    case WM_MOUSEMOVE:case WM_LBUTTONDOWN:case WM_LBUTTONUP:
    case WM_RBUTTONDOWN:case WM_RBUTTONUP:case WM_MBUTTONDOWN:
    case WM_MBUTTONUP:case WM_MOUSEWHEEL:return true;
    default:return false;
    }
}
// Keep button ownership independent of viewport hit testing. A captured button
// must be released even when the pointer leaves the video/letterbox rectangle.
class ViewerPointer {
    unsigned held_=0;
public:
    bool held()const{return held_!=0;}
    void reset(){held_=0;}
    std::optional<Json> translate(UINT message,int x,int y,int delta,UINT sw,UINT sh,UINT cw,UINT ch) {
        if(!viewerMouseMessage(message))return {};
        int button=message==WM_LBUTTONDOWN || message==WM_LBUTTONUP?0:
                   message==WM_RBUTTONDOWN || message==WM_RBUTTONUP?1:2;
        bool down=message==WM_LBUTTONDOWN || message==WM_RBUTTONDOWN || message==WM_MBUTTONDOWN;
        bool up=message==WM_LBUTTONUP || message==WM_RBUTTONUP || message==WM_MBUTTONUP;
        double nx=0,ny=0;
        if(!viewerPointToNormalized(x,y,sw,sh,cw,ch,nx,ny)) {
            if(!up || !(held_&(1u<<button)) || !sw || !sh || !cw || !ch)return {};
            auto view=fitRect(sw,sh,cw,ch);
            if(view.right<=view.left || view.bottom<=view.top)return {};
            x=std::clamp<LONG>(x,view.left,view.right-1);y=std::clamp<LONG>(y,view.top,view.bottom-1);
            if(!viewerPointToNormalized(x,y,sw,sh,cw,ch,nx,ny))return {};
        }
        std::string action=down?"down":up?"up":message==WM_MOUSEWHEEL?"wheel":"move";
        Json event={{"t","mouse"},{"a",action},{"x",nx},{"y",ny}};
        if(down || up){event["b"]=button;if(down)held_|=1u<<button;else held_&=~(1u<<button);}
        if(message==WM_MOUSEWHEEL)event["d"]=delta;
        return event;
    }
};
class InputGate {
    std::mutex mutex_;int64_t window_=0;unsigned used_=0,limit_;
public:
    explicit InputGate(unsigned limit):limit_(limit){}
    static int64_t clockMs(){return std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();}
    bool allow(int64_t now=clockMs()){std::lock_guard lock(mutex_);if(!window_ || now-window_>=1000){window_=now;used_=0;}if(used_>=limit_)return false;++used_;return true;}
};
// Transitions stay ordered. Only adjacent movement samples may be coalesced.
// An overflow/explicit reset discards obsolete work and puts a release barrier
// first, so a dropped key-up cannot leave a previously delivered key held.
template<size_t Limit=256> class InputQueue {
    static_assert(Limit>0);
    struct Entry {Json value;int64_t at;bool movement;};
    mutable std::mutex mutex_;std::deque<Entry> data_;
    static std::optional<uint64_t> authority(const Json& value){
        auto field=value.find("_nativeAuthority");
        if(field==value.end() || !field->is_number_unsigned() || !field->get<uint64_t>())return {};
        return field->get<uint64_t>();
    }
    void releaseLocked(int64_t now,const Json* cause=nullptr){
        // Preserve locally stamped authority only when every discarded entry
        // belongs to the same generation. Never rebind an old reset to a new
        // controller. Untagged Viewer queues keep their original wire shape.
        auto generation=cause?authority(*cause):data_.empty()?std::optional<uint64_t>{}:authority(data_.front().value);
        if(generation)for(const auto& entry:data_)if(authority(entry.value)!=generation){generation.reset();break;}
        Json reset={{"t","release"}};if(generation)reset["_nativeAuthority"]=*generation;
        const Json* origin=cause?cause:data_.empty()?nullptr:&data_.front().value;
        if(origin && origin->contains("controlToken") && origin->at("controlToken").is_string() && origin->at("controlToken").get_ref<const std::string&>().size()==64 &&
           origin->contains("controlEpoch") && origin->at("controlEpoch").is_number_unsigned()){
            bool same=true;for(const auto& entry:data_)if(!entry.value.contains("controlToken") || !entry.value.contains("controlEpoch") || entry.value.at("controlToken")!=origin->at("controlToken") || entry.value.at("controlEpoch")!=origin->at("controlEpoch")){same=false;break;}
            if(same){reset["controlToken"]=origin->at("controlToken");reset["controlEpoch"]=origin->at("controlEpoch");}
        }
        data_.clear();data_.push_back({std::move(reset),now,false});++resets;
    }
public:
    static constexpr int64_t MaxAgeUs=500000;
    std::atomic<uint64_t> coalesced=0,overflows=0,resets=0,expired=0;
    bool push(Json value,int64_t now=microseconds()) {
        auto event=parseInput(value);if(!event)return false;
        std::lock_guard lock(mutex_);
        if(event->kind==InputEvent::Kind::Release){releaseLocked(now,&value);return true;}
        bool movement=event->kind==InputEvent::Kind::Mouse && event->action=="move";
        if(movement && !data_.empty() && data_.back().movement){data_.back()={std::move(value),now,true};++coalesced;return true;}
        if(data_.size()>=Limit){++overflows;if(!movement)releaseLocked(now,&value);return false;}
        data_.push_back({std::move(value),now,movement});return true;
    }
    std::optional<Json> pop(int64_t now=microseconds()) {
        std::lock_guard lock(mutex_);if(data_.empty())return {};
        // Even an aged reset is safe: do not replay aged presses after it.
        if(now-data_.front().at>MaxAgeUs){++expired;releaseLocked(now);}
        auto value=std::move(data_.front().value);data_.pop_front();return value;
    }
    void requestRelease(int64_t now=microseconds()){std::lock_guard lock(mutex_);releaseLocked(now);}
    void clear(){std::lock_guard lock(mutex_);data_.clear();}
    size_t size()const{std::lock_guard lock(mutex_);return data_.size();}
};
namespace detail {
inline constexpr ULONG_PTR InputMarker=0x33545649; // Shared with the WPF feedback filter; not an authorization token.
// Physical pixels only. Aim at the centre of each absolute input bin,
// including on secondary monitors to the left/above the primary display.
inline LONG absolutePixel(LONG value,LONG origin,LONG extent) {
    if(extent<2)return 0;
    const auto offset=std::clamp<int64_t>(int64_t(value)-origin,0,int64_t(extent)-1);
    return static_cast<LONG>(((offset*2+1)*32768)/extent);
}
inline bool injectMove(POINT point) {
    int left=GetSystemMetrics(SM_XVIRTUALSCREEN),top=GetSystemMetrics(SM_YVIRTUALSCREEN);
    int width=GetSystemMetrics(SM_CXVIRTUALSCREEN),height=GetSystemMetrics(SM_CYVIRTUALSCREEN);
    if(width<2 || height<2)return false;
    INPUT input{};input.type=INPUT_MOUSE;input.mi.dwExtraInfo=InputMarker;input.mi.dx=absolutePixel(point.x,left,width);input.mi.dy=absolutePixel(point.y,top,height);
    input.mi.dwFlags=MOUSEEVENTF_MOVE|MOUSEEVENTF_ABSOLUTE|MOUSEEVENTF_VIRTUALDESK;
    return SendInput(1,&input,sizeof(input))==1;
}
inline bool injectButton(int button,bool down) {
    DWORD flag=button==0?MOUSEEVENTF_LEFTDOWN:button==1?MOUSEEVENTF_RIGHTDOWN:MOUSEEVENTF_MIDDLEDOWN;
    if(!down)flag=button==0?MOUSEEVENTF_LEFTUP:button==1?MOUSEEVENTF_RIGHTUP:MOUSEEVENTF_MIDDLEUP;
    INPUT input{};input.type=INPUT_MOUSE;input.mi.dwExtraInfo=InputMarker;input.mi.dwFlags=flag;
    return SendInput(1,&input,sizeof(input))==1;
}
inline bool injectWheel(int delta) {
    INPUT input{};input.type=INPUT_MOUSE;input.mi.dwExtraInfo=InputMarker;input.mi.dwFlags=MOUSEEVENTF_WHEEL;input.mi.mouseData=static_cast<DWORD>(delta);
    return SendInput(1,&input,sizeof(input))==1;
}
inline INPUT keyEvent(WORD vk,bool down,UINT scan) {
    // Scan-code injection follows the host keyboard layout instead of trusting
    // a layout-specific virtual key from the remote machine.
    // These logical navigation keys use the enhanced cluster. Without E0 the
    // same scan codes mean keypad digits/decimal when the Host has Num Lock on.
    const bool navigation=(vk>=VK_PRIOR && vk<=VK_DOWN) ||
        vk==VK_INSERT || vk==VK_DELETE;
    INPUT input{};input.type=INPUT_KEYBOARD;input.ki.dwExtraInfo=InputMarker;
    if(scan) {
        input.ki.wScan=static_cast<WORD>(scan&0xFF);input.ki.dwFlags=KEYEVENTF_SCANCODE;
        if(navigation || ((scan>>8)&0xFF)==0xE0)input.ki.dwFlags|=KEYEVENTF_EXTENDEDKEY;
    } else input.ki.wVk=vk;
    if(!down)input.ki.dwFlags|=KEYEVENTF_KEYUP;
    return input;
}
inline bool injectKey(WORD vk,bool down) {
    auto input=keyEvent(vk,down,MapVirtualKeyW(vk,MAPVK_VK_TO_VSC_EX));
    return SendInput(1,&input,sizeof(input))==1;
}
inline std::array<INPUT,2> unicodePairEvents(WORD unit){
    std::array<INPUT,2> inputs{};
    for(auto& input:inputs){input.type=INPUT_KEYBOARD;input.ki.wScan=unit;input.ki.dwFlags=KEYEVENTF_UNICODE;input.ki.dwExtraInfo=InputMarker;}
    inputs[1].ki.dwFlags|=KEYEVENTF_KEYUP;
    return inputs;
}
inline UINT injectUnicodePair(WORD unit){
    auto inputs=unicodePairEvents(unit);
    return SendInput(2,inputs.data(),sizeof(INPUT));
}
inline bool injectUnicodeUp(WORD unit){
    INPUT input{};input.type=INPUT_KEYBOARD;input.ki.wScan=unit;input.ki.dwFlags=KEYEVENTF_UNICODE|KEYEVENTF_KEYUP;input.ki.dwExtraInfo=InputMarker;
    return SendInput(1,&input,sizeof(INPUT))==1;
}
}
struct InputInjector {
    std::function<bool(POINT)> move=detail::injectMove;
    std::function<bool(int,bool)> button=detail::injectButton;
    std::function<bool(int)> wheel=detail::injectWheel;
    std::function<bool(WORD,bool)> key=detail::injectKey;
    std::function<UINT(WORD)> unicodePair=detail::injectUnicodePair;
    std::function<bool(WORD)> unicodeUp=detail::injectUnicodeUp;
    // Optional cross-worker transaction; never acquire this outside the local
    // RemoteInput mutex. Cleanup may release existing ownership after poison.
    std::function<bool(bool)> begin=[](bool){return true;};
    std::function<void()> end=[]{};
};
class RemoteInput {
    mutable std::mutex mutex_;
    std::atomic<uint64_t> generation_{1};
    RECT desktop_{};bool enabled_=false;
    std::set<WORD> keys_,unicodeHeld_;std::set<int> buttons_;
    InputInjector injector_;
    InputGate mouseGate_,keyGate_,textGate_{20};
    struct Transaction {InputInjector& injector;bool acquired;Transaction(InputInjector& i,bool cleanup):injector(i),acquired(i.begin(cleanup)){}~Transaction(){if(acquired)injector.end();}};
    void releaseLocked() {
        for(auto it=unicodeHeld_.begin();it!=unicodeHeld_.end();) {
            if(injector_.unicodeUp(*it)){++released;it=unicodeHeld_.erase(it);}else{++releaseFailures;++it;}
        }
        for(auto it=keys_.begin();it!=keys_.end();) {
            if(injector_.key(*it,false)){++released;it=keys_.erase(it);}else{++releaseFailures;++it;}
        }
        for(auto it=buttons_.begin();it!=buttons_.end();) {
            if(injector_.button(*it,false)){++released;it=buttons_.erase(it);}else{++releaseFailures;++it;}
        }
    }
public:
    std::atomic<uint64_t> applied=0,dropped=0,released=0,keyApplied=0,mouseApplied=0,releaseFailures=0;
    explicit RemoteInput(InputInjector injector={},unsigned mouseLimit=300,unsigned keyLimit=100,unsigned textLimit=20):injector_(injector),mouseGate_(mouseLimit),keyGate_(keyLimit),textGate_(textLimit){}
    uint64_t generation()const noexcept{return generation_.load(std::memory_order_acquire);}
    bool setInjector(InputInjector injector){std::lock_guard lock(mutex_);if(enabled_ || !keys_.empty() || !buttons_.empty() || !unicodeHeld_.empty())return false;injector_=std::move(injector);return true;}
    void configure(RECT desktop,bool enabled){std::lock_guard lock(mutex_);
        auto previous=generation_.load(std::memory_order_relaxed);
        if(previous==UINT64_MAX){enabled_=false;Transaction transaction(injector_,true);if(transaction.acquired)releaseLocked();throw std::runtime_error("Native input generation exhausted");}
        generation_.store(previous+1,std::memory_order_release);
        desktop_=desktop;enabled_=enabled;if(!enabled){Transaction transaction(injector_,true);if(transaction.acquired)releaseLocked();}
    }
    bool disable(){std::lock_guard lock(mutex_);enabled_=false;
        auto previous=generation_.load(std::memory_order_relaxed);if(previous!=UINT64_MAX)generation_.store(previous+1,std::memory_order_release);
        Transaction transaction(injector_,true);if(!transaction.acquired)return false;
        releaseLocked();return keys_.empty()&&buttons_.empty()&&unicodeHeld_.empty();
    }
    // permitted is evaluated while holding the input mutex and must not call
    // back into RemoteInput. Authoritative disable() remains available for
    // owned key/button cleanup, independent of packet authorization/rate limits.
    bool apply(const Json& value,int64_t rateTimeMs=InputGate::clockMs(),const std::function<bool()>& permitted={},std::optional<uint64_t> expectedGeneration={},bool* copied=nullptr) {
        auto event=parseInput(value);if(!event){++dropped;return false;}
        std::lock_guard lock(mutex_);
        if((expectedGeneration && (!*expectedGeneration || *expectedGeneration!=generation_.load(std::memory_order_relaxed))) ||
           (event->kind!=InputEvent::Kind::Text && permitted && !permitted())){++dropped;return false;}
        Transaction transaction(injector_,event->kind==InputEvent::Kind::Release);
        if(!transaction.acquired){++dropped;return false;}
        if(event->kind!=InputEvent::Kind::Text && permitted && !permitted()){++dropped;return false;}
        if(event->kind==InputEvent::Kind::Release){releaseLocked();return true;}
        if(event->kind==InputEvent::Kind::Text){
            // Keep the last-moment check once per Unicode unit below. Do not
            // consume an extra check before releasing this generation's keys.
            if(!enabled_ || !textGate_.allow(rateTimeMs)){++dropped;return false;}
            releaseLocked(); // Never type with a remotely held Ctrl/Alt/Shift/button.
            if(!keys_.empty() || !buttons_.empty() || !unicodeHeld_.empty()){++dropped;return false;}
            for(auto unit:event->text){
                if(permitted && !permitted()){++dropped;return false;}
                UINT sent=injector_.unicodePair(static_cast<WORD>(unit));
                if(sent!=2){if(sent==1){unicodeHeld_.insert(static_cast<WORD>(unit));releaseLocked();}++dropped;return false;}
            }
            ++applied;++keyApplied;return true;
        }
        bool ownedKeyUp=event->kind==InputEvent::Kind::Key && !event->down && keys_.contains(static_cast<WORD>(event->vk));
        bool ownedButtonUp=event->kind==InputEvent::Kind::Mouse && event->action=="up" && buttons_.contains(event->button);
        bool ownedRelease=ownedKeyUp || ownedButtonUp;
        if((!enabled_ && !ownedRelease) || (!ownedRelease && (event->kind==InputEvent::Kind::Key?!keyGate_.allow(rateTimeMs):!mouseGate_.allow(rateTimeMs)))){++dropped;return false;}
        bool ok=true;
        if(event->kind==InputEvent::Kind::Key) {
            const bool copy=copied && event->down && event->vk=='C' && keys_.size()==1 &&
                (keys_.contains(VK_CONTROL)||keys_.contains(VK_LCONTROL)||keys_.contains(VK_RCONTROL));
            ok=injector_.key(static_cast<WORD>(event->vk),event->down);
            if(ok && copy)*copied=true;
            if(ok){if(event->down)keys_.insert(static_cast<WORD>(event->vk));else keys_.erase(static_cast<WORD>(event->vk));}
            else if(ownedKeyUp)++releaseFailures;
        } else {
            auto target=remotePixel(desktop_,event->x,event->y);ok=enabled_?injector_.move(target):true;
            if(ownedButtonUp){ok=injector_.button(event->button,false);if(ok)buttons_.erase(event->button);else ++releaseFailures;}
            else if(ok && event->action=="down"){ok=injector_.button(event->button,true);if(ok)buttons_.insert(event->button);}
            else if(ok && event->action=="up")ok=injector_.button(event->button,false);
            else if(ok && event->action=="wheel")ok=injector_.wheel(event->delta);
        }
        if(ok){++applied;if(event->kind==InputEvent::Kind::Key)++keyApplied;else ++mouseApplied;}
        else ++dropped;
        return ok;
    }
};
inline RemoteInput remoteInput;
inline InputQueue<> viewerInputQueue;
// Per-process, auto-reset hint. The queue and its epoch fences remain authoritative.
// If event creation fails the normal 1 ms poll remains available.
inline HANDLE viewerInputWake() noexcept {
    struct Wake {
        HANDLE event=CreateEventW(nullptr,FALSE,FALSE,nullptr);
        ~Wake(){if(event)CloseHandle(event);}
    };
    static Wake wake;
    return wake.event;
}
inline void notifyViewerInput() noexcept {if(auto wake=viewerInputWake())SetEvent(wake);}
inline InputGate viewerMouseGate{300},viewerKeyGate{100},viewerTextGate{15};
inline std::mutex viewerInputMutex;
inline std::atomic<UINT> viewerSourceWidth{0},viewerSourceHeight{0};
inline std::atomic_bool viewerControlEnabled=false;
// Owner selection is independent of authorization and survives reconnect/reset.
inline std::atomic_bool viewerFocused=true;
inline uint64_t viewerFocusEpoch=0; // Owner focus generation, guarded by viewerInputMutex.
inline constexpr UINT ViewerFocusLostMessage=WM_APP+4;
inline std::atomic_bool viewerTextSupported=false;
inline std::atomic_bool viewerVideoPresented=false;
// Set only after the authenticated host acknowledges local-cursor rendering for
// this control session. Until then the composited remote cursor is authoritative.
inline std::atomic_bool viewerLocalCursor=false;
inline uint64_t viewerInputEpoch=0; // Guarded by viewerInputMutex; local IPC generation, not authorization.
inline bool queueViewerInput(Json value,int64_t rateTimeMs=InputGate::clockMs(),std::optional<uint64_t> expectedEpoch={},std::optional<uint64_t> expectedFocus={}) {
    auto event=parseInput(value);if(!event)return false;
    std::lock_guard lock(viewerInputMutex);
    if(expectedEpoch && (!*expectedEpoch || *expectedEpoch!=viewerInputEpoch))return false;
    if(expectedFocus && (!*expectedFocus || *expectedFocus!=viewerFocusEpoch))return false;
    if((!viewerControlEnabled.load() || !viewerFocused.load()) && event->kind!=InputEvent::Kind::Release)return false;
    if(event->kind==InputEvent::Kind::Text && (!viewerTextSupported || event->epoch!=viewerInputEpoch))return false;
    bool release=event->kind==InputEvent::Kind::Release ||
        (event->kind==InputEvent::Kind::Key && !event->down) ||
        (event->kind==InputEvent::Kind::Mouse && event->action=="up");
    if(!release && !(event->kind==InputEvent::Kind::Text?viewerTextGate:event->kind==InputEvent::Kind::Key?viewerKeyGate:viewerMouseGate).allow(rateTimeMs))return false;
    if(event->kind!=InputEvent::Kind::Release)value["ownerFocus"]=viewerFocusEpoch;
    const bool accepted=viewerInputQueue.push(std::move(value));
    if(accepted || release)notifyViewerInput();
    return accepted;
}
enum class InputDispatch {Stale,Sent,Failed};
template<class Send> InputDispatch dispatchViewerInput(Json value,Send send){
    // The media worker may have popped an event before the owner deselected it.
    // Serialize its final nonblocking handoff with focus ACK, not merely enqueue.
    std::lock_guard lock(viewerInputMutex);
    const bool release=value.value("t",std::string{})=="release";
    if(!release && (!viewerControlEnabled || !viewerFocused || value.value("ownerFocus",uint64_t{0})!=viewerFocusEpoch))return InputDispatch::Stale;
    value.erase("ownerFocus"); // Local bookkeeping never goes to the remote peer.
    return send(value)?InputDispatch::Sent:InputDispatch::Failed;
}
enum class InputDrain {Drained,Blocked,Inactive,Failed};
template<class Live,class Writable,class Send>
InputDrain drainViewerInput(Live live,Writable writable,Send send){
    // Bound one pass to the current batch. A full SCTP buffer can appear
    // after ANY successful send. Leave the next event in the queue so its
    // age, focus generation and any pending release barrier still apply.
    const auto count=viewerInputQueue.size();
    for(size_t i=0;i<count;++i){
        if(!live())return InputDrain::Inactive;
        if(!writable())return InputDrain::Blocked;
        auto event=viewerInputQueue.pop();
        if(!event)break;
        if(!live())return InputDrain::Inactive;
        if(dispatchViewerInput(std::move(*event),send)==InputDispatch::Failed){
            // Once handed to send(), never replay an uncertain transition.
            viewerInputQueue.requestRelease();
            return InputDrain::Failed;
        }
    }
    return InputDrain::Drained;
}
inline bool setViewerFocused(bool focused,uint64_t generation=0){
    std::lock_guard lock(viewerInputMutex);
    if(generation){if(generation<=viewerFocusEpoch)return false;viewerFocusEpoch=generation;}
    viewerFocused=focused;
    // Serialize with every producer. Replace pending presses/text with one bounded
    // release barrier; focus must neither rotate the IPC epoch nor grant control.
    if(!focused || generation){viewerInputQueue.requestRelease();notifyViewerInput();}
    return true;
}
inline bool swallowUnfocusedViewerMouse(UINT message){
    if(!viewerMouseMessage(message) || viewerFocused.load())return false;
    if(message==WM_LBUTTONDOWN || message==WM_RBUTTONDOWN || message==WM_MBUTTONDOWN)
        publishDesktop({{"type","activate-request"}});
    // Selection is acknowledged only by the owner's focus command. Even if the
    // owner selects us immediately, this activation click is never remote input.
    return true;
}
// Viewer-side viewport contract shared by the native window procedure and the
// media thread. Permission is explicit; zero source dimensions disable mapping.
inline uint64_t enableViewerControl(bool enabled){std::lock_guard lock(viewerInputMutex);++viewerInputEpoch;viewerControlEnabled=enabled;viewerTextSupported=false;viewerLocalCursor=false;viewerInputQueue.clear();return viewerInputEpoch;}
inline void resetViewerInput(){std::lock_guard lock(viewerInputMutex);viewerSourceWidth=0;viewerSourceHeight=0;viewerControlEnabled=false;viewerTextSupported=false;viewerLocalCursor=false;viewerVideoPresented=false;++viewerInputEpoch;viewerInputQueue.clear();}
class InputSessionScope {
    RemoteInput& input_;
public:
    explicit InputSessionScope(RemoteInput& input=remoteInput):input_(input){}
    InputSessionScope(const InputSessionScope&)=delete;
    InputSessionScope& operator=(const InputSessionScope&)=delete;
    ~InputSessionScope(){
        bool clean=false;
        for(int attempt=0;attempt<3;++attempt){clean=input_.disable();if(clean)break;if(attempt<2)std::this_thread::sleep_for(std::chrono::milliseconds(5));}
        resetViewerInput();
        if(!clean)std::cerr<<"INPUT_CLEANUP_REJECTED: OS input release failed; no privilege bypass attempted\n";
    }
};
}
