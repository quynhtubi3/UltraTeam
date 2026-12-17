#pragma once
#include "profiles.h"
namespace nova {
inline Options resolveOptions(Options o,UINT displayWidth,UINT displayHeight) {
    const Profile profile=parseProfile(o.profile); const auto spec=profileSpec(profile);
    if(!o.fpsExplicit) o.fps=spec.fps;
    if(!o.bitrateExplicit) o.bitrate=spec.bitrate;
    if(!o.widthExplicit && !o.heightExplicit) {
        UINT w=spec.native?displayWidth:std::min(spec.width,displayWidth);
        UINT h=spec.native?displayHeight:std::min(spec.height,displayHeight);
        const RECT fit=fitRect(displayWidth,displayHeight,w,h);
        o.width=std::max<UINT>(2,static_cast<UINT>(fit.right-fit.left)&~1u);
        o.height=std::max<UINT>(2,static_cast<UINT>(fit.bottom-fit.top)&~1u);
    } else {
        if(!o.widthExplicit) o.width=spec.native?displayWidth:spec.width;
        if(!o.heightExplicit) o.height=spec.native?displayHeight:spec.height;
    }
    validateMediaFormat(o); return o;
}
}
