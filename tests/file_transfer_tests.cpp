#include "network/file_transfer.h"
#include <winioctl.h>
#include <cstdio>
#include <fstream>
#include <random>
#include <stdexcept>
using namespace nova::net;
namespace {
int checks=0;
void require(bool ok,const std::string& what){++checks;if(!ok)throw std::runtime_error(what+" (check "+std::to_string(checks)+")");}
std::string utf8(const std::filesystem::path& path){
    const auto wide=path.wstring();
    const int size=WideCharToMultiByte(CP_UTF8,0,wide.data(),static_cast<int>(wide.size()),nullptr,0,nullptr,nullptr);
    std::string text(static_cast<size_t>(size),'\0');
    WideCharToMultiByte(CP_UTF8,0,wide.data(),static_cast<int>(wide.size()),text.data(),size,nullptr,nullptr);
    return text;
}
void writeFile(const std::filesystem::path& path,size_t size,uint32_t seed=7){
    std::ofstream file(path,std::ios::binary);std::mt19937 random(seed);
    for(size_t i=0;i<size;++i){const auto value=static_cast<char>(random()&0xFF);file.write(&value,1);}
}
std::string readFile(const std::filesystem::path& path){
    std::ifstream file(path,std::ios::binary);return std::string(std::istreambuf_iterator<char>(file),{});
}
// Logical size without writing the payload, so 64-bit size paths can be
// exercised without moving gigabytes through the harness.
void sparseFile(const std::filesystem::path& path,uint64_t size){
    HANDLE handle=CreateFileW(path.c_str(),GENERIC_WRITE,0,nullptr,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
    require(handle!=INVALID_HANDLE_VALUE,"sparse create");
    DWORD returned=0;
    DeviceIoControl(handle,FSCTL_SET_SPARSE,nullptr,0,nullptr,0,&returned,nullptr);
    LARGE_INTEGER distance{};distance.QuadPart=static_cast<LONGLONG>(size);
    const bool ok=SetFilePointerEx(handle,distance,nullptr,FILE_BEGIN) && SetEndOfFile(handle);
    CloseHandle(handle);
    require(ok,"sparse size");
}
std::filesystem::path scratch(const char* name){
    auto root=std::filesystem::temp_directory_path()/("3tview-file-" + std::string(name) + "-" + std::to_string(GetTickCount64()));
    std::filesystem::create_directories(root);return root;
}
const char* Session="0123456789ABCDEF0123456789ABCDEF";
const char* Nonce="AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899";
struct Link {
    FileBridge a,b;std::vector<Json> evA,evB;std::vector<std::string> textA,textB;
    int64_t now=1000000;bool corruptFirst=false,corruptPayload=false;size_t bufferedMock=0,bodyFrames=0;std::string session=Session,nonce=Nonce;
    explicit Link(int64_t expires=0){
        a.open(session,nonce,expires,[this](Json value){evA.push_back(std::move(value));},false);
        b.open(session,nonce,expires,[this](Json value){evB.push_back(std::move(value));},false);
        a.attach([this](const std::string& text){textA.push_back(text);b.receiveText(text);return true;},
                 [this](const std::vector<uint8_t>& frame){++bodyFrames;auto copy=frame;if(corruptFirst&&copy.size()>35){copy[35]^=0x01;corruptFirst=false;}else if(corruptPayload&&copy.size()>50){copy[50]^=0x01;corruptPayload=false;}b.receiveBinary(std::move(copy));return true;},
                 [this]{return bufferedMock;},[]{return true;});
        b.attach([this](const std::string& text){textB.push_back(text);a.receiveText(text);return true;},
                 [this](const std::vector<uint8_t>& frame){a.receiveBinary(frame);return true;},
                 [this]{return bufferedMock;},[]{return true;});
    }
    void Step(int64_t advance=100000){now+=advance;a.pump(now);b.pump(now);}
    void Ready(){for(int i=0;i<8 && !(ReadyA()&&ReadyB());++i)Step();require(ReadyA()&&ReadyB(),"file handshake");}
    bool ReadyA()const{return Any(evA,"file-state",true);}
    bool ReadyB()const{return Any(evB,"file-state",true);}
    static bool Any(const std::vector<Json>& events,const char* type,bool ready=false){for(auto& event:events)if(event.value("type","")==type && (!ready||event.value("ready",false)))return true;return false;}
    static Json Last(const std::vector<Json>& events,const char* type){Json value;for(auto& event:events)if(event.value("type","")==type)value=event;return value;}
    bool Offer(const std::filesystem::path& source,bool inGroup=false){return a.command({{"fileEpoch",a.epoch()},{"action","offer"},{"path",utf8(source)},{"inGroup",inGroup}});}
    bool ReverseOffer(const std::filesystem::path& source){return b.command({{"fileEpoch",b.epoch()},{"action","offer"},{"path",utf8(source)}});}
    bool Accept(bool overwrite=false){return b.command({{"fileEpoch",b.epoch()},{"action","accept"},{"transferId",pending},{"directory",utf8(destination)},{"overwrite",overwrite}});}
    bool ReverseAccept(bool overwrite=false){return a.command({{"fileEpoch",a.epoch()},{"action","accept"},{"transferId",pending},{"directory",utf8(destination)},{"overwrite",overwrite}});}
    std::string pending,destination;
    void StepUntil(std::function<bool()> done,int limit=400){for(int i=0;i<limit && !done();++i)Step();require(done(),"transfer did not finish");}
};
}
int main(){try{
    // Filename contract: the receiver only ever accepts a bare, safe filename.
    require(FileBridge::sanitizeName("b\xc3\xa1o c\xc3\xa1o.pdf")=="b\xc3\xa1o c\xc3\xa1o.pdf","unicode name");
    for(const auto* bad:{"../evil.txt","..\\evil.txt","C:\\Windows\\evil.txt","\\\\server\\share\\a","file:stream","CON","con.txt","NUL.txt","COM1.log","LPT9","trail.","trail ","bad|name.txt","bad?name.txt","bad*name.txt","bad\"name.txt","bad<name>.txt","","."})require(FileBridge::sanitizeName(bad).empty(),std::string("unsafe name accepted: ")+bad);
    require(FileBridge::sanitizeName(std::string(201,'a')+".txt").empty(),"overlong name");

    auto root=scratch("flow");
    {
        auto source=root/"pressure.bin",folder=root/"pressure";
        std::filesystem::create_directories(folder);
        writeFile(source,FileBridge::ChunkBytes*6+5);
        Link link;link.Ready();
        require(link.Offer(source),"pressure offer");link.Step();
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");
        link.destination=utf8(folder);require(link.Accept(),"pressure accept");
        link.a.easeTraffic(link.now);
        link.bufferedMock=FileBridge::ChunkBytes-42; // one byte short with header
        link.Step();link.Step();link.Step();
        require(!link.bodyFrames,"whole frame must fit before staging");
        --link.bufferedMock;link.Step();
        require(link.bodyFrames==1,"exact fit while congested");
        link.bufferedMock=0;link.Step();
        require(link.bodyFrames==2,"only one chunk per congested tick");
        link.bufferedMock=FileBridge::BufferedGateBytes-2*(FileBridge::ChunkBytes+43);
        link.Step(2500000);
        require(link.bodyFrames==4,"full frames including pending bytes respect the normal gate");
        link.bufferedMock=0;
        link.StepUntil([&]{return Link::Any(link.evA,"file-complete");});
        require(link.bodyFrames==7 && readFile(folder/source.filename())==readFile(source),"drain after congestion");
    }
    {
        Link link;link.Ready();
        auto folder=root/"patient";std::filesystem::create_directories(folder);
        link.destination=utf8(folder);
        std::vector<std::string> ids;
        for(int i=0;i<7;++i){
            auto source=root/("wait"+std::to_string(i)+".txt");writeFile(source,10+i);
            require(link.Offer(source,true),"pending group file");link.Step();
            ids.push_back(link.Last(link.evB,"file-offer").value("transferId",""));
        }
        link.Step(121000000);link.Step(3600000000LL);
        require(!Link::Any(link.evA,"file-error") && !Link::Any(link.evB,"file-cancelled"),"pending offers survive user wait");
        require(std::filesystem::is_empty(folder),"waiting is not consent");
        link.pending=ids.back();require(link.Accept(),"accept after one hour");
        link.StepUntil([&]{return Link::Any(link.evA,"file-complete");});
        require(std::filesystem::file_size(folder/"wait6.txt")==16,"late receipt verified");
        require(link.b.command({{"fileEpoch",link.b.epoch()},{"action","reject"},{"transferId",ids.front()}}),"decline after one hour");
        link.Step();link.Step();
        require(link.Last(link.evA,"file-error").value("code","")=="declined","late decline delivered");
        link.a.detach();
        require(link.Last(link.evA,"file-error").value("code","")=="channel-closed","session cleanup still clears offers");
    }
    {
        Link link;
        // Simulate a pre-batch receiver that never advertises multiOffer.
        link.a.receiveText(Json{{"v",1},{"type","FILE_READY"},{"sessionId",Session},{"nonce",Nonce},{"maxBytes",8192}}.dump());
        link.Ready();
        require(!link.Last(link.evA,"file-state").value("multiOffer",true),"legacy fallback");
        auto source=root/"legacy.txt";writeFile(source,12);
        require(link.Offer(source),"legacy first");link.Step();
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");
        require(link.Offer(source),"legacy second");link.Step();
        require(link.Last(link.evA,"file-error").value("code","")=="busy","legacy one slot");
        auto folder=root/"legacy";std::filesystem::create_directories(folder);link.destination=utf8(folder);
        require(link.Accept(),"legacy accept");
        link.StepUntil([&]{return Link::Any(link.evA,"file-complete");});
        require(std::filesystem::file_size(folder/"legacy.txt")==12,"legacy first still works");
    }
    {
        Link link;link.Ready();
        auto folder=root/"busy";std::filesystem::create_directories(folder);link.destination=utf8(folder);
        auto a=root/"large.dat",b=root/"small.dat";writeFile(a,200);writeFile(b,17);
        require(link.Offer(a),"slow first");link.Step();
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");
        require(link.Offer(b),"slow second");link.Step();
        link.bufferedMock=FileBridge::BufferedGateBytes;
        require(link.Accept(),"accept stalled first");
        auto first=link.pending;
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");
        require(link.Accept(),"accept queued second");
        link.Step();link.Step();link.Step(120000001);
        require(!Link::Any(link.evA,"file-error"),"queued selection survives long transfer");
        require(link.b.command({{"fileEpoch",link.b.epoch()},{"action","cancel"},{"transferId",first}}),"cancel first only");
        link.Step();link.bufferedMock=0;
        link.StepUntil([&]{return Link::Any(link.evA,"file-complete");});
        require(!std::filesystem::exists(folder/"large.dat") && std::filesystem::file_size(folder/"small.dat")==17,"second continues");
    }
    {
        Link link;link.Ready();
        auto folder=root/"batch";std::filesystem::create_directories(folder);
        link.destination=utf8(folder);
        std::vector<std::string> ids;
        for(int i=0;i<32;++i){
            auto path=root/(std::to_string(i)+".bin");writeFile(path,100+i);
            require(link.Offer(path,true),"batch offer");link.Step();
            auto offer=link.Last(link.evB,"file-offer");
            require(offer.value("name","")==utf8(path.filename()) && offer.value("inGroup",false),"all names before consent");
            ids.push_back(offer.at("transferId").get<std::string>());
        }
        require(std::filesystem::is_empty(folder),"nothing stored before consent");
        link.pending=ids[31];require(link.Accept(),"last first");
        link.pending=ids[0];require(link.Accept(),"also accept first");
        link.pending=ids[3];require(link.Accept(),"queue third decision");
        require(link.b.command({{"fileEpoch",link.b.epoch()},{"action","cancel"},{"transferId",ids[3]}}),"cancel queued");
        require(link.b.command({{"fileEpoch",link.b.epoch()},{"action","reject"},{"transferId",ids[12]}}),"decline middle");
        link.StepUntil([&]{return Link::Any(link.evA,"file-complete") && link.Last(link.evA,"file-complete").value("transferId","")==ids[0];});
        std::vector<std::string> saved;
        for(const auto& e:link.evB)if(e.value("type","")=="file-complete")saved.push_back(e.at("transferId").get<std::string>());
        require(saved==std::vector<std::string>{ids[31],ids[0]},"selected order and only selected");
        require(std::filesystem::file_size(folder/"31.bin")==131 && std::filesystem::file_size(folder/"0.bin")==100,"received sizes");
        require(!std::filesystem::exists(folder/"12.bin") && !std::filesystem::exists(folder/"3.bin"),"declined and cancelled absent");
    }
    {
        auto source=root/std::filesystem::path(L"ngu\u1ed3n g\u1ed1c.bin");writeFile(source,300000,11);
        auto incoming=root/"incoming";std::filesystem::create_directories(incoming);
        Link link;link.Ready();
        require(link.Offer(source,true),"group offer command");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        auto offer=link.Last(link.evB,"file-offer");
        require(offer.value("direction","")=="in" && offer.value("size",0ull)==300000,"offer event");
        require(offer.value("inGroup",false) && link.Last(link.evA,"file-offer").value("inGroup",false),"both group cards carry the group marker");
        require(offer.value("name","")==utf8(source.filename()),"transfer carries the basename only");
        link.pending=offer.value("transferId","");link.destination=utf8(incoming);
        require(!offer.contains("hasPreview") && !offer.contains("preview"),"offer contains metadata only");
        require(link.Accept(),"accept command");
        link.StepUntil([&]{return !link.Last(link.evA,"file-complete").is_null() && !link.Last(link.evB,"file-complete").is_null();});
        auto sent=link.Last(link.evA,"file-complete"),received=link.Last(link.evB,"file-complete");
        require(sent.value("direction","")=="out" && sent.value("verified",false),"sender requires verification");
        require(received.value("direction","")=="in" && received.value("sha256","").size()==64,"receiver digest");
        auto saved=incoming/source.filename();
        require(std::filesystem::exists(saved),"final file exists");
        require(readFile(saved)==readFile(source),"bytes match");
        for(auto& entry:std::filesystem::directory_iterator(incoming))require(entry.path().extension()!=".part","staging quarantined");
    }
    {
        // Host -> viewer and viewer -> host share one contract: the reverse
        // direction (b offers, a accepts) must behave identically.
        auto source=root/"reverse.txt";writeFile(source,70000,13);
        auto incoming=root/"reverse-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();
        require(link.ReverseOffer(source),"reverse offer");
        link.StepUntil([&]{return !link.Last(link.evA,"file-offer").is_null();},40);
        auto offer=link.Last(link.evA,"file-offer");
        require(offer.value("direction","")=="in","reverse direction");
        require(!offer.value("inGroup",true),"legacy offers remain private");
        link.pending=offer.value("transferId","");link.destination=utf8(incoming);
        require(link.ReverseAccept(),"reverse accept");
        link.StepUntil([&]{return !link.Last(link.evB,"file-complete").is_null() && !link.Last(link.evA,"file-complete").is_null();});
        require(link.Last(link.evB,"file-complete").value("verified",false),"reverse sender verified");
        require(link.Last(link.evA,"file-complete").value("direction","")=="in","reverse receiver event");
        require(readFile(incoming/source.filename())==readFile(source),"reverse bytes match");
    }
    {
        // A multi-pump file still streams in bounded batches without losing bytes.
        auto source=root/"large.bin";writeFile(source,4*1024*1024,17);
        auto incoming=root/"large-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();require(link.Offer(source),"large offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");link.destination=utf8(incoming);
        require(link.Accept(),"large accept");
        link.StepUntil([&]{return !link.Last(link.evB,"file-complete").is_null();},600);
        require(std::filesystem::file_size(incoming/source.filename())==4*1024*1024,"large size");
        require(readFile(incoming/source.filename())==readFile(source),"large bytes match");
        require(Link::Any(link.evB,"file-progress"),"progress reported");
        for(auto& entry:std::filesystem::directory_iterator(incoming))require(entry.path().extension()!=".part","large staging quarantined");
    }
    {
        // A payload bit flip with valid offsets must fail the SHA-256 check.
        auto source=root/"checksum.bin";writeFile(source,100000,19);
        auto incoming=root/"checksum-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();require(link.Offer(source),"checksum offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");link.destination=utf8(incoming);
        link.corruptPayload=true;require(link.Accept(),"checksum accept");
        link.StepUntil([&]{return !link.Last(link.evB,"file-error").is_null();},80);
        require(link.Last(link.evB,"file-error").value("code","")=="checksum","receiver checksum failure");
        link.StepUntil([&]{return !link.Last(link.evA,"file-error").is_null();},80);
        require(link.Last(link.evA,"file-error").value("code","")=="checksum","sender learns of checksum failure");
        require(std::filesystem::is_empty(incoming),"corrupt file quarantined");
    }
    {
        // Reject and wrong-session offers never start intake.
        auto source=root/"reject.txt";writeFile(source,16);
        auto incoming=root/"reject-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();require(link.Offer(source),"offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        auto id=link.Last(link.evB,"file-offer").value("transferId","");
        require(link.b.command({{"fileEpoch",link.b.epoch()},{"action","reject"},{"transferId",id}}),"reject command");
        link.StepUntil([&]{return !link.Last(link.evA,"file-error").is_null();},40);
        require(link.Last(link.evA,"file-error").value("code","")=="declined","decline code");
        require(std::filesystem::is_empty(incoming),"no partial on reject");
        // Traversal / oversize / reserved names are rejected before any event.
        auto hostile=[&](const std::string& name,uint64_t size){return std::string("{\"v\":1,\"type\":\"FILE_OFFER\",\"sessionId\":\"")+Session+"\",\"nonce\":\""+Nonce+"\",\"transferId\":\"00112233445566778899AABBCCDDEEFF\",\"name\":\""+name+"\",\"size\":"+std::to_string(size)+"}";};
        link.evB.clear();
        link.b.receiveText(hostile("../evil.txt",4));link.Step();
        require(!Link::Any(link.evB,"file-offer"),"traversal offer rejected");
        link.b.receiveText(hostile("CON",4));link.Step();
        require(!Link::Any(link.evB,"file-offer"),"reserved offer rejected");
        link.b.receiveText(hostile("ok.bin",8ull*1024*1024*1024+1));link.Step();
        require(!Link::Any(link.evB,"file-offer"),"oversize offer rejected");
        require(link.textB.size()>=3,"rejections reach the sender");
        std::string wrongNonce=hostile("ok.bin",4);auto at=wrongNonce.find(Nonce);wrongNonce.replace(at,64,std::string(64,'B'));
        link.b.receiveText(wrongNonce);link.Step();
        require(!Link::Any(link.evB,"file-offer"),"wrong session ignored");
    }
    {
        // Sizes above 4 GiB must survive the wire and the unsigned 64-bit offer
        // contract; only the transfer itself is cancelled here.
        auto source=root/"huge.sparse";sparseFile(source,5ull*1024*1024*1024);
        auto incoming=root/"huge-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();
        require(link.Last(link.evB,"file-state").value("maxBytes",0ull)==8ull*1024*1024*1024,"advertised limit");
        require(link.Offer(source),"huge offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        auto offer=link.Last(link.evB,"file-offer");
        require(offer.value("size",0ull)==5ull*1024*1024*1024,"64-bit offer size");
        require(link.b.command({{"fileEpoch",link.b.epoch()},{"action","reject"},{"transferId",offer.value("transferId","")}}),"huge reject");
        link.StepUntil([&]{return !link.Last(link.evA,"file-error").is_null();},40);
        require(std::filesystem::file_size(source)==5ull*1024*1024*1024,"source size intact");
        std::filesystem::remove(source);
    }
    {
        // A peer that advertises an older smaller limit is honoured before the
        // offer starts, so the user sees a clear compatibility error.
        auto source=root/"peer-limit.bin";writeFile(source,4096,29);
        Link link;link.Ready();
        link.a.receiveText(std::string("{\"v\":1,\"type\":\"FILE_READY\",\"sessionId\":\"")+Session+"\",\"nonce\":\""+Nonce+"\",\"maxBytes\":1024}");link.Step();
        require(link.Offer(source),"peer-limit offer");
        link.Step();
        require(link.Last(link.evA,"file-error").value("code","")=="peer-limit","peer limit surfaced");
    }
    {
        // A channel that stops draining is cancelled by the stall watchdog, so
        // slow multi-GB transfers are bounded by progress rather than a deadline.
        auto source=root/"stall.bin";writeFile(source,300000,23);
        auto incoming=root/"stall-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();
        require(link.Offer(source),"stall offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");link.destination=utf8(incoming);
        link.bufferedMock=4*1024*1024;
        require(link.Accept(),"stall accept");
        link.StepUntil([&]{return !link.Last(link.evA,"file-status").is_null();},40);
        link.Step(200000000);
        require(link.Last(link.evA,"file-error").value("code","")=="transfer-stalled","stall watchdog");
        require(!link.Last(link.evB,"file-cancelled").is_null(),"receiver tears down stalled intake");
        require(std::filesystem::is_empty(incoming),"stalled staging removed");
    }
    {
        // A corrupted offset aborts both sides and quarantines the partial file.
        auto source=root/"corrupt.bin";writeFile(source,200000,5);
        auto incoming=root/"corrupt-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();require(link.Offer(source),"offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");link.destination=utf8(incoming);
        link.corruptFirst=true;require(link.Accept(),"accept");
        link.StepUntil([&]{return !link.Last(link.evA,"file-error").is_null();},40);
        require(link.Last(link.evA,"file-error").value("code","")=="invalid-offset","sender sees the failure");
        require(Link::Any(link.evB,"file-error"),"receiver reports the failure");
        require(std::filesystem::is_empty(incoming),"no final file after invalid chunk");
        // A late duplicate chunk must not resurrect work.
        link.Step(2000000);require(std::filesystem::is_empty(incoming),"late data ignored");
    }
    {
        // Empty files still hash, finalize and report verification end to end.
        auto source=root/"empty.txt";writeFile(source,0);
        auto incoming=root/"empty-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();require(link.Offer(source),"offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");link.destination=utf8(incoming);
        require(link.Accept(),"accept");
        link.StepUntil([&]{return !link.Last(link.evB,"file-complete").is_null();});
        require(std::filesystem::file_size(incoming/source.filename())==0,"empty file finalized");
    }
    {
        // Existing files require explicit overwrite.
        auto source=root/"exists.txt";writeFile(source,32,3);
        auto incoming=root/"exists-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();
        auto transfer=[&](bool overwrite){
            link.evA.clear();link.evB.clear();require(link.Offer(source),"offer");
            link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
            link.pending=link.Last(link.evB,"file-offer").value("transferId","");link.destination=utf8(incoming);
            link.Accept(overwrite);
            link.StepUntil([&]{return !link.Last(link.evB,"file-error").is_null() || !link.Last(link.evB,"file-complete").is_null();},120);
            link.StepUntil([&]{return !link.Last(link.evA,"file-error").is_null() || !link.Last(link.evA,"file-complete").is_null();},120);
        };
        transfer(false);require(!link.Last(link.evB,"file-complete").is_null(),"first copy succeeds");
        transfer(false);require(link.Last(link.evB,"file-error").value("code","")=="exists","existing file refused");
        require(std::filesystem::exists(incoming/source.filename()),"first copy kept");
        transfer(true);require(!link.Last(link.evB,"file-complete").is_null(),"overwrite succeeds");
    }
    {
        // Cancelling an in-flight transfer removes the staging file on the receiver.
        auto source=root/"cancel.bin";writeFile(source,2*1024*1024,9);
        auto incoming=root/"cancel-in";std::filesystem::create_directories(incoming);
        Link link;link.Ready();require(link.Offer(source),"offer");
        link.StepUntil([&]{return !link.Last(link.evB,"file-offer").is_null();},40);
        link.pending=link.Last(link.evB,"file-offer").value("transferId","");link.destination=utf8(incoming);
        require(link.Accept(),"accept");
        link.Step();link.Step(); // Accept reaches the sender; the first chunks stream in.
        require(link.b.command({{"fileEpoch",link.b.epoch()},{"action","cancel"},{"transferId",link.pending}}),"cancel command");
        link.StepUntil([&]{return !link.Last(link.evB,"file-cancelled").is_null();},40);
        link.StepUntil([&]{return !link.Last(link.evA,"file-cancelled").is_null();},40);
        require(std::filesystem::is_empty(incoming),"staging removed on cancel");
        require(!std::filesystem::exists(incoming/source.filename()),"no final file on cancel");
    }
    {
        // Session expiry aborts pending work instead of leaving it resolved later.
        auto source=root/"expire.txt";writeFile(source,8);
        Link link(1500000); // now starts at 1000000 us; authorization ends at 1.5 s.
        require(link.Offer(source),"offer before expiry");
        link.Step(100000);
        require(Link::Any(link.evA,"file-offer"),"offer accepted before expiry");
        link.Step(600000);
        require(link.Last(link.evA,"file-error").value("code","")=="authorization-expired","expired transfer aborted");
    }
    require(FileBridge::sanitizeName("normal-file (1).txt")=="normal-file (1).txt","ordinary name kept");
    std::filesystem::remove_all(root);
    return 0;
}catch(const std::exception& error){std::fprintf(stderr,"file transfer test failure: %s\n",error.what());return 1;}}
