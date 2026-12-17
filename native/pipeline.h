#pragma once
#include "capture.h"
#include "codec.h"
namespace nova {
void runPipeline(HWND window,const Options& options,std::atomic_bool& stop,RunBudget& budget);
void probe(const Options& options);
}
