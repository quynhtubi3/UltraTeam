#include "network/pipe_io.h"
#include <thread>
#include <string>
#include <iostream>
#include <cstring>
struct Handle {HANDLE value=INVALID_HANDLE_VALUE;~Handle(){if(value && value!=INVALID_HANDLE_VALUE)CloseHandle(value);}};
void check(bool value){if(!value)throw std::runtime_error("Pipe completion contract failed");}
int main(){try{
    const auto name=L"\\\\.\\pipe\\3TView-PipeIoFixture-"+std::to_wstring(GetCurrentProcessId())+L"-"+std::to_wstring(GetTickCount64());
    Handle server{CreateNamedPipeW(name.c_str(),PIPE_ACCESS_DUPLEX,PIPE_TYPE_BYTE|PIPE_READMODE_BYTE|PIPE_WAIT,1,1024,1024,0,nullptr)},client;
    check(server.value!=INVALID_HANDLE_VALUE);
    std::thread opening([&]{client.value=CreateFileW(name.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,FILE_FLAG_OVERLAPPED,nullptr);});
    BOOL connected=ConnectNamedPipe(server.value,nullptr);DWORD connectError=GetLastError();opening.join();check(connected || connectError==ERROR_PIPE_CONNECTED);check(client.value!=INVALID_HANDLE_VALUE);
    Handle event{CreateEventW(nullptr,TRUE,FALSE,nullptr)};check(event.value!=nullptr);
    OVERLAPPED operation{};operation.hEvent=event.value;char bytes[4]{};DWORD count=0;
    auto begin=[&]{ResetEvent(event.value);operation={};operation.hEvent=event.value;std::memset(bytes,0,sizeof(bytes));BOOL read=ReadFile(client.value,bytes,4,&count,&operation);check(!read && GetLastError()==ERROR_IO_PENDING);};
    begin();check(WriteFile(server.value,"HEAD",4,&count,nullptr));check(WaitForSingleObject(event.value,1000)==WAIT_OBJECT_0);
    // Real completed read, caller observed timeout at the cancellation boundary.
    auto raced=nova::net::completePipeIo(client.value,operation,WAIT_TIMEOUT,false,true);check(!raced.idle && raced.bytes==4 && std::memcmp(bytes,"HEAD",4)==0);
    begin();check(WriteFile(server.value,"NEXT",4,&count,nullptr));check(WaitForSingleObject(event.value,1000)==WAIT_OBJECT_0);
    auto next=nova::net::completePipeIo(client.value,operation,WAIT_OBJECT_0,false,true);check(!next.idle && next.bytes==4 && std::memcmp(bytes,"NEXT",4)==0);
    begin();auto idle=nova::net::completePipeIo(client.value,operation,WAIT_TIMEOUT,false,true);check(idle.idle && idle.bytes==0);
    begin();bool rejected=false;try{nova::net::completePipeIo(client.value,operation,WAIT_TIMEOUT,false,false);}catch(const std::runtime_error&){rejected=true;}check(rejected);
    ResetEvent(event.value);operation={};operation.hEvent=event.value;
    BOOL wrote=WriteFile(client.value,"SEND",4,&count,&operation);check(wrote || GetLastError()==ERROR_IO_PENDING);
    check(WaitForSingleObject(event.value,1000)==WAIT_OBJECT_0);
    auto sent=nova::net::completePipeIo(client.value,operation,WAIT_TIMEOUT,true,false);check(!sent.idle && sent.bytes==4);
    char received[4]{};check(ReadFile(server.value,received,4,&count,nullptr) && count==4 && std::memcmp(received,"SEND",4)==0);
    std::cout<<"PIPE_IO_PASS completed read/write cancellation races, next frame, idle boundary and partial-frame failure; no capture/input\n";return 0;
}catch(const std::exception& error){std::cerr<<error.what()<<'\n';return 2;}}
