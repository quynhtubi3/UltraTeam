#include "network/async_winhttp.h"
#include <iostream>
using namespace nova::net;
namespace {void require(bool value){if(!value)throw std::runtime_error("Async signaling lifetime contract failed");}}
int main(){try{
    {
        auto state=std::make_shared<AsyncHttpState>();state->websocket=true;
        auto* context=new AsyncHttpContext(state);std::weak_ptr<AsyncHttpState> weak=state;
        state->beginRead();DWORD result=0;std::atomic_bool waiting=false;
        std::thread reader([held=state,&result,&waiting]{waiting=true;result=held->wait(AsyncHttpState::Operation::Read);});
        while(!waiting)std::this_thread::yield();state->cancel();reader.join();require(result==ERROR_WINHTTP_OPERATION_CANCELLED);
        state.reset();require(!weak.expired()); // Cancelled IO buffer survives its caller.
        asyncHttpStatus(nullptr,reinterpret_cast<DWORD_PTR>(context),WINHTTP_CALLBACK_STATUS_HANDLE_CLOSING,nullptr,0);
        require(weak.expired());require(asyncHttpContexts.load()==0);
    }
    {
        auto state=std::make_shared<AsyncHttpState>();state->websocket=true;auto* context=new AsyncHttpContext(state);
        state->beginRead();WINHTTP_WEB_SOCKET_STATUS data{3,WINHTTP_WEB_SOCKET_UTF8_FRAGMENT_BUFFER_TYPE};
        asyncHttpStatus(nullptr,reinterpret_cast<DWORD_PTR>(context),WINHTTP_CALLBACK_STATUS_READ_COMPLETE,&data,sizeof(data));
        require(state->wait(AsyncHttpState::Operation::Read,20)==NO_ERROR);require(state->readBytes==3 && state->readType==WINHTTP_WEB_SOCKET_UTF8_FRAGMENT_BUFFER_TYPE);
        state->beginRead();asyncHttpStatus(nullptr,reinterpret_cast<DWORD_PTR>(context),WINHTTP_CALLBACK_STATUS_READ_COMPLETE,nullptr,0);
        require(state->wait(AsyncHttpState::Operation::Read,20)==ERROR_WINHTTP_INVALID_SERVER_RESPONSE);
        asyncHttpStatus(nullptr,reinterpret_cast<DWORD_PTR>(context),WINHTTP_CALLBACK_STATUS_HANDLE_CLOSING,nullptr,0);
    }
    {
        auto state=std::make_shared<AsyncHttpState>();auto* context=new AsyncHttpContext(state);
        state->beginWrite("bounded fixture payload");require(state->wait(AsyncHttpState::Operation::Write,5)==ERROR_WINHTTP_TIMEOUT);
        std::weak_ptr<AsyncHttpState> weak=state;state.reset();require(!weak.expired());
        asyncHttpStatus(nullptr,reinterpret_cast<DWORD_PTR>(context),WINHTTP_CALLBACK_STATUS_HANDLE_CLOSING,nullptr,0);require(weak.expired());
    }
    {
        auto state=std::make_shared<AsyncHttpState>();std::vector<std::unique_ptr<AsyncHttpContext>> contexts;
        for(int i=0;i<64;++i)contexts.push_back(std::make_unique<AsyncHttpContext>(state));
        bool rejected=false;try{auto extra=std::make_unique<AsyncHttpContext>(state);}catch(const std::runtime_error&){rejected=true;}
        require(rejected && asyncHttpContexts.load()==64);contexts.clear();require(asyncHttpContexts.load()==0);
    }
    std::cout<<"ASYNC_SIGNALING_CONTRACTS_PASS cancellation wake, callback-owned buffers, timeout lifetime, malformed completion, context bound; no network/media/input\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
