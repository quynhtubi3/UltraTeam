# Chạy ThreeTView Video Engine trên Windows

Bản giai đoạn 1 chạy **DXGI Desktop Duplication → xử lý ảnh/con trỏ trên GPU → H.264 thật → giải mã → Direct3D**. Chưa có WebRTC/P2P, điều khiển từ xa hoặc giao diện sản phẩm nâng cao. Không dùng JPEG hay luồng video giả. Xem [kết quả thực tế và phần chưa xác minh](artifacts/video-engine-report.md).

## 1. Chuẩn bị và build

Windows 10/11 x64, phiên desktop đang đăng nhập, MSVC x64 và Windows SDK trong Visual Studio 2019/2022 hoặc Build Tools với thành phần Desktop development with C++. Windows N cần Media Feature Pack phù hợp. GPU/driver phải hỗ trợ Desktop Duplication, D3D11 và xử lý NV12. Hardware H.264 phụ thuộc từng GPU/driver/MFT, không suy ra từ tên hãng. Giai đoạn native hiện tại không cần .NET 10 SDK.

Mở PowerShell trong repository, không cần quyền quản trị:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Test
```

Binary mới nằm trong `build/native`: `3TView.MediaProbe.exe`, `3TView.NativeTests.exe`, `3TView.GpuTests.exe`. Không chạy binary cũ nằm ngay dưới `build/`.

## 2. Chạy thử

```powershell
# Probe chỉ kiểm tra capture/conversion, không phải toàn bộ codec:
.\build\native\3TView.MediaProbe.exe --probe

# Mặc định yêu cầu hardware encoder; thất bại rõ ràng nếu không có:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-video-engine.ps1 -Mode Balanced -Seconds 30

# Chủ động cho phép software fallback:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-video-engine.ps1 -Mode LowLatency -AllowSoftware -Seconds 30
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-video-engine.ps1 -Mode Balanced -AllowSoftware -Seconds 30
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-video-engine.ps1 -Mode HighQuality -AllowSoftware -Seconds 30
```

| Chế độ | Kích thước mặc định | FPS mục tiêu | Bitrate mục tiêu |
|---|---|---:|---:|
| Low Latency | Tối đa 1280×720, giữ tỷ lệ, không phóng lớn màn hình nhỏ | 60 | 6 Mb/s |
| Balanced | Tối đa 1920×1080, giữ tỷ lệ, không phóng lớn màn hình nhỏ | 30 | 8 Mb/s |
| High Quality | Độ phân giải native của màn hình, làm tròn chẵn cho NV12 | 30 | 16 Mb/s |

Đây là cấu hình mục tiêu, không phải kết quả bảo đảm. High Quality vẫn là H.264 NV12 4:2:0, không phải lossless/4:4:4. Desktop ít thay đổi có thể cho FPS thấp hơn vì DXGI không có ảnh mới. Bitrate xuất thực tế có thể thấp hơn mục tiêu. Chưa có điều khiển chất lượng theo mạng vì chưa có transport mạng.

Thanh tiêu đề hiển thị FPS theo khoảng đo, CPU theo phần trăm toàn máy, GPU nếu bộ đếm hợp lệ, private RAM và p95 đến `Present` trả về. Phóng to cửa sổ nếu phần cuối tiêu đề bị cắt. Mẫu đầu có khoảng đo ngắn; dùng tổng kết/CSV để đánh giá cả phiên. GPU `n/a` nghĩa là thiếu mẫu hợp lệ, không phải 0% sử dụng.

Nhấn Esc hoặc đóng cửa sổ để dừng. Các mẫu đã hoàn thành vẫn được lưu khi hủy. Lời gọi OS/driver bị kẹt có thể làm chậm dừng. Thu nhỏ cửa sổ vẫn tiếp tục phiên thu hình được người chạy chủ động cho phép; frame không được trình bày không được tính là FPS hiển thị.

Tùy chỉnh trực tiếp; các giá trị ghi rõ sẽ ghi đè profile, không phụ thuộc thứ tự tham số:

```powershell
.\build\native\3TView.MediaProbe.exe --profile low-latency --width 1920 --height 1080 --fps 30 --bitrate 8000000 --allow-software --seconds 30 --output 0 --csv artifacts/engine/custom.csv
```

`--output` chọn một màn hình đang gắn với desktop theo chỉ số từ 0. Chưa ghép đồng thời toàn bộ virtual desktop nhiều màn hình. `--width/--height` phải chẵn. `--software-decoder` cùng `--allow-software` buộc dùng CPU output để kiểm tra fallback.

## 3. Kiểm tra nội dung và toàn bộ bộ test

```powershell
.\build\native\3TView.MediaProbe.exe --allow-software --verify-content --seconds 3 --csv artifacts/engine/content-check.csv
.\build\native\3TView.MediaProbe.exe --allow-software --software-decoder --verify-content --seconds 3 --csv artifacts/engine/cpu-check.csv

# Build, CTest nếu có, media, lifecycle, chuột thật, ba profile và ổn định 120 giây:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1

# Đã build xong:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -SkipBuild -StabilitySeconds 120 -ProfileSeconds 10

# Chạy riêng từng nhóm:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke.ps1 -OutputDirectory artifacts/engine/smoke
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/cancellation-smoke.ps1 -OutputDirectory artifacts/engine/lifecycle
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/cursor-smoke.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/benchmark-profiles.ps1 -Seconds 10
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/stability-smoke.ps1 -Seconds 120 -OutputDirectory artifacts/engine
```

`--verify-content` đọc lại một ảnh đã giải mã thật, so sánh PSNR với cùng ảnh sau chuyển đổi NV12 và ghi BMP. Phiên kiểm tra này có thêm đồng bộ/copy, không dùng làm benchmark latency. BMP có thể chứa dữ liệu riêng tư; chỉ lưu cục bộ, không tự tải lên đâu. Các bài GPU so sánh pixel màn hình thật và con trỏ DXGI. Unit test mask/biên/credit không thay thế kiểm thử media/hardware thật.

`cursor-smoke` tạm di chuyển con trỏ OS, không click/phím, rồi khôi phục vị trí. Nó thu nhỏ/khôi phục cửa sổ xem thử để kiểm tra sự kiện chỉ thay đổi con trỏ; không phải kênh điều khiển từ xa.

CMake 3.24+ là tùy chọn. Runner dùng bản cục bộ `.tools/cmake` nếu có hoặc tìm trên PATH; nếu thiếu thì ghi CTest chưa chạy. Lệnh đã kiểm chứng với VS 2019 và CMake cục bộ 3.31.6:

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe -S . -B build/cmake -G "Visual Studio 16 2019" -A x64 -DCMAKE_RUNTIME_OUTPUT_DIRECTORY=bin
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/cmake --config Release
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/cmake -C Release --output-on-failure
```

## 4. Đọc số đo

| Tệp của phiên `name` | Nội dung |
|---|---|
| `name.csv` | Từng frame đã trình bày: QPC, thời gian CPU các bước, H.264 bytes, dirty/move/coalesced updates, cờ `pointer_only` |
| `name.gpu.csv` | Khoảng timestamp GPU bao quanh các lệnh compositor/chuyển đổi, loại bỏ disjoint |
| `name.resources.csv` | Khoảng một giây: FPS/bitrate, CPU, private/working set, handle, GDI/User, GPU nếu có, p95 của 120 frame gần nhất |
| `name.gpu-engines.csv` | Từng engine GPU của PID này nếu Windows PDH có dữ liệu hợp lệ |
| `name.log` | Profile/kích thước, encoder/decoder đang dùng, thuộc tính bị từ chối và tổng kết; các script kiểm tra ghi lại |

Cột cũ `desktop_qpc` / `desktop_to_present_return_ms` được giữ để tương thích. Khi `pointer_only=1`, mốc nguồn là thời điểm thay đổi con trỏ; còn lại là DXGI LastPresentTime. Tổng kết mới gọi chung là `source_event_to_Present_return_ms`. Không diễn giải độ trễ con trỏ thành thời gian tạo ảnh desktop.

**Present trả về chưa có nghĩa pixel đã quét ra màn hình.** Đo capture-to-visible-display cần camera tốc độ cao/thiết bị quang hoặc trace/scanout đã kiểm chứng. Các số hiện tại không xác nhận target LAN ≤100 ms/Internet ≤200 ms.

GPU utilization là mức bận lớn nhất trong các engine của tiến trình, không cộng engine và không khẳng định hoạt động của hardware codec. Texture DXGI ở decoder không đủ chứng minh silicon decode. Trên driver cũ có thể thiếu bộ đếm hoặc timestamp không bao phủ hết video engine. Dữ liệu thiếu không bị đổi thành 0.

RAM/handle/GDI/User ổn định trong bài ngắn không chứng minh hoàn toàn không rò rỉ. Xem `stability-memory.csv` và `stability-resource-ranges.csv`, so sánh đầu/cuối sau warmup rồi tăng thời lượng có kiểm soát. `max_inflight_frames=1` là chính sách giới hạn frame của ứng dụng, không phải phép đo độ sâu bộ đệm nội bộ của hardware codec.

## 5. Điều kiện còn phải kiểm chứng

Trên máy thử riêng: desktop tĩnh, kéo cửa sổ thật, cuộn tài liệu, video 1080p, DPI cao, từng màn hình, xoay màn hình vật lý, đổi độ phân giải, hotplug, khóa/mở desktop và device loss theo quy trình driver. Ghi GPU/driver/profile/nội dung/thời lượng/điều kiện nền. Không xem phép xoay pixel trong GPU test là đã kiểm tra xoay màn hình thật.

Chạy strict hardware mode trên Intel/NVIDIA/AMD có MFT phù hợp; lưu tên encoder, output thật và trace engine. Nếu thiếu MFT/cấu hình không tương thích, ghi chưa kiểm thử hoặc thất bại đúng nguyên nhân. Chưa chuyển WebRTC/P2P trước khi chốt các điều kiện hardware, hiển thị và recovery còn mở.
