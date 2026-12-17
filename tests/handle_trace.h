#pragma once
#include <dbghelp.h>
// Optional, self-process NT handle tracing for diagnostic isolation only. ABI
// reference: winsiderss/phnt ntpsapi.h ProcessHandleTracing (32). This is not a
// supported Windows product API. Failure is reported, never hidden or bypassed.
class HandleTrace {
    struct Entry {HANDLE handle;HANDLE process,thread;ULONG type;void* stack[16];};
    struct Query {HANDLE handle;ULONG count;Entry entries[1];};
    using Set=LONG(NTAPI*)(HANDLE,ULONG,PVOID,ULONG);
    using Get=LONG(NTAPI*)(HANDLE,ULONG,PVOID,ULONG,PULONG);
    Get get_=nullptr;bool enabled_=false,symbols_=false;std::ofstream file_;
public:
    explicit HandleTrace(std::filesystem::path path,bool enabled){
        if(!enabled)return;
        path.replace_extension(L"handle-stacks.csv");file_.open(path);if(!file_)throw std::runtime_error("Handle trace output failed");
        file_<<"handle,operation,thread,depth,address,module_offset,symbol\n";
        auto nt=GetModuleHandleW(L"ntdll.dll");auto set=reinterpret_cast<Set>(GetProcAddress(nt,"NtSetInformationProcess"));get_=reinterpret_cast<Get>(GetProcAddress(nt,"NtQueryInformationProcess"));
        ULONG flags=0;LONG result=set?set(GetCurrentProcess(),32,&flags,sizeof(flags)):-1;enabled_=result>=0 && get_;
        std::cout<<"HANDLE_TRACE enabled="<<enabled_<<" ntstatus=0x"<<std::hex<<result<<std::dec<<'\n';
        SymSetOptions(SYMOPT_UNDNAME|SYMOPT_DEFERRED_LOADS|SYMOPT_NO_PROMPTS|SYMOPT_FAIL_CRITICAL_ERRORS);
        // Local exports/PDBs only; no automatic remote symbol downloads.
        symbols_=SymInitialize(GetCurrentProcess(),"",TRUE)!=FALSE;
    }
    ~HandleTrace(){if(symbols_)SymCleanup(GetCurrentProcess());if(enabled_){auto set=reinterpret_cast<Set>(GetProcAddress(GetModuleHandleW(L"ntdll.dll"),"NtSetInformationProcess"));if(set)set(GetCurrentProcess(),32,nullptr,0);}}
    void dump(const std::vector<HANDLE>& handles){if(!enabled_)return;std::vector<BYTE> buffer(1024*1024);
        for(auto handle:handles){auto q=reinterpret_cast<Query*>(buffer.data());q->handle=handle;ULONG size=0;LONG result=get_(GetCurrentProcess(),32,q,static_cast<ULONG>(buffer.size()),&size);
            if(result<0){file_<<reinterpret_cast<uintptr_t>(handle)<<",unavailable,0,0,0,0,\n";continue;}
            if(q->count>(buffer.size()-offsetof(Query,entries))/sizeof(Entry))throw std::runtime_error("Invalid NT diagnostic trace count");
            for(unsigned i=0;i<q->count;++i){auto& entry=q->entries[i];if(entry.type!=1)continue;
                for(unsigned j=0;j<16 && entry.stack[j];++j){auto address=reinterpret_cast<uintptr_t>(entry.stack[j]);HMODULE module=nullptr;char name[MAX_PATH]{};
                    GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCSTR>(address),&module);if(module)GetModuleFileNameA(module,name,MAX_PATH);
                    alignas(SYMBOL_INFO) BYTE storage[sizeof(SYMBOL_INFO)+MAX_SYM_NAME]{};auto symbol=reinterpret_cast<SYMBOL_INFO*>(storage);symbol->SizeOfStruct=sizeof(SYMBOL_INFO);symbol->MaxNameLen=MAX_SYM_NAME;DWORD64 displacement=0;
                    bool found=symbols_ && SymFromAddr(GetCurrentProcess(),address,&displacement,symbol);
                    file_<<reinterpret_cast<uintptr_t>(handle)<<",open,"<<reinterpret_cast<uintptr_t>(entry.thread)<<','<<j<<",0x"<<std::hex<<address<<",\""<<name<<"+0x"<<(address-reinterpret_cast<uintptr_t>(module))<<"\",\""<<(found?symbol->Name:"")<<"+0x"<<displacement<<"\"\n"<<std::dec;
                }
            }
        }
    }
};
