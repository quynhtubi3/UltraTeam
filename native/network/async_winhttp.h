#pragma once
#include "shared.h"
#include <winhttp.h>
#include <array>
#include <memory>
namespace nova::net {
inline std::atomic<unsigned> asyncHttpContexts=0;
// Callback-owned buffers survive cancellation until HANDLE_CLOSING. No callback
// holds a Signaling*, media object, UI pointer or borrowed stack buffer.
struct AsyncHttpState {
    enum class Operation {Handshake,Read,Write};
    std::mutex mutex;std::condition_variable changed;
    bool websocket=false,cancelled=false,handshakeDone=false,readDone=false,writeDone=false;
    DWORD fatal=0,expected=0,readBytes=0;WINHTTP_WEB_SOCKET_BUFFER_TYPE readType=WINHTTP_WEB_SOCKET_BINARY_MESSAGE_BUFFER_TYPE;
    std::array<BYTE,4096> receive{};std::string send;
    ~AsyncHttpState(){SecureZeroMemory(receive.data(),receive.size());if(!send.empty())SecureZeroMemory(send.data(),send.size());}
    void cancel(){std::lock_guard lock(mutex);cancelled=true;changed.notify_all();}
    void beginHandshake(DWORD status){std::lock_guard lock(mutex);expected=status;handshakeDone=false;}
    void beginRead(){std::lock_guard lock(mutex);readDone=false;readBytes=0;}
    void beginWrite(std::string text){std::lock_guard lock(mutex);writeDone=false;if(!send.empty())SecureZeroMemory(send.data(),send.size());send=std::move(text);}
    void fail(DWORD error){std::lock_guard lock(mutex);if(!fatal)fatal=error;changed.notify_all();}
    DWORD wait(Operation operation,unsigned timeoutMs=0){
        std::unique_lock lock(mutex);auto complete=[&]{return cancelled || fatal || (operation==Operation::Handshake?handshakeDone:operation==Operation::Read?readDone:writeDone);};
        if(timeoutMs){if(!changed.wait_for(lock,std::chrono::milliseconds(timeoutMs),complete))return ERROR_WINHTTP_TIMEOUT;}
        else changed.wait(lock,complete);
        return cancelled?ERROR_WINHTTP_OPERATION_CANCELLED:fatal;
    }
};
struct AsyncHttpContext {
    std::shared_ptr<AsyncHttpState> state;
    explicit AsyncHttpContext(std::shared_ptr<AsyncHttpState> value):state(std::move(value)){
        if(asyncHttpContexts.fetch_add(1)>=64){--asyncHttpContexts;throw std::runtime_error("Pending WinHTTP callback context limit");}
    }
    ~AsyncHttpContext(){--asyncHttpContexts;}
};
inline void CALLBACK asyncHttpStatus(HINTERNET,DWORD_PTR context,DWORD status,void* information,DWORD length) noexcept {
    if(!context)return;auto* owner=reinterpret_cast<AsyncHttpContext*>(context);auto state=owner->state;
    // HANDLE_CLOSING is the documented final notification for this handle.
    if(status==WINHTTP_CALLBACK_STATUS_HANDLE_CLOSING){try{state->cancel();}catch(...){}delete owner;return;}
    try{
        std::lock_guard lock(state->mutex);
        if(status==WINHTTP_CALLBACK_STATUS_REQUEST_ERROR){
            state->fatal=information && length>=sizeof(WINHTTP_ASYNC_RESULT)?static_cast<WINHTTP_ASYNC_RESULT*>(information)->dwError:ERROR_WINHTTP_CONNECTION_ERROR;
        }else if(!state->websocket && status==state->expected)state->handshakeDone=true;
        else if(state->websocket && status==WINHTTP_CALLBACK_STATUS_READ_COMPLETE){
            if(!information || length<sizeof(WINHTTP_WEB_SOCKET_STATUS))state->fatal=ERROR_WINHTTP_INVALID_SERVER_RESPONSE;
            else{auto* read=static_cast<WINHTTP_WEB_SOCKET_STATUS*>(information);state->readBytes=read->dwBytesTransferred;state->readType=read->eBufferType;state->readDone=true;}
        }else if(state->websocket && status==WINHTTP_CALLBACK_STATUS_WRITE_COMPLETE)state->writeDone=true;
        state->changed.notify_all();
    }catch(...){} // Never unwind through a WinHTTP callback.
}
inline DWORD_PTR attachAsyncHttp(HINTERNET handle,const std::shared_ptr<AsyncHttpState>& state){
    auto owner=std::make_unique<AsyncHttpContext>(state);
    if(WinHttpSetStatusCallback(handle,asyncHttpStatus,WINHTTP_CALLBACK_FLAG_ALL_COMPLETIONS|WINHTTP_CALLBACK_FLAG_HANDLES,0)==WINHTTP_INVALID_STATUS_CALLBACK)
        throw Error(HRESULT_FROM_WIN32(GetLastError()),"WinHTTP completion callback");
    auto context=reinterpret_cast<DWORD_PTR>(owner.get());
    if(!WinHttpSetOption(handle,WINHTTP_OPTION_CONTEXT_VALUE,&context,sizeof(context)))throw Error(HRESULT_FROM_WIN32(GetLastError()),"WinHTTP callback context");
    owner.release();return context;
}
}
