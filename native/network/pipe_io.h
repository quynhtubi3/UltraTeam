#pragma once
#include <windows.h>
#include <stdexcept>
namespace nova::net {
struct PipeIoCompletion {DWORD bytes;bool idle;};
struct PipeIoError:std::runtime_error {DWORD code;explicit PipeIoError(DWORD error):std::runtime_error("IPC operation failed"),code(error){}};
// A timeout racing with completed I/O may still have consumed the frame header.
// Drain cancellation before releasing OVERLAPPED storage, and retain all data
// from successful completion. Only a zero-byte aborted boundary read is idle.
inline PipeIoCompletion completePipeIo(HANDLE pipe,OVERLAPPED& operation,DWORD waitResult,bool writing,bool boundary){
    if(waitResult!=WAIT_OBJECT_0)CancelIoEx(pipe,&operation);
    DWORD bytes=0;BOOL completed=GetOverlappedResult(pipe,&operation,&bytes,TRUE);
    DWORD error=completed?ERROR_SUCCESS:GetLastError();
    if(completed && bytes)return {bytes,false};
    if(!writing && boundary && waitResult==WAIT_TIMEOUT && !completed && error==ERROR_OPERATION_ABORTED && !bytes)return {0,true};
    throw PipeIoError(waitResult==WAIT_TIMEOUT && error==ERROR_OPERATION_ABORTED?ERROR_TIMEOUT:error);
}
}
