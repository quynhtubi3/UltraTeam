# 3TView 1.0.0-preview.40 — báo cáo phát hành

- Kênh phát hành: **Preview**
- Phiên bản ứng dụng: `1.0.0-preview.40`
- File version: `1.0.0.40` · Assembly version: `1.0.0.0`
- Commit nguồn (bất biến): `32d6201e0ab3e850f6a5ce9d9555368edb4d1854` (rút gọn `32d6201e0ab3`)
- Thời điểm đóng gói (UTC): `2026-11-16T09:12:27.5700220Z`
- Trạng thái Git: Sạch tại thời điểm đóng gói.
- Thư mục phát hành: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release40\3TView-1.0.0-preview.40`
- Số tệp payload: 257

## Kết quả kiểm thử

Signaling 224/224 PASS, Desktop 170/170 PASS, Native 23/23 PASS.

Log kiểm thử nằm trong cùng thư mục (`tests-server.log`, `tests-desktop.log`, `tests-native.log`).

## Gói phát hành

- Bộ cài: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release40\3TView-1.0.0-preview.40\3TView-Setup.exe` — 43,7 MiB, SHA256 `73ead846a570de4fc94972121f520eb9ac3917d26ace6927707606f68ae11f4c`
- Bản portable: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release40\3TView-1.0.0-preview.40\3TView-Portable-1.0.0-preview.40.zip` — 58,5 MiB, SHA256 `15a66de01bbfe5cbb6f3771edef63ef717f181e224fa84a3a26ad42c5088ca40`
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

