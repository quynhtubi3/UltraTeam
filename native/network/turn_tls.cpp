#include <windows.h>
#include "turn_tls.h"
#include "turn_frames.h"
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Networking.h>
#include <winrt/Windows.Networking.Sockets.h>
#include <winrt/Windows.Storage.Streams.h>
#include <thread>
#include <mutex>
#include <atomic>
#include <deque>
#include <memory>
#include <chrono>

namespace {
using namespace winrt;
using namespace Windows::Foundation;
using namespace Windows::Networking;
using namespace Windows::Networking::Sockets;
using namespace Windows::Storage::Streams;
using namespace nova::relay;
using Clock=std::chrono::steady_clock;
using namespace std::chrono_literals;

// Allowlisted scalars only. Never store STUN bodies, credentials or addresses.
// These counters do not participate in any authorization or routing decision.
struct Trace {
    std::atomic<unsigned> stage{0},requests{0},reply{0},error{0};
    void observe(const Bytes& frame) noexcept {
        if(frame.size()<20 || frame[0]!=1)return;
        if(frame[1]==3){reply=200;return;}
        if(frame[1]!=0x13)return;
        for(size_t i=20;i+4<=frame.size();) {
            const size_t size=frame[i+2]*256u+frame[i+3];
            if(i+4+size>frame.size())return;
            if(frame[i]==0 && frame[i+1]==9 && size>=4) {
                unsigned code=(frame[i+6]&7)*100u+frame[i+7];
                if(code>=300 && code<=699)reply=code;
                return;
            }
            i+=4+padded(size);
        }
    }
};
Trace& traceFor(unsigned port) {
    static Trace ports[2];
    return ports[port==443?0:1];
}
// The worker owns all socket objects. Completions only wake the worker and
// never capture an ICE agent or its queues, including after cancellation.
struct Wake {
    handle event{CreateEventW(nullptr,FALSE,FALSE,nullptr)};
    Wake(){ if(!event) throw_last_error(); }
    void signal() const noexcept { SetEvent(event.get()); }
};
class Tls {
    std::shared_ptr<Wake> wake=std::make_shared<Wake>();
    std::atomic_bool stopped{false};
    std::mutex lock;
    std::deque<Bytes> tx,rx;
    static constexpr size_t limit=128;
    std::thread worker;
    template<class Op> void notify(Op const& op) {
        op.Completed([w=wake](auto const&,AsyncStatus) noexcept {w->signal();});
    }
    void run(unsigned port) {
        auto& trace=traceFor(port);
        trace.stage=2;
        StreamSocket socket;
        socket.Control().NoDelay(true);
        // Use Windows certificate and hostname validation with no overrides.
        trace.stage=3;
        auto connect=socket.ConnectAsync(HostName(L"turn.cloudflare.com"),to_hstring(port),SocketProtectionLevel::Tls12);
        notify(connect);
        auto deadline=Clock::now()+10s;
        while(connect.Status()==AsyncStatus::Started) {
            if(stopped || Clock::now()>=deadline) {connect.Cancel();socket.Close();return;}
            WaitForSingleObject(wake->event.get(),100);
        }
        connect.GetResults();
        trace.stage=4;
        if(socket.Information().ProtectionLevel()!=SocketProtectionLevel::Tls12) return;
        trace.stage=5;
        Frames frames;
        IAsyncOperationWithProgress<IBuffer,uint32_t> read{nullptr};
        IAsyncOperationWithProgress<uint32_t,uint32_t> write{nullptr};
        size_t writing=0;
        while(!stopped) {
            if(read && read.Status()!=AsyncStatus::Started) {
                auto buffer=read.GetResults();
                if(!buffer.Length()) break;
                frames.feed(buffer.data(),buffer.Length(),[&](Bytes message) {
                    trace.observe(message);
                    std::lock_guard guard(lock);
                    if(rx.size()>=limit) throw std::length_error("TURN receive queue");
                    rx.emplace_back(std::move(message));
                });
                read=nullptr;
            }
            if(!read) {
                read=socket.InputStream().ReadAsync(Buffer(16384),16384,InputStreamOptions::Partial);
                notify(read);
            }
            if(write && write.Status()!=AsyncStatus::Started) {
                if(write.GetResults()!=writing) break;
                write=nullptr;
            }
            if(write && Clock::now()>=deadline) break;
            if(!write) {
                Bytes batch;
                {
                    std::lock_guard guard(lock);
                    while(!tx.empty() && batch.size()+tx.front().size()<=65536) {
                        auto& b=tx.front();
                        if(b.size()>=20 && b[0]==0 && b[1]==3)++trace.requests;
                        batch.insert(batch.end(),b.begin(),b.end());
                        tx.pop_front();
                    }
                }
                if(!batch.empty()) {
                    writing=batch.size();
                    Buffer buffer(static_cast<uint32_t>(writing));
                    buffer.Length(buffer.Capacity());
                    std::copy(batch.begin(),batch.end(),buffer.data());
                    write=socket.OutputStream().WriteAsync(buffer);
                    notify(write);
                    deadline=Clock::now()+5s;
                }
            }
            WaitForSingleObject(wake->event.get(),write?100:INFINITE);
        }
        socket.Close();
    }
public:
    explicit Tls(unsigned port):worker([this,port]{
        auto& trace=traceFor(port);
        trace.stage=1;trace.requests=0;trace.reply=0;trace.error=0;
        try {
            init_apartment(apartment_type::multi_threaded);
            try {run(port);} catch(const hresult_error& e) {trace.error=static_cast<unsigned>(e.code().value);}
            catch(...) {trace.error=1;}
            uninit_apartment();
        } catch(const hresult_error& e) {trace.error=static_cast<unsigned>(e.code().value);}
        catch(...) {trace.error=1;}
        stopped=true;
    }) {}
    ~Tls(){stopped=true;wake->signal();worker.join();}
    int send(const char* data,size_t n) {
        auto p=reinterpret_cast<const uint8_t*>(data);
        if(!data || n>4096 || stopped) return -1;
        validate(p,n);
        Bytes msg(p,p+n);
        msg.resize(padded(n));
        std::lock_guard guard(lock);
        if(tx.size()>=limit || stopped) return -1;
        tx.emplace_back(std::move(msg));
        wake->signal();
        return static_cast<int>(n);
    }
    int receive(char* out,size_t capacity) {
        std::lock_guard guard(lock);
        if(rx.empty()) return stopped?-1:0;
        auto n=rx.front().size();
        if(n>capacity || !out) return -1;
        memcpy(out,rx.front().data(),n);
        rx.pop_front();
        return static_cast<int>(n);
    }
};
}
extern "C" void nova_tls_probe_status(unsigned port,unsigned* stage,unsigned* requests,unsigned* reply,unsigned* error) {
    auto& trace=traceFor(port);
    *stage=trace.stage;*requests=trace.requests;*reply=trace.reply;*error=trace.error;
}
extern "C" void* nova_tls_open(unsigned port) {
    if(port!=443 && port!=5349) return nullptr;
    try {return new Tls(port);} catch(...) {return nullptr;}
}
extern "C" void nova_tls_close(void* h) {delete static_cast<Tls*>(h);}
extern "C" int nova_tls_send(void* h,const char* p,size_t n) {
    try {return h?static_cast<Tls*>(h)->send(p,n):-1;} catch(...) {return -1;}
}
extern "C" int nova_tls_receive(void* h,char* p,size_t n) {
    try {return h?static_cast<Tls*>(h)->receive(p,n):-1;} catch(...) {return -1;}
}
