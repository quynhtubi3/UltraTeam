#include "common.h"
#include "options.h"
#include "cursor.h"
#include "network/capture_cadence.h"
#include <iostream>
int main() {
    int failures=0, checks=0;
    auto expect=[&](bool condition,const char* name){ ++checks; if(!condition) { std::cerr << "FAIL " << name << '\n'; ++failures; } };
    {
        using namespace std::chrono;
        const auto start=steady_clock::time_point{};
        for(int fps:{24,25,30,60}){
            auto slot=nanoseconds(1000000000/fps);
            nova::net::CaptureCadence cadence(start);
            double late=0;
            expect(cadence.begin(start,slot,late),"first capture is immediate");
            cadence.missed(start,slot);
            expect(!cadence.begin(start+slot/8,slot,late),"no early retry");
            expect(cadence.begin(start+slot/4,slot,late)&&cadence.retrying(),"late desktop update gets an in-slot poll");
            cadence.missed(start+slot/4,slot);
            expect(!cadence.begin(start+slot/2,slot,late),"idle desktop has at most one retry per slot");
            expect(cadence.begin(start+slot,slot,late)&&!cadence.retrying(),"retry preserves regular cadence");
            expect(!cadence.begin(start+slot+slot/2,slot,late),"successful capture has no retry");
            expect(cadence.begin(start+9*slot+slot/2,slot,late),"scheduler resumes after a stall");
            expect(!cadence.begin(start+9*slot+slot/2,slot,late),"no catch-up burst");
            expect(cadence.begin(start+10*slot,slot,late),"late worker returns to original sampling grid");
        }
        // Same synthetic DXGI trace on both samplers: the regular acquisition
        // at 33 ms times out at 43 ms and the next desktop change is at 45 ms.
        // Compare the identical source, not two different video recordings.
        auto firstCapture=[&](bool retryEnabled){
            nova::net::CaptureCadence cadence(start);
            auto slot=nanoseconds(1000000000/30);
            double late=0;
            cadence.begin(start,slot,late);
            for(int t=1;t<100;++t){
                if(!cadence.begin(start+milliseconds(t),slot,late))continue;
                int end=t+(cadence.retrying()?0:10);
                if(end>=45)return std::max(45,t);
                if(retryEnabled)cadence.missed(start+milliseconds(end),slot);
            }
            return 100;
        };
        expect(firstCapture(false)==67 && firstCapture(true)==53,"late source update is picked up 14 ms earlier");
        // Vary source frame rate and phase independently of the 30 FPS host.
        // The synthetic source retains its newest frame, like duplication.
        for (int sourceFps : {24,25,30,60}) {
            for (int phaseMs : {0,7,15,23}) {
                for (bool retryEnabled : {false,true}) {
                    nova::net::CaptureCadence cadence(start);
                    const auto slot=nanoseconds(1000000000/30);
                    int lastFrame=-1, count=0;
                    std::vector<double> gaps;
                    int lastCaptureMs=0;
                    for (int t=0;t<10000;++t) {
                        double late=0;
                        if (!cadence.begin(start+milliseconds(t),slot,late))continue;
                        auto nextUpdate=phaseMs+((lastFrame+1)*1000+sourceFps-1)/sourceFps;
                        int end=std::min(t+(cadence.retrying()?0:10),std::max(t,nextUpdate));
                        if (end>=nextUpdate) {
                            lastFrame=(end-phaseMs)*sourceFps/1000;
                            if (count++)gaps.push_back(end-lastCaptureMs);
                            lastCaptureMs=end;
                        } else if(retryEnabled)cadence.missed(start+milliseconds(end),slot);
                        t=end;
                    }
                    auto p95=nova::percentile(gaps,.95);
                    std::cout<<"CADENCE_REPLAY source_fps="<<sourceFps<<" phase_ms="<<phaseMs
                        <<" retry="<<retryEnabled<<" frames="<<count<<" p95_ms="<<p95<<'\n';
                    expect(count>=sourceFps*8 || count>=295,"moving source sustains bounded sampling throughput");
                    expect(p95<=68,"no extended freeze on regular source");
                }
            }
        }
    }
    expect(std::isnan(nova::percentile({},0.95)),"missing measurements stay NaN");
    expect(nova::percentile({9,1,4,3,2},0.50)==3,"p50 nearest rank");
    expect(nova::percentile({9,1,4,3,2},0.95)==9,"p95 nearest rank");
    expect(nova::percentile({4},0.95)==4,"single observation");
    nova::Options o; nova::validate(o);
    auto rejected=[&](nova::Options bad){try{nova::validate(bad);return false;}catch(const std::invalid_argument&){return true;}};
    o.width=1919; expect(rejected(o),"odd NV12 width rejected");
    o={}; o.height=0; expect(rejected(o),"zero height rejected");
    o={}; o.fps=0; expect(rejected(o),"zero fps rejected");
    o={}; o.seconds=3601; expect(rejected(o),"unbounded benchmark duration rejected");
    o={}; o.seconds=18000;
    nova::validate(o,18000);
    auto hostFormat=nova::resolveOptions(o,1920,1080);
    expect(hostFormat.seconds==18000,"host format preserves authorized desktop run duration");
    nova::validateMediaFormat(hostFormat);
    hostFormat.width=1919;
    bool badFormat=false;
    try{nova::validateMediaFormat(hostFormat);}catch(const std::invalid_argument&){badFormat=true;}
    expect(badFormat,"viewer still rejects invalid negotiated dimensions for long desktop runs");
    o={}; o.listenSeconds=604800; nova::validate(o);
    o={}; o.listenSeconds=604801; expect(rejected(o),"unbounded listen duration rejected");
    o={}; o.width=7682; expect(rejected(o),"oversized texture rejected");
    o={}; o.bitrate=0; expect(rejected(o),"zero bitrate rejected");
    expect(nova::ms(nova::frequency())==1000.0,"QPC conversion");
    expect(nova::utf8(L"Vi\u1ec7t Nam")=="Vi\xE1\xBB\x87t Nam","UTF8 adapter labels");
    for(double p:{0.0,-0.1,1.1,static_cast<double>(NAN)}) {
        bool rejectedP=false; try { nova::percentile({1,2},p); } catch(const std::invalid_argument&) { rejectedP=true; }
        expect(rejectedP,"invalid percentile rejected without out-of-bounds indexing");
    }
    bool rejectedNan=false; try { nova::percentile({1,NAN},0.5); } catch(const std::invalid_argument&) { rejectedNan=true; }
    expect(rejectedNan,"non-finite measurement rejected");
    nova::InputCredits credits; credits.add(); credits.add(); credits.consume();
    expect(credits.ready() && credits.count()==1,"second async input credit preserved");
    credits.consume(); expect(!credits.ready(),"credits consumed exactly once");
    bool underflow=false; try { credits.consume(); } catch(const std::logic_error&) { underflow=true; }
    expect(underflow,"credit underflow rejected");
    credits.add(); credits.reset(); expect(!credits.ready(),"codec retry resets input credits");
    expect(nova::mftProvidesSample(MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES),"optional MFT sample allocation preferred");
    expect(nova::mftProvidesSample(MFT_OUTPUT_STREAM_PROVIDES_SAMPLES),"required MFT sample allocation");
    expect(!nova::mftProvidesSample(0),"client output sample required");
    expect(!nova::mftHasSample(MFT_OUTPUT_DATA_BUFFER_NO_SAMPLE),"event-only output not treated as video");
    expect(nova::mftHasSample(MFT_OUTPUT_DATA_BUFFER_INCOMPLETE),"incomplete flag still contains valid output");
    RECT fit=nova::fitRect(1920,1080,800,800);
    expect(fit.left==0 && fit.right==800 && fit.top==175 && fit.bottom==625,"wide desktop letterboxed in square preview");
    fit=nova::fitRect(1080,1920,800,800);
    expect(fit.top==0 && fit.bottom==800 && fit.left==175 && fit.right==625,"portrait desktop pillarboxed");
    o={}; o.softwareDecoder=true; expect(rejected(o),"CPU decoder requires explicit fallback permission");
    o.allowSoftware=true; nova::validate(o);
    std::atomic_bool stop=true; bool cancelled=false;
    try { nova::cancellationPoint(stop); } catch(const nova::Cancelled&) { cancelled=true; }
    expect(cancelled,"cancellation has a distinct exception from actual media failure");
    o={}; auto resolved=nova::resolveOptions(o,3840,2160);
    expect(resolved.width==1920 && resolved.height==1080 && resolved.fps==30,"balanced profile caps capture size");
    o.profile=L"low-latency"; resolved=nova::resolveOptions(o,1920,1080);
    expect(resolved.width==1280 && resolved.height==720 && resolved.fps==60 && resolved.bitrate==6000000,"low latency target settings");
    o.profile=L"high-quality"; resolved=nova::resolveOptions(o,2560,1440);
    expect(resolved.width==2560 && resolved.height==1440 && resolved.bitrate==16000000,"high quality native dimensions");
    o.width=854; o.height=482; o.fps=15; o.widthExplicit=o.heightExplicit=o.fpsExplicit=true;
    resolved=nova::resolveOptions(o,1920,1080);
    expect(resolved.width==854 && resolved.height==482 && resolved.fps==15,"CLI overrides independent of profile order");
    o={}; resolved=nova::resolveOptions(o,1080,1920);
    expect(resolved.width==606 && resolved.height==1080,"portrait aspect and NV12 alignment");
    bool profileRejected=false; try { nova::parseProfile(L"fake"); } catch(const std::invalid_argument&) { profileRejected=true; }
    expect(profileRejected,"unknown profile rejected");
    DXGI_OUTDUPL_POINTER_SHAPE_INFO shape{}; shape.Type=DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME; shape.Width=2; shape.Height=2; shape.Pitch=1;
    BYTE masks[]{0x80,0x40}; auto cursor=nova::decodeCursor(shape,masks);
    expect(cursor.height==1 && cursor.pixels[0]==255 && cursor.pixels[1]==0xff00,"mono AND/XOR masks decoded separately");
    shape.Type=DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR; shape.Width=1; shape.Height=1; shape.Pitch=4;
    BYTE bgra[]{3,2,1,128}; cursor=nova::decodeCursor(shape,bgra);
    expect(cursor.pixels[0]==0x80030201,"BGRA cursor converted to integer RGBA shader channels");
    bool cursorRejected=false; shape.Pitch=2;
    try { nova::decodeCursor(shape,bgra); } catch(const std::runtime_error&) { cursorRejected=true; }
    expect(cursorRejected,"truncated cursor pitch rejected");
    POINT raw=nova::sourcePixel(0,0,4,2,DXGI_MODE_ROTATION_ROTATE90);
    expect(raw.x==0 && raw.y==1,"inverse 90-degree coordinates");
    raw=nova::sourcePixel(1,3,4,2,DXGI_MODE_ROTATION_ROTATE270);
    expect(raw.x==0 && raw.y==1,"inverse 270-degree coordinates");
    nova::RunBudget budget; const auto end=budget.start(15);
    expect(budget.start(60)==end,"recovery cannot reset an established run deadline");
    {
        nova::ComRuntime runtime;
        nova::ComPtr<IMFCollection> events; nova::check(MFCreateCollection(&events),"Test MF collection");
        nova::ComPtr<IMFMediaEvent> event; nova::check(MFCreateMediaEvent(MEError,GUID_NULL,E_ABORT,nullptr,&event),"Test MF event");
        nova::check(events->AddElement(event.Get()),"Test event insertion");
        bool errorReported=false;
        try { nova::checkMftEvents(events.Get()); } catch(const nova::Error& e) { errorReported=e.hr==E_ABORT; }
        expect(errorReported,"in-band MFT error propagated instead of discarded");
    }
    std::cout << "checks=" << checks << " failures=" << failures << " (contracts only; no media smoke assertions)\n";
    return failures?1:0;
}
