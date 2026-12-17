# 3TView 1.0.0-preview.60 — báo cáo phát hành

- Kênh phát hành: **Preview**
- Phiên bản ứng dụng: `1.0.0-preview.60`
- File version: `1.0.0.60` · Assembly version: `1.0.0.0`
- Commit nguồn (bất biến): `01abf436b02bcd2c450b936b30291d3a697f3251` (rút gọn `01abf436b02b`)
- Thời điểm đóng gói (UTC): `2026-11-30T06:18:51.5756125Z`
- Trạng thái Git: CÂY LÀM VIỆC BẨN (-AllowDirty): không dùng để phát hành chính thức.
- Thư mục phát hành: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release60\3TView-1.0.0-preview.60`
- Số tệp payload: 257

## Kết quả kiểm thử

Signaling 242/242 PASS, Desktop 238/238 PASS, Native 25/25 PASS.

Log kiểm thử nằm trong cùng thư mục (`tests-server.log`, `tests-desktop.log`, `tests-native.log`).

## Gói phát hành

- Bộ cài: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release60\3TView-1.0.0-preview.60\3TView-Setup.exe` — 43,8 MiB, SHA256 `3f7a631825ab4f26e018cce8fe49e65358134b8a7d0f5194866e3bd80e9a8a30`
- Bản portable: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release60\3TView-1.0.0-preview.60\3TView-Portable-1.0.0-preview.60.zip` — 58,6 MiB, SHA256 `f59b4fcdd526dd4e661fa2db94b509be00dda8b0f068ed542abec401d5cf7393`
- Manifest máy đọc: `release-manifest.json`
- Danh sách hash: `SHA256SUMS.txt`

## Xác minh đã thực hiện

- `3TView.exe`, `engine/3TView.Network.exe` và bộ cài được đọc lại
  `FileVersion`/`ProductVersion` và phải khớp `version.props`.
- Gói payload được quét tên tệp và nội dung văn bản để phát hiện khóa riêng,
  TURN secret hoặc tệp cấu hình bí mật.
- Hash SHA256 của từng tệp payload, bộ cài và bản portable được ghi trong manifest.
- `embedded-endpoint.json` được kiểm tra URL `wss://…/ws`, pin 64 hex, khóa công
  khai P-256, hoặc được ghi nhận rõ là chưa cấu hình.
- Không có dịch vụ nền, tác vụ hẹn giờ, mục tự khởi động hay quy tắc tường lửa
  nào được tạo bởi bộ cài.

## Cấu hình dịch vụ công cộng

Đóng kèm cấu hình công khai mặc định `service-profile.json`: `wss://3tview.ezsoft.vn/ws`, môi trường `production`, TLS hệ thống + SHA256 leaf pin. Đây là profile mặc định, không phải tài liệu endpoint đã ký. Profile riêng đã lưu của người dùng vẫn được giữ ưu tiên. Việc đóng gói không chứng minh video Internet/TURN đã được kiểm định.

## Ký số

CHƯA KÝ SỐ. Windows SmartScreen có thể cảnh báo; hãy đối chiếu SHA256 khi phân phối.

## Chưa được xác minh trong báo cáo này

- Chưa chạy cài đặt/gỡ cài đặt thật trên Windows nếu chưa có phê duyệt riêng của người vận hành.
- Chưa có máy chủ signaling HTTPS/WSS công cộng, DNS, chứng chỉ công cộng hoặc coturn thật.
- Chưa kiểm thử endpoint bootstrap và chữ ký trên hạ tầng thật.
- Chưa kiểm thử NAT khác nhau, TURN qua Internet thật, độ trễ/FPS/mất gói thực tế.
- Chưa ký số Authenticode và chưa kiểm định SmartScreen.

Không có tuyên bố sẵn sàng thương mại cho tới khi các mục trên được người vận hành
cấp quyền và kiểm chứng.

