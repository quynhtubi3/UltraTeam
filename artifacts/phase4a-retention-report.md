# Phase 4A — điều tra lưu giữ tài nguyên WinHTTP/WebIO

- Ngày đo (UTC): 2026-10-29
- Mã nguồn: `22d0d65` + thay đổi quy trình endpoint (`e199422`)
- Phạm vi: chỉ signaling (không chụp màn hình, không sinh video, không WebRTC media)
- Hệ điều hành đo: Windows 10 22H2 x64, WinHTTP/WebIO hệ thống hiện có

## 1. Phương pháp

Chạy 15 chu kỳ đăng ký WSS trong **một tiến trình** bằng probe cách ly có sẵn:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/resource-isolation.ps1 `
  -SignalingOnly -Cycles 15 `
  -OutputDirectory artifacts/network/phase4a-retention/baseline-15
```

Máy chủ TLS cục bộ dùng CA thử nghiệm riêng do `--provision` tạo; chứng chỉ được
xác minh chuỗi/hostname/pin trước khi đăng ký. Không thay đổi trust store, không
mở firewall, không dùng mạng ngoài.

Sau đó phân tích CSV bằng script tái lập:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/signaling-retention.ps1 `
  -SkipRun -Cycles 15 `
  -OutputDirectory artifacts/network/phase4a-retention/baseline-15
```

## 2. Kết quả đo

| Snapshot | Handle | Event | Private bytes | WinHTTP mở/đóng/lỗi |
| --- | ---: | ---: | ---: | --- |
| before_0 | 160 | 21 | 2.629.632 | 0/0/0 |
| after_0 (khởi động xong) | 424 | 112 | 5.234.688 | 4/4/0 |
| after_14 (15 chu kỳ) | 442 | 128 | 5.591.040 | 60/60/0 |
| idle sau 3 giây | 442 | 128 | 5.591.040 | 60/60/0 |
| idle sau 30 giây | 440 | 128 | 5.533.696 | 60/60/0 |

- Sau khởi động, 14 lần kết nối lại làm Event tăng **112 → 128 (+16, ~1,14/chu kỳ)**.
- Toàn bộ **60/60 handle WinHTTP** do ứng dụng mở đã được đóng, **0 lỗi đóng**.
- Handle tổng tăng 424 → 442 (đúng bằng các Event còn giữ), giảm 2 sau 30 giây nhàn rỗi.
- Private bytes dao động 5,23–5,59 MiB, không tăng đơn điệu theo chu kỳ; đây là bộ nhớ
  heap/working set, không phải số đo phân bổ trực tiếp.
- Stack tạo Event (`signaling.handle-stacks.csv`) vẫn là
  `NtCreateEvent → CreateEventW → webio.dll+0x6f7a → WINHTTP.dll+…`, xuất hiện trong
  khoảng TLS response, trước khi reader WebSocket của ứng dụng chạy.

Kết quả trùng với baseline Phase 2A (Events 110 → 126, 60 mở/60 đóng, 0 lỗi) — cùng
độ dốc, cùng vị trí tạo, nên không phải hồi quy do các thay đổi Phase 4A.

## 3. Đánh giá

- Không thấy rò rỉ **handle của mã NovaRemote**: mọi `HINTERNET` mở ra đều được đóng,
  kể cả sau 30 giây nhàn rỗi; `WinHttpCloseHandle` không báo lỗi.
- Phần bị giữ là **một Event không tên do Windows WebIO tạo bên trong pha TLS**, không
  phải đối tượng do ứng dụng cấp phát. Ứng dụng không có handle tới Event này để đóng.
- Không áp dụng cách chữa suy đoán: không đóng handle quan sát được, không chuyển sang
  cache phiên WinHTTP dùng chung, không tắt xác minh TLS/pin hay đổi sang WebSocket
  không mã hoá. Những thay đổi đó chưa có bằng chứng và có thể làm yếu bảo mật.
- Ảnh hưởng thực tế: mỗi lần kết nối lại trong **cùng một tiến trình engine** giữ thêm
  một Event. Engine có giới hạn thời gian chạy (`--seconds 3600`) và backoff khi kết nối
  lại, nên số lượng bị chặn theo tuổi tiến trình; đây vẫn là **blocker phát hành thương
  mại** vì chưa chứng minh được giới hạn hoặc cơ chế giải phóng của Windows.

## 4. Kiểm thử âm tính TLS/token (chạy lại trong Phase 4A)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1 `
  -OutputDirectory artifacts/network/phase4a-retention/security
```

Kết quả: **PASS 5/5** — `wrong-pin`, `untrusted-chain`, `wrong-hostname`, `wrong-root`,
`invalid-token` đều bị từ chối, không đăng ký thiết bị và không chụp màn hình.

## 5. Giới hạn phát hành (release gate)

`scripts/signaling-retention.ps1` từ Phase 4B chặn phát hành nếu vượt các ngưỡng:

| Chỉ số | Ngưỡng | Baseline 15 chu kỳ |
| --- | ---: | ---: |
| Event tăng thêm mỗi lần kết nối lại | ≤ 1,5 | 1,14 |
| Handle tiến trình tăng thêm mỗi lần kết nối lại | ≤ 2,0 | 1,29 |
| Event sau 30 giây nhàn rỗi | không tăng so với cuối chu kỳ | 128 → 128 |
| Handle WinHTTP mở/đóng/lỗi | mở = đóng, 0 lỗi | 60/60/0 |

Đây là giới hạn cho **quá trình phát hành**: vượt ngưỡng thì script trả lỗi, không
được nới ngưỡng để làm một lần đo "đạt". Giới hạn không có nghĩa là lưu giữ đã
được sửa; nó chỉ chặn hồi quy tăng nhanh hơn hành vi WebIO đã biết.

Biện pháp giảm thiểu an toàn đang có: engine có thời hạn chạy hữu hạn và mỗi lần
kết nối lại có backoff, nên số Event bị giữ bị chặn theo tuổi tiến trình. Không
áp dụng đóng handle quan sát được, thay WinHTTP hay cache phiên khi chưa có bằng
chứng; các thay đổi đó có thể làm yếu TLS và chưa được kiểm định.

## 6. Chưa xác minh / blocker

- Chưa có cách sửa tầng ứng dụng cho Event do `webio.dll` giữ; cần thay WinHTTP hoặc
  bằng chứng/khắc phục từ Microsoft. Ghi nhận là hạn chế bên ngoài, không tuyên bố
  "không rò rỉ".
- Chưa đo trên Windows 11 hoặc bản WinHTTP/WebIO khác.
- Chưa chạy lại kịch bản hai máy thật (LAN/Internet), TURN thật, thu hồi phiên trên
  hai máy, tắt ứng dụng qua giao diện và kết thúc engine trong phase này; các mục đó
  giữ trạng thái **CHƯA XÁC MINH**.
- Chưa ký số và chưa kiểm định SmartScreen.

Dữ liệu thô: `artifacts/network/phase4a-retention/baseline-15/` và
`artifacts/network/phase4a-retention/security/`.
