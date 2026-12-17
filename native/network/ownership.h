#pragma once
#include "shared.h"
#include <winternl.h>
#include <set>
namespace nova::net {
inline std::atomic<uint64_t> httpOpened=0,httpClosed=0,httpCloseFailures=0;
// Diagnostics only. ProcessHandleInformation is an NT diagnostic interface, not a
// supported product contract. It is queried only for this process and fails closed
// to an explicit unavailable record; observed handles are NEVER closed or modified.
class ResourceAudit {
    struct Entry {HANDLE value;ULONG_PTR handles,pointers;ULONG access,type,attributes,reserved;};
    struct Snapshot {ULONG_PTR count,reserved;Entry entries[1];};
    using QueryProcess=LONG(NTAPI*)(HANDLE,ULONG,PVOID,ULONG,PULONG);
    using QueryObject=LONG(NTAPI*)(HANDLE,ULONG,PVOID,ULONG,PULONG);
    bool enabled_;std::ofstream file_,details_;
    std::map<uintptr_t,std::string> previous_;
    static std::string field(std::string s){size_t at=0;while((at=s.find('"',at))!=std::string::npos){s.insert(at,1,'"');at+=2;}return '"'+s+'"';}
    static bool validString(const UNICODE_STRING& s,const BYTE* buffer,size_t size){
        auto start=reinterpret_cast<uintptr_t>(buffer),value=reinterpret_cast<uintptr_t>(s.Buffer);
        return s.Buffer && !(s.Length%sizeof(wchar_t)) && value>=start && value-start<=size && s.Length<=size-(value-start);
    }
public:
    std::vector<HANDLE> events()const {std::vector<HANDLE> result;for(auto& [value,type]:previous_)if(type=="Event")result.push_back(reinterpret_cast<HANDLE>(value));return result;}
    ResourceAudit(bool enabled,std::filesystem::path path):enabled_(enabled){if(!enabled_)return;
        path.replace_extension(L"ownership.csv");file_.open(path);path.replace_extension(L"handle-events.csv");details_.open(path);
        if(!file_ || !details_)throw std::runtime_error("Ownership diagnostics open failed");
        file_<<"qpc_us,stage,process_handles,private_bytes,working_set_bytes,gdi,user,http_opened,http_closed,http_close_failures,type,count\n";
        details_<<"qpc_us,stage,handle,event,type,name\n";
    }
    void sample(const char* stage) {
        if(!enabled_ || file_.tellp()>4*1024*1024 || details_.tellp()>16*1024*1024)return;
        DWORD total=0;PROCESS_MEMORY_COUNTERS_EX memory{};memory.cb=sizeof(memory);
        check(GetProcessHandleCount(GetCurrentProcess(),&total)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Audit handle count");
        check(GetProcessMemoryInfo(GetCurrentProcess(),reinterpret_cast<PROCESS_MEMORY_COUNTERS*>(&memory),sizeof(memory))?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Audit memory");
        auto now=microseconds();std::map<std::string,unsigned> types;std::map<uintptr_t,std::string> current;
        auto nt=GetModuleHandleW(L"ntdll.dll");auto query=reinterpret_cast<QueryProcess>(GetProcAddress(nt,"NtQueryInformationProcess"));auto object=reinterpret_cast<QueryObject>(GetProcAddress(nt,"NtQueryObject"));
        ULONG needed=0;std::vector<BYTE> buffer(65536);LONG status=-1;
        if(query && object){for(int i=0;i<8;++i){status=query(GetCurrentProcess(),51,buffer.data(),static_cast<ULONG>(buffer.size()),&needed);if(status>=0)break;if(needed>16*1024*1024)break;buffer.resize(std::max<size_t>(needed,buffer.size()*2));}}
        if(status>=0 && buffer.size()>=offsetof(Snapshot,entries)) {
            auto table=reinterpret_cast<const Snapshot*>(buffer.data());auto available=(buffer.size()-offsetof(Snapshot,entries))/sizeof(Entry);
            if(table->count>available)throw std::runtime_error("Invalid diagnostic handle snapshot");
            for(size_t i=0;i<table->count;++i){auto handle=table->entries[i].value;BYTE info[4096]{};ULONG length=0;
                if(object(handle,2,info,sizeof(info),&length)<0){++types["<type query unavailable>"];continue;}
                auto name=reinterpret_cast<const UNICODE_STRING*>(info);
                if(!validString(*name,info,sizeof(info))){++types["<invalid NT diagnostic string>"];continue;}
                std::wstring wideName(name->Buffer,name->Length/sizeof(wchar_t));auto type=utf8(wideName.c_str());++types[type];
                auto value=reinterpret_cast<uintptr_t>(handle);current[value]=type;
                if(!previous_.count(value) || previous_.at(value)!=type){
                    std::string label;
                    // Query names only for non-file synchronization/registry objects; never
                    // issue potentially blocking object-name queries against pipes/files.
                    if(type=="Event" || type=="Mutant" || type=="Key" || type=="Semaphore") {
                        BYTE text[8192]{};if(object(handle,1,text,sizeof(text),&length)>=0){auto n=reinterpret_cast<const UNICODE_STRING*>(text);if(validString(*n,text,sizeof(text))){std::wstring w(n->Buffer,n->Length/sizeof(wchar_t));label=utf8(w.c_str());}}
                    }
                    details_<<now<<','<<stage<<','<<value<<",observed,"<<field(type)<<','<<field(label)<<'\n';
                }
            }
            for(auto& [value,type]:previous_)if(!current.count(value))details_<<now<<','<<stage<<','<<value<<",no_longer_observed,"<<field(type)<<",\n";
            previous_=std::move(current);
        } else {types["<NT snapshot unavailable>"]=1;std::cout<<"HANDLE_TYPES_UNAVAILABLE ntstatus=0x"<<std::hex<<status<<std::dec<<'\n';}
        for(auto& [type,count]:types)file_<<now<<','<<stage<<','<<total<<','<<memory.PrivateUsage<<','<<memory.WorkingSetSize<<','<<GetGuiResources(GetCurrentProcess(),GR_GDIOBJECTS)<<','<<GetGuiResources(GetCurrentProcess(),GR_USEROBJECTS)<<','<<httpOpened<<','<<httpClosed<<','<<httpCloseFailures<<','<<field(type)<<','<<count<<'\n';
        file_.flush();details_.flush();if(!file_ || !details_)throw std::runtime_error("Ownership diagnostics write failed");
    }
};
}
