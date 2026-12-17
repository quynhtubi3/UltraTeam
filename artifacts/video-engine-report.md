# NovaRemote Video Engine — báo cáo giai đoạn 1

Ngày kiểm chứng: 27/10/2026, Asia/Bangkok. **Đã triển khai và chạy các phần dưới đây; chưa đóng gate hardware của giai đoạn 1. Không bắt đầu WebRTC/P2P hoặc UI nâng cao.**

## Kiểm tra mã nguồn và thay đổi

Giữ nguyên các đường đã chạy tốt: DXGI capture, Media Foundation H.264 thật, decoder DXGI/CPU fallback, Direct3D preview, kiểm tra PSNR, frame timestamp correlation và giới hạn một frame đang xử lý. Không đổi sang screenshot/JPEG hoặc đưa frame qua WPF.

Đã hoàn thiện thêm:

- `cursor.h`, `compositor.h/.cpp`: xoay 90/180/270 độ và ghép con trỏ color, monochrome AND/XOR, masked-color trên D3D11. Dữ liệu shape được kiểm tra kích thước/pitch/alpha, upload khi shape thay đổi. Không nhân đôi con trỏ nếu DXGI đã ghép vào ảnh.
- Capture không còn bỏ sự kiện chỉ thay đổi con trỏ; dùng đúng timestamp mouse và ghi `pointer_only`. Kích thước profile lấy từ tọa độ desktop vật lý của output.
- Nhánh con trỏ màu thông thường sao chép nền trên GPU và chỉ vẽ vùng con trỏ bằng alpha/scissor, thay vì chạy shader toàn màn hình. Xoay/AND/XOR vẫn xử lý trên GPU; không đọc desktop về CPU để ghép chuột.
- Software-input encoder dùng lại một texture chuyển đổi NV12 an toàn vì sample MF sở hữu các byte CPU riêng. Surface-input encoder vẫn có texture sở hữu riêng để tránh ghi đè khi MFT giữ sample. Không triển khai pool hardware chưa có bằng chứng lifetime thực.
- `profiles.h`, `options.h`: Low Latency, Balanced, High Quality có cấu hình thực và CLI override độc lập thứ tự tham số.
- `telemetry.h`: FPS/bitrate theo khoảng đo, CPU, RAM, handle/GDI/User, p95 120 frame gần nhất, PDH process GPU engines. Mẫu GPU không hợp lệ để trống, title hiển thị n/a. Mốc `Present` không bị gọi là scanout/photon.
- Diagnostics chỉ truyền chuỗi/số tổng hợp qua một thông báo UI được gộp; loại bỏ gọi SetWindowText đồng bộ từ worker media. Không truyền frame vào UI.
- `RunBudget` giữ deadline qua các lần recovery; sửa lỗi kiểm tra deadline trước sleep nhưng chưa kiểm tra sau sleep có thể xử lý thêm frame sau thời lượng yêu cầu.
- Lỗi trong in-band MFT event collection được truyền ra thay vì bị bỏ qua và biến thành timeout khó chẩn đoán.
- Công cụ chạy/kiểm chứng thống nhất, benchmark ba profile, thử con trỏ OS thật và phân tích handle/GDI/User theo thời gian. Sửa summary CSV dùng dấu thập phân theo locale sang định dạng invariant để tránh đọc sai số đo trên máy khác.

Hàng đợi ứng dụng vẫn có tối đa **một frame** đang đợi encode/decode. Pacing thực hiện trước capture; khi chậm sẽ bỏ slot capture và lấy desktop mới ở lần kế tiếp, không tích tụ raw frame cũ hoặc tùy tiện bỏ H.264 P-frame. Đây là giới hạn của ứng dụng, không khẳng định độ sâu buffer nội bộ của mọi hardware codec.

## Môi trường và build

Windows 10 19045 x64; Intel Core i7-2600, 8 logical processors, khoảng 16 GiB RAM; Intel HD Graphics, driver 9.17.10.4459, D3D feature level 10.1; một output 1920×1080. MSVC tools 14.29.30133/compiler 19.29.30159 và Windows SDK 10.0.19041.0. CMake 3.31.6 nằm cục bộ trong `.tools/cmake`.

- Direct MSVC x64 Release `/O2`: **build thành công, không có compiler warning**, native tests qua.
- CMake x64 Release: **build thành công**; CTest **2/2 qua**.
- Binary hiện tại: `build/native/NovaRemote.MediaProbe.exe`.
- SHA256 binary: `5C735467BBB3C26E2E878424AC0F715FF51F109AAF08611FEDA4FDC9DFDFCE33`.
- Không có project managed/.NET 10 trong mốc native này; .NET 10 SDK trên máy hiện tại vẫn chưa có và không cần cho build C++.

Lệnh thực sự đã chạy:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -SkipBuild -StabilitySeconds 120 -ProfileSeconds 10
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/benchmark-profiles.ps1 -SummarizeOnly
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-video-engine.ps1 -Mode LowLatency -AllowSoftware -VerifyContent -Seconds 3 -OutputDirectory artifacts/engine/launcher-check
```

Validation runner đã configure/build CMake và chạy CTest trước các bài media. `-SummarizeOnly` chỉ kiểm tra/tổng hợp lại log/CSV thực đã thu, không tạo frame hoặc số đo mới.

## Các bài kiểm thử đã thực hiện

| Bài | Kết quả thực tế của bộ validation cuối |
|---|---|
| Native contracts | 43 kiểm tra, 0 lỗi: cấu hình/profile override, NV12 alignment, mask/pitch, tọa độ xoay, MF credits/status/events, budget, percentile và cancellation |
| CTest | 2/2 qua: native contracts và real-desktop GPU resource test |
| Xoay trên GPU | Pixel desktop đã capture thật so khớp cho identity/90/180/270; không phải thử xoay màn hình vật lý |
| Con trỏ GPU | So pixel với shape DXGI thật đã qua cho color type 2 và monochrome type 1 ở các lần chạy. Masked-color type 4 chưa có delivery thực để xác minh |
| GPU sample lifetime/length | NV12 GPU/CPU sample đều 6144 bytes ở test 64×64; timestamp và ownership sau khi caller thả texture đều đúng |
| Capture probe | Qua với desktop 1920×1080; chỉ được tính là probe capture/conversion |
| CLI/permission | Reject đúng: width lẻ, option không tồn tại, thiếu giá trị, CPU decode chưa cho phép, profile không hợp lệ |
| Strict hardware mode | Reject đúng khi không có hardware encoder. Negative test qua; hardware encode không được tính là qua |
| H.264 thật, DXGI output | 87 frame; PSNR ảnh đầu 44.7851 dB; cursor được ghép trên GPU |
| H.264 thật, CPU output | 81 frame; PSNR 44.7618 dB; 0 DXGI decode frame, upload bằng write staging/copy |
| Padding | Encode 854×482, decode vào coded surface 864×496; 90 frame, PSNR 42.5547 dB |
| Resize/minimize/restore | Qua; frame không hiển thị bị tách khỏi presented FPS |
| Close ở 30 FPS / 1 FPS target | Qua; thời gian đến process exit lần lượt 141.3691 / 136.6351 ms trong lần chạy cuối |
| Cursor motion thật | Qua; 11 pointer-only events, GPU composition và H.264 decode thực; 81 decoded frame lúc minimize không bị tính là presentation |
| Ba profile | Có output H.264, frame CSV, resource CSV và số đo thực cho cả ba |
| Stability 120 giây | Qua: 3599 presented frame trong 120.025 giây, 29.986 FPS; 235 mẫu memory từ script, 120 mẫu tài nguyên native |
| Launcher Windows | `run-video-engine.ps1` LowLatency/AllowSoftware/VerifyContent chạy thành công; PSNR 44.1121 dB. Phiên 3 giây có content readback nên không gộp vào benchmark 10 giây |
| Preview trực tiếp | Chạy thêm phiên 6 giây, chụp và xem cửa sổ OS sau 2 giây: ảnh decode thật được trình bày và title cập nhật FPS/CPU/GPU n/a/RAM/p95. Ảnh OS chỉ dùng kiểm tra UI, không dùng làm nguồn video/transport. Phiên này kết thúc exit 0 |

PSNR ở đây so ảnh decode thật với cùng ảnh nguồn sau NV12, không chứng minh color fidelity tuyệt đối, scanout hoặc mọi pixel của mọi frame. Các unit fixture chỉ kiểm tra thuật toán/biên, không được tính là bằng chứng video giả thay cho pipeline thật.

## Benchmark thực tế của ba chế độ

Mỗi profile một phiên 10 giây liên tiếp, cùng máy Windows nói trên, desktop tương tác thật và cửa sổ preview cục bộ. Nội dung/hoạt động nền không được kiểm soát như phòng thí nghiệm; preview có thể tạo phản hồi ảnh trên chính desktop. Đây không phải benchmark Internet/LAN hoặc một phép so sánh chất lượng chuẩn hóa. Software encoder đã được cho phép rõ ràng; không có hardware encoder MFT được enumerate.

| Profile | Kích thước encode | FPS mục tiêu | Frame / FPS thực | p50 / p95 nguồn → Present-return (ms) | CPU % toàn máy |
|---|---|---:|---:|---:|---:|
| Low Latency | 1280×720 | 60 | 442 / 44.189 | 15.0894 / 25.4463 | 8.181 |
| Balanced | 1920×1080 | 30 | 299 / 29.831 | 27.7392 / 56.7404 | 13.816 |
| High Quality | Native 1920×1080 | 30 | 299 / 29.869 | 29.5082 / 54.5914 | 12.701 |

**Chưa đạt/xác nhận 60 FPS ổn định.** Không suy luận tốc độ 1080p/hardware từ kết quả 720p/software. Bitrate thực của ba phiên lần lượt khoảng 0.476 / 0.978 / 1.023 Mb/s, khác bitrate mục tiêu vì nội dung và hành vi encoder thực tế.

Giới hạn latency: đo QPC của sự kiện desktop hoặc pointer được capture tới khi `Present` trả về, cùng một máy. Không có phép đo quang/scanout, không coi đó là capture-to-visible-display. P95 120 giây là 55.774 ms với endpoint này, không phải chứng nhận target LAN/Internet.

Bottleneck còn quan sát được: GPU completion/readback/copy để cấp CPU encoder; mono/XOR cần nền gốc cho composition; capture và encode/decode vẫn đi tuần tự trên một media worker. Các profile không thể loại bỏ chi phí software fallback. Timestamp GPU bao quanh compositor/conversion có kiểm tra disjoint nhưng chưa chứng minh bao phủ đầy đủ video engine trên driver cũ. Không tăng buffer hoặc viết lại kiến trúc để làm đẹp FPS.

## Kiểm tra tài nguyên

Bài 120 giây: private bytes từ script sau 10 giây nằm trong **265,912,320–273,530,880 bytes**. Native resource sampling cùng khoảng ghi min/max **265,912,320–273,629,184 bytes**; chênh lệch do thời điểm lấy mẫu khác nhau. Native private bytes đầu khoảng quan sát là 273,178,624, cuối là 266,256,384.

| Tài nguyên sau warmup | Đầu → cuối | Min–max |
|---|---:|---:|
| Process handle | 530 → 531 | 530–531 |
| GDI objects | 9 → 9 | 9–9 |
| User objects | 16 → 16 | 16–16 |

Không thấy xu hướng tăng liên tục trong khoảng ngắn này. Không tuyên bố hoàn toàn không rò rỉ hoặc đã qua chạy nhiều giờ. Không có Application event 1000 của NovaRemote kể từ build đã kiểm chứng ở lần kiểm tra log; các tiến trình test đã thoát, không còn media process chạy nền.

Các counter process và kiểm tra ownership không chứng minh riêng VRAM/GPU-driver allocation không rò rỉ; phần đó cần counter/trace thích hợp trên phần cứng thử.

GPU utilization: bộ đọc PDH được triển khai, nhưng **0 mẫu process-engine hợp lệ** trên máy/driver này. CSV để trống và title n/a. Không xem đó là 0% GPU hoặc hardware decode/encode đã được xác minh. Tệp per-engine giữ header nhưng không có mẫu giả.

## Chưa thể xác minh / vấn đề còn lại

- Hardware H.264 encode: enumerate được **0 hardware MFT** trên Intel HD hiện tại. Không có Intel đời mới/NVIDIA/AMD để kiểm tra matrix, async hardware MFT hoặc lifetime/pool của đường surface input. Strict rejection chỉ là negative test.
- Silicon hardware decode: đã đo output DXGI thật, chưa có trace engine đã xác minh; không báo decoder silicon acceleration đã qua.
- GPU utilization/video-engine timing: chưa có sample/trace hợp lệ trên driver này. Công cụ đọc counter đã có nhưng đường lấy dữ liệu GPU trên driver mới cần máy thử phù hợp.
- Xoay màn hình vật lý, DPI cao, multi-monitor, đổi mode/hotplug/device loss và recovery thật: chưa có fixture riêng; không tự reset GPU/đổi màn hình đang làm việc. Pixel rotation test không thay thế được các ca này.
- Masked-color cursor: đã triển khai nhưng chưa có shape type 4 thực để kiểm thử. Color/mono có dữ liệu thực đã qua.
- Windows 11, HDR/color fidelity tuyệt đối, workload chuẩn hóa static/drag/scroll/video 1080p và chạy nhiều giờ: chưa được kiểm chứng. Máy hiện tại là Windows 10 với một output SDR.
- Một số MFT hardware có thể cần nhiều sample inflight; chính sách một frame hiện tại có thể reject cấu hình đó sau timeout. Chưa tối ưu surface pool hoặc pipeline overlap khi thiếu evidence phần cứng.
- Software encoder từ chối setting keyframe interval bằng E_NOTIMPL; thông báo được giữ rõ. Chưa có logic packet-loss/network/keyframe recovery của phase sau.
- Không có project xUnit/managed ở mốc native; .NET 10 SDK chưa được cài. Không ghi chúng là test đã chạy.

## Nguồn thay đổi và bàn giao

- Thêm `native/cursor.h`, `compositor.h/.cpp`, `profiles.h`, `options.h`, `telemetry.h`.
- Sửa `native/common.h`, `capture.h/.cpp`, `codec.cpp`, `pipeline.h/.cpp`, `main.cpp`; giữ nguyên cơ chế encode/decode/render chính đã hoạt động.
- Mở rộng `tests/native_tests.cpp`, `tests/gpu_tests.cpp`, CMake và MSVC build script.
- Thêm `run-video-engine.ps1`, `validate-video-engine.ps1`, `cursor-smoke.ps1`, `benchmark-profiles.ps1`; mở rộng smoke và stability scripts.
- Hướng dẫn chạy: `VIDEO_ENGINE_WINDOWS.md`; cập nhật README/AGENTS/PLANS/ARCHITECTURE/PERFORMANCE/SECURITY; raw evidence trong `artifacts/engine` và báo cáo này.

Bước ưu tiên tiếp theo vẫn trong giai đoạn 1: chạy strict hardware trên máy hỗ trợ encoder, xác minh engine/codec thực và thực hiện matrix display/device-loss/cursor còn thiếu, rồi đo capture-to-visible-display có phương pháp độc lập. Chỉ sau khi các gate này được chốt mới xem xét WebRTC/P2P.
