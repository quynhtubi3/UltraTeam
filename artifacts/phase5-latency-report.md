# Phase 5 — Tối ưu độ trễ cực thấp (3TView preview.30)

Ngày đo: 2026-11-10. Máy đo: Intel HD Graphics (feature level 11_0), desktop 1920x1080, rotation = IDENTITY, Windows 10 19045 x64.
Bản phát hành: `3TView-Setup-preview30.exe` (file version 1.0.0.29), engine native `1.0.0.29`.

## 1. Kết luận ngắn

- Nút thắt lớn nhất đã xác minh là **readback GPU→RAM đồng bộ toàn khung NV12** trong đường chuẩn bị dữ liệu cho encoder (trước đây p50 ~17–19 ms, p95 ~22–31 ms ở 1080p).
- Đã thay bằng **readback tăng dần theo vùng dirty rectangle** (chỉ copy vùng thay đổi vào staging NV12 lâu bền), có **tự kiểm tra một lần đầu và định kỳ mỗi 300 khung** so với một lần đọc toàn khung; mọi trường hợp không an toàn (xoay màn hình, scale, có move rect, đổi hình chuột, vùng thay đổi ≥60%, >16 rect, metadata không giữ được) đều **tự động quay về full readback**.
- Sửa lỗi pacing: khung đến trễ không còn bị phạt thêm trọn một chu kỳ 33 ms; nếu trễ dưới một chu kỳ thì khung kế tiếp bắt đầu ngay.
- A/B cùng một bản build, cùng phiên máy, 3 lần lặp xen kẽ (mỗi lần 20 s, 1080p, phần mềm encode + decode):

| Chỉ số 1080p (median 3 reps) | Full readback (hành vi cũ) | Dirty-region (mới) | Thay đổi |
|---|---|---|---|
| `prepare_input_ms` p50 / p95 | 21,73 / 34,04 | 15,59 / 28,75 | −6,1 / −5,3 ms |
| `map_wait_ms` p50 / p95 | 19,20 / 31,25 | 12,46 / 25,36 | −6,7 / −5,9 ms |
| `readback_submit_ms` p50 | 0,47 | 0,96 | +0,5 ms (nhiều lệnh copy nhỏ hơn nhưng rẻ hơn) |
| `encode_output_ms` p50 | 13,19 | 12,37 | nhiễu ±1 ms |
| `desktop→Present` p50 / p95 | 75,48 / 110,76 | 65,25 / 102,97 | **−10,2 / −7,8 ms** |
| FPS thực (probe) | 18,12 | 20,52 | **+13%** |

Probe có thêm decode + present cục bộ; sản phẩm thật chỉ encode trên host nên con số tuyệt đối thấp hơn, còn mức cải thiện nằm ở chính đoạn readback.

## 2. Vì sao chọn hướng này

- Đã đo riêng trên driver Intel cũ: `CopySubresourceRegion` theo hình chữ nhật chẵn cho NV12 **chính xác từng pixel ở cả plane Y và UV**; chi phí tỉ lệ diện tích (1/4 khung ≈ 1,83 ms, 320x180 ≈ 0,53 ms so với toàn khung ≈ 6,2 ms lúc GPU rảnh).
- Không chọn readback bất đồng bộ: thêm nguyên một khung trễ, trái ưu tiên số 1 (giảm latency).
- Không chọn chuyển encode sang thread riêng: chỉ tăng thông lượng, không giảm latency, rủi ro tranh chấp bộ nhớ.
- Máy này **không có hardware H.264 MFT** (`hardware_h264_encoder_count=0`), nên 5C dừng ở việc xác nhận phát hiện/fallback phần mềm vốn có; không thể đo hardware encoding ở đây.

## 3. Hành vi theo loại tải (1080p, probe phần mềm)

| Tải | Readback được chọn | Ghi chú |
|---|---|---|
| Desktop tĩnh + con trỏ | dirty/cursor-only, 1–4 rect | Trường hợp phổ biến, hưởng lợi đầy đủ |
| Hoạt ảnh cửa sổ lớn | dirty ~1 rect lớn, vẫn dưới ngưỡng 60% | `prepare` 21,6→13,1 ms; nội dung kiểm chứng PSNR 41,44 dB |
| Cuộn tài liệu | dirty | A/B đảo thứ tự vẫn thắng: 19,42 vs 17,53 FPS, p50 64,0 vs 67,2 ms |
| Kéo cửa sổ | dirty (DWM không báo move rect) | Đúng nội dung; tự kiểm tra định kỳ không phát hiện lệch |
| Xoay màn hình / scale (720p từ nguồn 1080p) | luôn full | Giữ nguyên hành vi cũ, không rủi ro |

## 4. Pacing

- `HostMedia::next` và vòng `MediaProbe`: trước đây `next += interval; if(late) next = now + interval` khiến khung chậm 41 ms bị cộng thêm 33 ms chờ.
- Nay: trễ dưới 1 chu kỳ → bắt đầu ngay; chỉ bỏ slot khi trễ ≥ 1 chu kỳ.
- Số slot bị bỏ trong 20 s giảm mạnh (ví dụ 1080p: 33–49 so với 78–131 ở bản cũ), không sinh khung trùng, không busy-spin.

## 5. An toàn / kiểm chứng nội dung

- `Graphics::sample` so staging tăng dần với **một lần đọc toàn khung mới** trong từng rect: chạy ở khung partial đầu tiên và lặp mỗi 300 khung partial; lệch → in `READBACK_PARTIAL_DISABLED reason=validation_mismatch`, đọc lại toàn khung ngay trong khung đó.
- `READBACK_PARTIAL_DISABLED reason=copy_rejected` không còn áp dụng vì `CopySubresourceRegion` trả `void`; thay bằng kiểm tra nội dung ở trên.
- Log có `readback_partial_frames`, `readback_full_frames`, `partial_readback_disabled`; CSV stage thêm `readback_full,readback_rects,readback_bytes`.
- Cờ `--full-readback` của MediaProbe dùng để tái lập phép đo "trước" trên cùng bản build.

## 6. Hồi quy

- `scripts/build-network.ps1 -Test`: 15/15 test native pass (gồm GPU, input, media-recovery, chat, contracts).
- `ThreeTView.Signaling.Tests`: 130/130 pass.
- `ThreeTView.Desktop.Tests`: 111/111 pass.
- `scripts/desktop-local-e2e.ps1`: PASS — view-only không gửi input (`applied=0`), view-control được cấp quyền (`applied=9, keys=2, mouse=7`), tự nghe lại sau khi phiên kết thúc, thu hồi khi đổi mật khẩu, từ chối sai mật khẩu. Assertion giữ nguyên.
- E2E 1080p: host encoded 370 / viewer decoded 362 / presented 362.

## 7. Giới hạn còn lại

- Encoder phần mềm vẫn chiếm p50 ~12–13 ms ở 1080p, decode ~11 ms; readback không còn là nút thắt lớn nhất trong probe.
- Chưa có hardware encoder trên máy này; 60 FPS chưa bật mặc định vì chưa đo đủ ổn định.
- Không đo được transport/photon; chưa có bài test 2 máy thật trong phase này (theo yêu cầu không bắt người dùng test lặp lại).
- 720p qua `--width 1280 --height 720` từ nguồn 1080p là đường scale → luôn full readback; muốn hưởng lợi ở 720p phải capture đúng 720p (màn hình 720p hoặc profile native).

## 8. Vận hành

1. Cài `3TView-Setup-preview30.exe` trên máy host; giữ nguyên endpoint `wss://3tview.ezsoft.vn/ws`, TURN và cấu hình server.
2. Kiểm tra nhanh: kết nối, xem desktop tĩnh, kéo cửa sổ, cuộn tài liệu; xác nhận con trỏ mượt và không có vệt cũ.
3. Nếu cần chẩn đoán: chạy `build\network\bin\Release\3TView.MediaProbe.exe --allow-software --software-decoder --width 1920 --height 1080 --fps 30 --seconds 20 --csv out.csv` và so sánh thêm cờ `--full-readback`.
4. P2P-first trên server 166 vẫn **chờ bạn phê duyệt**; phase này không thay đổi server.

## 9. Tệp bằng chứng

- `artifacts/engine/phase5/rep{1,2,3}-{full,partial}.csv|log` — A/B 1080p xen kẽ.
- `artifacts/engine/phase5/rep720-{1,2}.csv|log` — 720p.
- `artifacts/engine/phase5/motion-anim-{partial,full}.csv|log`, `scroll-*`, `scroll2-*`, `drag-partial.*`, `motion-anim-verified.*` — các tải khác nhau.
- `artifacts/desktop/e2e-20261110-195332/` — bằng chứng E2E.
- Installer: `C:\Users\ABC\Desktop\3TView-Setup-preview30.exe`.
