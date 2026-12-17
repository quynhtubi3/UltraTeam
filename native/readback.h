#pragma once
#include "common.h"
#include "cursor.h"
namespace nova {
// Decides whether a frame can be read back incrementally. Correctness depends on
// DXGI dirty rectangles describing every desktop change for that frame, so any
// transform (rotation, scaling), any move rectangle, a cursor shape change or an
// unexpectedly large change falls back to the proven full-frame readback.
struct ReadbackPlan {
    bool full=true;
    const char* reason="initial";
    std::vector<RECT> rects;
    uint64_t bytes=0;
};
class ReadbackPlanner {
    bool initialized_=false;
    bool haveCursor_=false;
    RECT cursor_{};
    uint64_t cursorRevision_=0;
    static RECT aligned(RECT r,UINT width,UINT height) {
        r.left=std::max<LONG>(0,r.left)&~1L;
        r.top=std::max<LONG>(0,r.top)&~1L;
        r.right=std::min<LONG>(static_cast<LONG>(width),(r.right+1)&~1L);
        r.bottom=std::min<LONG>(static_cast<LONG>(height),(r.bottom+1)&~1L);
        return r;
    }
    static uint64_t area(const RECT& r) {
        return static_cast<uint64_t>(r.right-r.left)*static_cast<uint64_t>(r.bottom-r.top);
    }
public:
    // Forces the next frame to be a full readback (new session, new encoder,
    // resolution change, recovery replay).
    void invalidate(){initialized_=false;haveCursor_=false;cursorRevision_=0;}
    ReadbackPlan plan(const FrameTiming& timing,DXGI_MODE_ROTATION rotation,UINT sourceWidth,UINT sourceHeight,
        UINT targetWidth,UINT targetHeight,bool compositedCursor,
        const DXGI_OUTDUPL_POINTER_POSITION& position,const CursorImage& image,uint64_t revision) {
        ReadbackPlan result;
        const bool cursorVisible=compositedCursor && position.Visible && !image.pixels.empty() && image.width && image.height;
        RECT current{};
        if(cursorVisible) current=aligned({position.Position.x,position.Position.y,
            position.Position.x+static_cast<LONG>(image.width),position.Position.y+static_cast<LONG>(image.height)},targetWidth,targetHeight);
        const bool cursorMoved=cursorVisible && haveCursor_ &&
            (current.left!=cursor_.left || current.top!=cursor_.top || current.right!=cursor_.right || current.bottom!=cursor_.bottom);
        const bool cursorShapeChanged=cursorVisible && haveCursor_ && revision!=cursorRevision_;
        auto commit=[&]() {
            haveCursor_=cursorVisible;
            if(cursorVisible) { cursor_=current; cursorRevision_=revision; }
        };
        auto decide=[&](const char* reason,bool full) {
            result.reason=reason; result.full=full;
            if(full) { result.rects.clear(); result.bytes=0; }
            commit();
            return result;
        };
        // A visible cursor must be re-read at both its old and new position: the
        // compositor restores the desktop under the old one and DXGI never reports
        // cursor pixels as dirty desktop rectangles.
        uint64_t pixels=0;
        auto addCursorRects=[&]() {
            if(cursorVisible) { result.rects.push_back(current); pixels+=area(current); }
            if(haveCursor_ && (!cursorVisible || cursorMoved)) { result.rects.push_back(cursor_); pixels+=area(cursor_); }
        };
        if(!initialized_) { initialized_=true; return decide("first_frame",true); }
        if(rotation!=DXGI_MODE_ROTATION_IDENTITY) return decide("rotation",true);
        if(sourceWidth!=targetWidth || sourceHeight!=targetHeight) return decide("scaled",true);
        if(!timing.moveRects.empty() || timing.moved) return decide("move",true);
        if(cursorShapeChanged) return decide("cursor_shape",true);
        if(timing.dirtyRects.empty() || timing.dirty!=timing.dirtyRects.size()) {
            // Pointer-only, or dirty metadata we could not retain: only cursor
            // rectangles are safe, and only when the desktop itself did not change.
            if(timing.dirty!=timing.dirtyRects.size()) return decide("metadata",true);
            addCursorRects();
            if(result.rects.empty()) return decide("no_dirty",true);
            result.bytes=pixels*3/2;
            return decide("cursor_only",false);
        }
        addCursorRects();
        result.rects.reserve(result.rects.size()+timing.dirtyRects.size());
        for(const RECT& raw : timing.dirtyRects) {
            const RECT rect=aligned(raw,targetWidth,targetHeight);
            if(rect.right<=rect.left || rect.bottom<=rect.top) continue;
            result.rects.push_back(rect);
            pixels+=area(rect);
        }
        if(result.rects.empty()) return decide("empty",true);
        if(result.rects.size()>16) return decide("too_many",true);
        if(pixels*5>=static_cast<uint64_t>(targetWidth)*targetHeight*3) return decide("large_area",true);
        result.bytes=pixels*3/2;
        return decide("dirty",false);
    }
};
}
