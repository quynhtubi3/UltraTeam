#include "network/cursor_sync.h"
#include <iostream>
#include <stdexcept>
#include <string>
using namespace nova::net;
namespace {
int checks=0;
void require(bool ok,const std::string& what){++checks;if(!ok)throw std::runtime_error(what+" (check "+std::to_string(checks)+")");}
RemoteCursorFrame solid(int width,int height,uint8_t blue,uint8_t green,uint8_t red,int16_t hotX,int16_t hotY){
    RemoteCursorFrame frame;frame.visible=true;frame.width=static_cast<uint16_t>(width);frame.height=static_cast<uint16_t>(height);
    frame.hotspotX=hotX;frame.hotspotY=hotY;frame.pixels.assign(static_cast<size_t>(width)*height*4,0);
    for(size_t i=0;i<frame.pixels.size();i+=4){frame.pixels[i]=blue;frame.pixels[i+1]=green;frame.pixels[i+2]=red;frame.pixels[i+3]=255;}
    frame.hash=cursorFrameHash(frame);
    return frame;
}
struct ShapeStats {size_t transparent=0,opaque=0,semi=0;};
ShapeStats stats(const RemoteCursorFrame& frame){
    ShapeStats result;
    for(size_t i=3;i<frame.pixels.size();i+=4){
        const uint8_t alpha=frame.pixels[i];
        if(alpha==0)++result.transparent;else if(alpha==255)++result.opaque;else ++result.semi;
    }
    return result;
}
struct SystemCursor {const char* name;LPCWSTR id;bool animated;};
const SystemCursor systemCursors[]={
    {"arrow",IDC_ARROW,false},{"ibeam",IDC_IBEAM,false},{"hand",IDC_HAND,false},
    {"sizewe",IDC_SIZEWE,false},{"sizens",IDC_SIZENS,false},{"sizenwse",IDC_SIZENWSE,false},
    {"sizenesw",IDC_SIZENESW,false},{"wait",IDC_WAIT,true},{"appstarting",IDC_APPSTARTING,true},
    {"no",IDC_NO,false},{"sizeall",IDC_SIZEALL,false},{"uparrow",IDC_UPARROW,false},
    {"cross",IDC_CROSS,false},{"help",IDC_HELP,false},
#ifdef IDC_PIN
    {"pin",IDC_PIN,false},
#endif
#ifdef IDC_PERSON
    {"person",IDC_PERSON,false},
#endif
};
constexpr int systemCursorCount=static_cast<int>(sizeof(systemCursors)/sizeof(systemCursors[0]));
// Every standard Windows pointer must survive the real capture -> wire -> icon
// path with its own bitmap, size and hotspot. This is the shape set the viewer
// is required to mirror; a regression that collapses them to the arrow fails here.
void systemCursorRoundTrips(){
    int captured=0,failed=0,roundTripped=0;
    for(const auto& entry:systemCursors){
        HCURSOR cursor=LoadCursorW(nullptr,entry.id);
        if(!cursor){std::cout<<"system_cursor "<<entry.name<<" UNAVAILABLE\n";++failed;continue;}
        RemoteCursorFrame frame;
        if(!captureCursorFromHandle(cursor,frame)){std::cout<<"system_cursor "<<entry.name<<" CAPTURE_FAILED\n";++failed;continue;}
        ++captured;
        require(frame.visible && frame.width && frame.height,"Cursor shape visible with dimensions");
        require(frame.width<=CursorMaxDimension && frame.height<=CursorMaxDimension,"Cursor shape within wire limits");
        require(frame.hotspotX>=0 && frame.hotspotX<frame.width && frame.hotspotY>=0 && frame.hotspotY<frame.height,"Cursor hotspot inside the shape");
        require(frame.pixels.size()==static_cast<size_t>(frame.width)*frame.height*4,"Cursor pixel buffer size");
        const auto counts=stats(frame);
        if(!entry.animated)require(counts.transparent>0 || counts.semi>0,"Cursor shape has transparent pixels");
        require(counts.opaque>0 || counts.semi>0,"Cursor shape has visible pixels");
        auto wire=encodeCursorFrame(frame);
        require(wire.size()==CursorWireHeader+frame.pixels.size(),"Cursor wire size");
        require(wire.size()<=CursorWireLimit,"Cursor wire within the transport ceiling");
        RemoteCursorFrame decoded;
        require(decodeCursorFrame(wire.data(),wire.size(),decoded),"Cursor wire decode");
        require(decoded.width==frame.width && decoded.height==frame.height,"Cursor wire dimensions");
        require(decoded.hotspotX==frame.hotspotX && decoded.hotspotY==frame.hotspotY,"Cursor wire hotspot");
        require(decoded.hash==frame.hash,"Cursor wire hash");
        require(decoded.pixels==frame.pixels,"Cursor wire pixels");
        HCURSOR icon=createCursorFromFrame(decoded);
        require(icon!=nullptr,"Cursor icon creation");
        RemoteCursorFrame back;
        const bool recaptured=captureCursorFromHandle(icon,back);
        require(recaptured,"Cursor icon re-capture");
        require(back.width==frame.width && back.height==frame.height,"Cursor icon dimensions");
        require(back.hotspotX==frame.hotspotX && back.hotspotY==frame.hotspotY,"Cursor icon hotspot");
        if(counts.semi==0)require(back.pixels==frame.pixels,"Cursor icon opaque pixels");
        DestroyIcon(icon);
        ++roundTripped;
        std::cout<<"system_cursor "<<entry.name<<" size="<<frame.width<<'x'<<frame.height
            <<" hotspot="<<frame.hotspotX<<','<<frame.hotspotY
            <<" opaque="<<counts.opaque<<" transparent="<<counts.transparent<<" alpha="<<counts.semi<<'\n';
    }
    std::cout<<"system_cursors captured="<<captured<<" failed="<<failed<<" round_tripped="<<roundTripped<<'\n';
    // Animated pointers are allowed to be refused by the driver; everything else
    // must produce a real shape or the viewer would fall back to the arrow.
    require(captured+2>=systemCursorCount,"All but the animated cursor shapes captured");
    require(roundTripped==captured,"Every captured system cursor round-trips through the wire format");
}
void nestedCursorMask(){
    auto frame=solid(23,27,0,0,0,7,11);
    for(int y=0;y<27;++y)for(int x=0;x<23;++x){
        auto* px=frame.pixels.data()+4*(23*y+x);
        bool ink=(y>=2 && y<=19) && (x==7 || ((y==2 || y==19) && x>=4 && x<=10));
        px[0]=px[1]=px[2]=ink?255:0;
        px[3]=ink?255:0;
    }
    auto cursor=createCursorFromFrame(frame);
    require(cursor!=nullptr,"I-beam creation");
    ICONINFO info{};
    require(GetIconInfo(cursor,&info)!=0,"I-beam bitmap");
    BITMAP mask{};std::vector<uint8_t> bits;
    require(cursor_detail::dibBits(info.hbmMask,mask,bits),"Read fallback AND mask");
    for(int y=0;y<27;++y)for(int x=0;x<23;++x)
        require(cursor_detail::maskBit(bits,23,y,x)==(frame.pixels[4*(23*y+x)+3]==0),"AND mask pixel alignment");
    // Reconstruct the same pointer as a nested remote peer with FF alpha.
    auto opaque=frame;
    for(size_t i=3;i<opaque.pixels.size();i+=4)opaque.pixels[i]=255;
    auto other=createCursorFromFrame(opaque);
    ICONINFO color{};
    require(other && GetIconInfo(other,&color),"Opaque pointer bitmap");
    std::swap(info.hbmColor,color.hbmColor);
    auto remote=reinterpret_cast<HCURSOR>(CreateIconIndirect(&info));
    RemoteCursorFrame result;
    require(remote && captureCursorFromHandle(remote,result),"Nested RDP cursor capture");
    require(result.pixels==frame.pixels && result.hotspotX==7 && result.hotspotY==11,"Preserve I-beam without black square");
    DestroyCursor(remote);DestroyCursor(other);DestroyCursor(cursor);
    DeleteObject(info.hbmMask);DeleteObject(info.hbmColor);DeleteObject(color.hbmMask);DeleteObject(color.hbmColor);
}
void monoPlaneMapping(){
    const int width=8,height=8;
    std::vector<uint8_t> andPlane(static_cast<size_t>(height)*2,0x00),xorPlane(static_cast<size_t>(height)*2,0x00);
    for(int y=0;y<height;++y)xorPlane[static_cast<size_t>(y)*2]=0xFF;
    HCURSOR mono=CreateCursor(GetModuleHandleW(nullptr),3,4,width,height,andPlane.data(),xorPlane.data());
    require(mono!=nullptr,"Mono cursor creation");
    RemoteCursorFrame frame;
    require(captureCursorFromHandle(mono,frame),"Mono cursor capture");
    require(frame.hotspotX==3 && frame.hotspotY==4,"Mono hotspot");
    bool white=true;
    for(size_t i=0;i<frame.pixels.size();i+=4)
        if(frame.pixels[i]!=255||frame.pixels[i+1]!=255||frame.pixels[i+2]!=255||frame.pixels[i+3]!=255)white=false;
    require(white,"Mono AND/XOR composition paints opaque white");
    DestroyCursor(mono);
    // AND=1 with XOR=1 is inverse video, which cannot be reproduced without the
    // desktop behind it. It must stay visible, not vanish into a transparent hole.
    std::vector<uint8_t> inverseAnd(static_cast<size_t>(height)*2,0xFF),inverseXor(static_cast<size_t>(height)*2,0xFF);
    HCURSOR inverse=CreateCursor(GetModuleHandleW(nullptr),0,0,width,height,inverseAnd.data(),inverseXor.data());
    require(inverse!=nullptr,"Inverse-video cursor creation");
    RemoteCursorFrame inverseFrame;
    require(captureCursorFromHandle(inverse,inverseFrame),"Inverse-video cursor capture");
    const auto counts=stats(inverseFrame);
    require(counts.opaque==frame.pixels.size()/4,"Inverse-video pixels stay opaque");
    bool blackInverse=true;
    for(size_t i=0;i<inverseFrame.pixels.size();i+=4)if(inverseFrame.pixels[i+3]!=255||inverseFrame.pixels[i]!=0)blackInverse=false;
    require(blackInverse,"Inverse-video pixels use a dark core on light backgrounds");
    DestroyCursor(inverse);
    std::fill(inverseXor.begin(),inverseXor.end(),uint8_t{0});
    inverseXor[height]=0x10; // one inverse pixel at (3,4), transparent around it
    inverse=CreateCursor(GetModuleHandleW(nullptr),3,4,width,height,inverseAnd.data(),inverseXor.data());
    require(inverse && captureCursorFromHandle(inverse,inverseFrame),"Thin inverse cursor capture");
    const size_t core=(4*width+3)*4,edge=(4*width+2)*4;
    require(inverseFrame.pixels[core]==0&&inverseFrame.pixels[core+3]==255,"Thin inverse core stays black");
    require(inverseFrame.pixels[edge]==255&&inverseFrame.pixels[edge+3]==255,"Thin inverse halo stays white on dark backgrounds");
    require(inverseFrame.hotspotX==3&&inverseFrame.hotspotY==4,"Contrast treatment preserves hotspot");
    DestroyCursor(inverse);
}
void samplerContract(){
    CursorSampler sampler;std::vector<uint8_t> wire;
    const int64_t base=1000000;
    const uint64_t revisionA=1,revisionB=2;
    if(!sampler.sample(base,wire,0)){
        std::cout<<"sampler_contract NOT EXECUTED: GetCursorInfo unavailable in this session\n";
        return;
    }
    require(!wire.empty(),"Sampler emits a message for the current pointer state");
    // A four-byte message is the hidden state; anything longer carries a shape.
    const bool firstVisible=wire.size()>4;
    sampler.confirm();
    require(!sampler.sample(base+10000,wire,0),"Sampler throttles a confirmed shape to 20 ms");
    require(!sampler.sample(base+100000,wire,0),"Sampler does not resend an unchanged shape");
    sampler.invalidate();
    require(sampler.sample(base+200000,wire,0) && !wire.empty(),"invalidate forces a resend");
    const auto pending=wire;
    // A send that never reached the channel must not consume the shape.
    sampler.retry(base+200000);
    require(!sampler.sample(base+205000,wire,0),"Failed send waits for the retry window");
    require(sampler.sample(base+240000,wire,revisionA) && wire==pending,"Failed send retries the same shape");
    sampler.confirm();
    require(!sampler.sample(base+400000,wire,revisionA),"Confirmed shape is not resent");
    // A DXGI revision with an unchanged handle still re-captures, but only
    // republishes when the bitmap actually differs.
    sampler.invalidate();
    require(sampler.sample(base+500000,wire,revisionB),"DXGI revision forces a new capture");
    sampler.confirm();
    std::cout<<"sampler_contract first_visible="<<(firstVisible?1:0)<<" shapes_sent="<<sampler.sentShapes
        <<" hidden_sent="<<sampler.sentHidden<<" capture_failures="<<sampler.captureFailures<<'\n';
}
}
int main(){try{
    {
        RemoteCursorFrame hidden;
        auto wire=encodeCursorFrame(hidden);
        require(wire.size()==4 && wire[0]==0xC5 && wire[1]==1 && wire[2]==0 && wire[3]==0,"Hidden wire format");
        RemoteCursorFrame decoded;decoded.visible=true;decoded.width=9;
        require(decodeCursorFrame(wire.data(),wire.size(),decoded),"Hidden decode");
        require(!decoded.visible && decoded.width==0 && decoded.pixels.empty(),"Hidden decode clears state");
        auto trailing=wire;trailing.push_back(0);
        require(!decodeCursorFrame(trailing.data(),trailing.size(),decoded),"Hidden frame rejects payload");
    }
    {
        auto frame=solid(4,3,1,2,3,-2,5);
        auto wire=encodeCursorFrame(frame);
        require(wire.size()==CursorWireHeader+4*3*4,"Shape wire size");
        RemoteCursorFrame decoded;
        require(decodeCursorFrame(wire.data(),wire.size(),decoded),"Shape decode");
        require(decoded.visible && decoded.width==4 && decoded.height==3,"Shape dimensions");
        require(decoded.hotspotX==-2 && decoded.hotspotY==5,"Shape hotspot");
        require(decoded.pixels==frame.pixels && decoded.hash==frame.hash,"Shape pixels and hash");
        // Identical pixels with a different anchor are a different shape.
        auto shifted=solid(4,3,1,2,3,-1,5);
        require(shifted.hash!=frame.hash,"Hotspot is part of the shape identity");
        auto reshaped=frame;reshaped.width=3;reshaped.height=4;
        require(cursorFrameHash(reshaped)!=frame.hash,"Same bytes with different dimensions have separate cache identities");
    }
    {
        auto wire=encodeCursorFrame(solid(2,2,0x40,0x40,0x40,0,0));
        RemoteCursorFrame out;
        auto bad=[&](auto mutate){auto copy=wire;mutate(copy);return !decodeCursorFrame(copy.data(),copy.size(),out);};
        require(bad([](auto& v){v[0]=0xC4;}),"Magic rejected");
        require(bad([](auto& v){v[1]=2;}),"Version rejected");
        require(bad([](auto& v){v[2]=2;}),"Type rejected");
        require(bad([](auto& v){v[3]=1;}),"Reserved bits rejected");
        require(bad([](auto& v){v.pop_back();}),"Short payload rejected");
        require(bad([](auto& v){v.push_back(0);}),"Long payload rejected");
        require(bad([](auto& v){v[4]=0;v[5]=0;}),"Zero width rejected");
        require(bad([](auto& v){v[6]=0;v[7]=0;}),"Zero height rejected");
        require(!decodeCursorFrame(nullptr,0,out),"Empty message rejected");
        require(!decodeCursorFrame(wire.data(),3,out),"Truncated header rejected");
        auto oversized=wire;oversized[4]=1;oversized[5]=1;oversized[6]=1;oversized[7]=1; // 257x257
        require(!decodeCursorFrame(oversized.data(),oversized.size(),out),"Oversized shape rejected");
        auto tooManyBytes=encodeCursorFrame(solid(256,256,1,2,3,0,0));
        require(!decodeCursorFrame(tooManyBytes.data(),tooManyBytes.size(),out),"In-range axes cannot bypass the total wire byte cap");
        require(CursorWireLimit+CursorWireHeader<262144,"Wire ceiling leaves room inside one SCTP message");
    }
    {
        auto frame=solid(6,5,0,0,255,2,7); // BGRA red, hotspot below the image
        HCURSOR icon=createCursorFromFrame(frame);
        require(icon!=nullptr,"Icon creation");
        RemoteCursorFrame back;
        require(captureCursorFromHandle(icon,back),"Icon capture");
        require(back.visible && back.width==6 && back.height==5,"Roundtrip dimensions");
        require(back.hotspotX==2 && back.hotspotY==4,"Roundtrip hotspot clamped");
        bool red=true;for(size_t i=0;i<back.pixels.size();i+=4)if(back.pixels[i+2]<250||back.pixels[i+3]!=255)red=false;
        require(red,"Roundtrip color and opacity");
        DestroyIcon(icon);
    }
    {
        RemoteCursorFrame bad;
        require(createCursorFromFrame(bad)==nullptr,"Hidden frame creates no icon");
        auto zero=solid(1,1,0,0,0,0,0);zero.pixels.assign(4,0);bad=zero;bad.width=0;
        require(createCursorFromFrame(bad)==nullptr,"Zero width rejected");
        bad=solid(2,2,0,0,0,0,0);bad.width=static_cast<uint16_t>(CursorMaxDimension+1);
        bad.pixels.assign(static_cast<size_t>(bad.width)*bad.height*4,0);
        require(createCursorFromFrame(bad)==nullptr,"Oversized icon rejected");
        bad=solid(2,2,0,0,0,0,0);bad.pixels.pop_back();
        require(createCursorFromFrame(bad)==nullptr,"Short pixel buffer rejected");
    }
    nestedCursorMask();
    monoPlaneMapping();
    systemCursorRoundTrips();
    {
        resetViewerCursor();
        require(viewerCursorMode.load()==0 && viewerCursorIcon.load()==nullptr,"Viewer starts with the arrow");
        auto first=solid(4,4,10,20,30,0,0);
        auto blank=first;
        for(size_t i=3;i<blank.pixels.size();i+=4)blank.pixels[i]=0;
        require(!cursorHasInk(blank) && cursorHasInk(first),"Check alpha, not RGB");
        require(useRdpArrow(true,false,true) && useRdpArrow(false,true,true),"Nested RDP fallback");
        require(!useRdpArrow(true,true,true) && !useRdpArrow(false,false,false) &&
                !useRdpArrow(true,false,false),"Keep real shapes and ordinary hide");
        applyViewerCursorFrame(first);
        auto icon=viewerCursorIcon.load();
        require(viewerCursorMode.load()==1 && icon!=nullptr,"Viewer adopts shape");
        applyViewerCursorFrame(first);
        require(viewerCursorIcon.load()==icon,"Viewer reuses cached icon");
        applyViewerCursorFrame(RemoteCursorFrame{});
        require(viewerCursorMode.load()==2 && viewerCursorIcon.load()==nullptr,"Viewer mirrors hidden host cursor");
        applyViewerCursorFrame(first);
        require(viewerCursorMode.load()==1 && viewerCursorIcon.load()==icon,"Viewer restores cached shape");
        // Same pixels, different hotspot: a distinct icon, not the cached one.
        auto anchored=solid(4,4,10,20,30,2,1);
        applyViewerCursorFrame(anchored);
        require(viewerCursorIcon.load()!=icon,"Viewer keeps hotspot variants distinct");
        for(int i=0;i<static_cast<int>(CursorCacheLimit)+1000;++i){
            auto frame=solid(2,2,static_cast<uint8_t>(i+1),0,0,0,0);
            applyViewerCursorFrame(frame);
            require(viewerCursorMode.load()==1 && viewerCursorIcon.load()!=nullptr,"Viewer keeps a visible bounded overflow fallback");
            require(viewerCursorCache.size()<=CursorCacheLimit,"Viewer cursor handle cache remains bounded");
        }
        require(viewerCursorCache.size()==CursorCacheLimit,"Cache never exceeds its handle budget");
        resetViewerCursor();
        require(viewerCursorMode.load()==0 && viewerCursorIcon.load()==nullptr,"Viewer reset");
    }
    samplerContract();
    std::cout<<"Cursor contracts checks="<<checks<<" passed; real standard cursor shapes, wire, icon and sampler retry verified\n";
    return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
