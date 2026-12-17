#include "pipeline.h"
#include "gpu_timer.h"
#include "compositor.h"
#include "options.h"
#include "readback.h"
#include "telemetry.h"
namespace nova {
void probe(const Options& requested) {
    ComRuntime runtime; Codec::inventory(); Graphics g; g.initialize(requested.output);
    Capture c(g); c.initialize(requested.output); const Options o=resolveOptions(requested,c.width,c.height);
    DesktopCompositor compositor(g);
    // Creating the actual resources and executing the blit is a stronger test than advertised format support.
    auto nv12=g.texture(o.width,o.height,DXGI_FORMAT_NV12);
    const auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(5);
    while(std::chrono::steady_clock::now()<deadline) {
        FrameTiming t; auto frame=c.acquire(t); if(!frame) continue;
        auto desktop=compositor.process(frame->Get(),c.rotation,c.pointerPosition,c.cursor(),c.cursorRevision);
        g.blit(desktop.Get(),0,nv12.Get(),c.width,c.height); c.release();
        std::cout << "PROBE real desktop -> GPU NV12 submission succeeded (not a codec/render pass)\n"; return;
    }
    throw std::runtime_error("No desktop update during 5-second capture probe");
}
void runPipeline(HWND window,const Options& requested,std::atomic_bool& stop,RunBudget& budget) {
    ComRuntime runtime;
    Graphics g; g.initialize(requested.output);
    Capture capture(g); capture.initialize(requested.output);
    const Options o=resolveOptions(requested,capture.width,capture.height);
    std::cout << "profile=" << utf8(o.profile.c_str()) << " encode_size=" << o.width << 'x' << o.height
        << " target_fps=" << o.fps << " target_bitrate=" << o.bitrate << " max_inflight_frames=1\n";
    if(!o.result.parent_path().empty()) std::filesystem::create_directories(o.result.parent_path());
    std::ofstream csv(o.result,std::ios::trunc);
    if(!csv) throw std::runtime_error("Cannot open benchmark output");
    csv << "pts_100ns,desktop_qpc,acquired_qpc,present_return_qpc,acquire_wait_ms,gpu_convert_submit_ms,prepare_input_ms,encode_output_ms,decode_output_ms,render_present_ms,desktop_to_present_return_ms,dirty_rects,moved_rects,h264_bytes,dxgi_coalesced_updates,pointer_only,readback_submit_ms,map_wait_ms,buffer_allocation_ms,nv12_copy_ms,readback_full,readback_rects,readback_bytes\n";
    Codec::inventory();
    g.createSwap(window,o.width,o.height);
    auto gpuFile=o.result; gpuFile.replace_extension(L"gpu.csv");
    GpuTimer gpu(g.device.Get(),g.context.Get(),gpuFile);
    DesktopCompositor compositor(g);
    ReadbackPlanner planner;
    Codec encoder; encoder.encoder(g,o);
    auto h264Type=encoder.outputType(); Codec decoder; decoder.decoder(g,o,h264Type.Get());
    // Software encoders own CPU bytes, not this conversion surface. Reuse one safe NV12 target on that path.
    ComPtr<ID3D11Texture2D> reusableNv12;
    if(!encoder.gpuInput) reusableNv12=g.texture(o.width,o.height,DXGI_FORMAT_NV12);
    ResourceTelemetry telemetry(o.result);
    const int64_t started=ticks(); const auto until=budget.start(o.seconds);
    const auto interval=std::chrono::nanoseconds(1000000000/o.fps);
    auto next=std::chrono::steady_clock::now();
    uint64_t frames=0,bytes=0,timeouts=0,dxgiDecoded=0,skippedPeriods=0,coalescedUpdates=0,decodedFrames=0,notPresented=0,pointerOnlyAcquired=0;
    std::vector<double> latencies,encodes,decodes; latencies.reserve(o.fps*o.seconds);
    PROCESS_MEMORY_COUNTERS_EX memory{}; memory.cb=sizeof(memory);
    FILETIME creation{},exit{},kernelStart{},userStart{},kernelEnd{},userEnd{};
    check(GetProcessTimes(GetCurrentProcess(),&creation,&exit,&kernelStart,&userStart)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Initial process times");
    try { while(!stop && std::chrono::steady_clock::now()<until) {
        // Pacing occurs before capture. Slow codecs skip capture slots rather than enqueue old frames.
        // Keep cancellation responsive even with --fps 1.
        while(!stop && std::chrono::steady_clock::now()<next)
            std::this_thread::sleep_until(std::min(next,std::chrono::steady_clock::now()+std::chrono::milliseconds(10)));
        if(stop) break;
        if(std::chrono::steady_clock::now()>=until) break;
        if(decodedFrames && telemetry.sample(frames,bytes)) diagnosticTitle.publish(window,telemetry.title(o,frames));
        next+=interval;
        auto now=std::chrono::steady_clock::now();
        // A late frame must not also idle a whole extra slot: start the next frame
        // immediately when within one interval, and skip slots only beyond that.
        if(next<now) { const auto late=now-next; skippedPeriods+=(late>=interval?static_cast<uint64_t>(late/interval):0); next=(late<interval)?now:now+interval; }
        FrameTiming t; auto frame=capture.acquire(t);
        if(!frame) { ++timeouts; continue; }
        if(t.pointerOnly) ++pointerOnlyAcquired;
        // A new surface is owned by each input sample. An asynchronous MFT may retain that sample
        // even after producing output; never overwrite a surface whose lifetime it still controls.
        // A tracked-sample pool is a future measured optimization; no application frame backlog exists here.
        auto nv12=reusableNv12;
        if(!nv12) nv12=g.texture(o.width,o.height,DXGI_FORMAT_NV12);
        t.pts=static_cast<LONGLONG>(static_cast<double>(t.acquired-started)*10000000.0/static_cast<double>(frequency()));
        gpu.begin(t.pts);
        auto desktop=compositor.process(frame->Get(),capture.rotation,capture.pointerPosition,capture.cursor(),capture.cursorRevision);
        auto plan=planner.plan(t,capture.rotation,capture.width,capture.height,o.width,o.height,true,
            capture.pointerPosition,capture.cursor(),capture.cursorRevision);
        g.blit(desktop.Get(),0,nv12.Get(),capture.width,capture.height);
        gpu.end();
        // Capture surface may be released after the copy/blit was queued on the same immediate context.
        capture.release(); t.converted=ticks();
        SampleTiming inputTiming;
        auto input=g.sample(nv12.Get(),t.pts,10000000/o.fps,encoder.gpuInput,&inputTiming,
            encoder.gpuInput||o.fullReadback||plan.full?nullptr:&plan.rects); t.submitted=ticks();
        encoder.send(input.Get(),stop);
        auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(3);
        ComPtr<IMFSample> compressed;
        while(!(compressed=encoder.receive())) {
            cancellationPoint(stop);
            if(std::chrono::steady_clock::now()>deadline)
                throw std::runtime_error("Encoder produced no output with one frame in flight; latency configuration incompatible");
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        t.encoded=ticks(); check(compressed->GetTotalLength(&t.bytes),"Encoded size");
        LONGLONG encodedPts=0; check(compressed->GetSampleTime(&encodedPts),"Encoded timestamp");
        if(encodedPts!=t.pts) throw std::runtime_error("Encoder reordered timestamps; benchmark correlation rejected");
        decoder.send(compressed.Get(),stop); deadline=std::chrono::steady_clock::now()+std::chrono::seconds(3);
        ComPtr<IMFSample> decoded;
        while(!(decoded=decoder.receive())) {
            cancellationPoint(stop);
            if(std::chrono::steady_clock::now()>deadline)
                throw std::runtime_error("Decoder produced no output with one frame in flight");
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        t.decoded=ticks();
        LONGLONG decodedPts=0; check(decoded->GetSampleTime(&decodedPts),"Decoded timestamp");
        if(decodedPts!=t.pts) throw std::runtime_error("Decoder timestamp correlation mismatch");
        ComPtr<IMFMediaBuffer> b; check(decoded->GetBufferByIndex(0,&b),"Decode path probe");
        ComPtr<IMFDXGIBuffer> db; if(SUCCEEDED(b.As(&db))) {
            if(o.softwareDecoder) throw std::runtime_error("CPU decoder test returned an unexpected DXGI surface");
            ++dxgiDecoded;
        } else {
            if(!o.allowSoftware) throw std::runtime_error("Decoder returned CPU output; --allow-software required");
            if(frames==0) std::cout << "CPU DECODE OUTPUT ACTIVE: uploading NV12 to GPU\n";
        }
        auto decodedType=decoder.outputType(); UINT codedWidth=0,codedHeight=0;
        check(MFGetAttributeSize(decodedType.Get(),MF_MT_FRAME_SIZE,&codedWidth,&codedHeight),"Decoded output dimensions");
        auto snapshot=o.result; snapshot.replace_extension(L"decoded.bmp");
        LONG cpuStride=static_cast<LONG>(MFGetAttributeUINT32(decodedType.Get(),MF_MT_DEFAULT_STRIDE,codedWidth));
        const bool presented=g.render(decoded.Get(),o.width,o.height,codedWidth,codedHeight,cpuStride,
            o.verifyContent && decodedFrames==0 ? nv12.Get():nullptr,snapshot); t.presented=ticks();
        ++decodedFrames; bytes+=t.bytes; coalescedUpdates+=t.coalesced;
        gpu.poll();
        if(!presented) { ++notPresented; continue; }
        double latency=ms(t.presented-t.desktop),encode=ms(t.encoded-t.submitted),decode=ms(t.decoded-t.encoded);
        latencies.push_back(latency); encodes.push_back(encode); decodes.push_back(decode);
        telemetry.observe(latency);
        csv << std::fixed << std::setprecision(4) << t.pts << ',' << t.desktop << ',' << t.acquired << ',' << t.presented << ','
            << t.acquireMs << ',' << ms(t.converted-t.acquired) << ',' << ms(t.submitted-t.converted) << ',' << encode << ',' << decode << ','
            << ms(t.presented-t.decoded) << ',' << latency << ',' << t.dirty << ',' << t.moved << ',' << t.bytes << ',' << t.coalesced << ',' << t.pointerOnly << ','
            << inputTiming.readbackSubmitMs << ',' << inputTiming.mapWaitMs << ',' << inputTiming.bufferAllocationMs << ',' << inputTiming.nv12CopyMs << ','
            << inputTiming.readbackFull << ',' << inputTiming.readbackRects << ',' << inputTiming.readbackBytes << '\n';
        ++frames;
        if(telemetry.sample(frames,bytes)) diagnosticTitle.publish(window,telemetry.title(o,frames));
    }
    } catch(const Cancelled&) { std::cout << "Cancelled in-flight frame; retaining completed-frame telemetry\n"; }
    const double elapsed=ms(ticks()-started)/1000;
    check(GetProcessTimes(GetCurrentProcess(),&creation,&exit,&kernelEnd,&userEnd)?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Final process times");
    check(GetProcessMemoryInfo(GetCurrentProcess(),reinterpret_cast<PROCESS_MEMORY_COUNTERS*>(&memory),sizeof(memory))?S_OK:HRESULT_FROM_WIN32(GetLastError()),"Process memory counters");
    auto ft=[](FILETIME t){return (static_cast<uint64_t>(t.dwHighDateTime)<<32)|t.dwLowDateTime;};
    double cpu=100.0*static_cast<double>(ft(kernelEnd)+ft(userEnd)-ft(kernelStart)-ft(userStart))/10000000.0/elapsed/GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
    csv.flush();
    if(!csv) throw std::runtime_error("Benchmark CSV write/flush failed");
    gpu.finish();
    telemetry.finish(frames,bytes);
    std::cout << std::fixed << std::setprecision(3)
        << "RESULT frames=" << frames << " elapsed_s=" << elapsed << " actual_fps=" << frames/elapsed << " bitrate_bps=" << bytes*8/elapsed
        << " hardware_encoder=" << encoder.hardwareEncoder << " dxgi_decode_frames=" << dxgiDecoded << " decoded_frames=" << decodedFrames << " not_presented=" << notPresented << " capture_no_update=" << timeouts
        << " skipped_capture_slots=" << skippedPeriods << " dxgi_coalesced_updates=" << coalescedUpdates << '\n'
        << "compositor_passes=" << compositor.passes << " separate_cursor_frames=" << compositor.cursorFrames << " pointer_only_acquired=" << pointerOnlyAcquired << " nv12_reuse=" << static_cast<bool>(reusableNv12) << '\n'
        << "readback_partial_frames=" << g.partialReadbacks << " readback_full_frames=" << g.fullReadbacks
        << " partial_readback_disabled=" << !g.partialReadbackEnabled() << '\n'
        << "source_event_to_Present_return_ms p50=" << percentile(latencies,0.50) << " p95=" << percentile(latencies,0.95) << '\n'
        << "encode_output_ms p50=" << percentile(encodes,0.50) << " p95=" << percentile(encodes,0.95) << '\n'
        << "decode_output_ms p50=" << percentile(decodes,0.50) << " p95=" << percentile(decodes,0.95) << '\n'
        << "process_cpu_machine_percent=" << cpu << " private_bytes=" << memory.PrivateUsage << " working_set=" << memory.WorkingSetSize << '\n'
        << "gpu_timestamp_interval_ms p50=" << percentile(gpu.conversionMs,0.50) << " p95=" << percentile(gpu.conversionMs,0.95)
        << " samples=" << gpu.conversionMs.size() << " ring_full=" << gpu.missed << " disjoint=" << gpu.disjoint << '\n'
        << "resource_samples=" << telemetry.samples << " valid_gpu_utilization_samples=" << telemetry.validGpuSamples << '\n'
        << "UNMEASURED: scanout/photon delay, transport metrics (local only). GPU utilization requires valid process-engine counters; missing samples stay empty.\n";
    std::cout << "GPU timestamps bracket VideoProcessorBlt commands; video-engine completion coverage is unverified on legacy drivers.\n";
    if(!frames) { cancellationPoint(stop); throw std::runtime_error("Zero decoded/presented frames; Phase 1 gate FAILED"); }
    if(stop) std::cout << "LOCAL RUN CANCELLED; completed samples retained; no phase gate pass\n";
    else std::cout << "LOCAL CODEC/PRESENT RUN COMPLETE; visible-content/hardware/lifecycle verification still required\n";
}
}
