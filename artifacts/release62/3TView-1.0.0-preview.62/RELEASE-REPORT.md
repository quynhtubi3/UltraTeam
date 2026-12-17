# 3TView 1.0.0-preview.62 — báo cáo phát hành

- Kênh phát hành: **Preview**
- Phiên bản ứng dụng: `1.0.0-preview.62`
- File version: `1.0.0.62` · Assembly version: `1.0.0.0`
- Commit nguồn (bất biến): `01abf436b02bcd2c450b936b30291d3a697f3251` (rút gọn `01abf436b02b`)
- Thời điểm đóng gói (UTC): `2026-11-30T08:36:56.5005438Z`
- Trạng thái Git: CÂY LÀM VIỆC BẨN (-AllowDirty): không dùng để phát hành chính thức.
- Thư mục phát hành: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release62\3TView-1.0.0-preview.62`
- Số tệp payload: 257

## Kết quả kiểm thử

Bỏ qua bằng -SkipTests.

Log kiểm thử nằm trong cùng thư mục (`tests-server.log`, `tests-desktop.log`, `tests-native.log`).

## Gói phát hành

- Bộ cài: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release62\3TView-1.0.0-preview.62\3TView-Setup.exe` — 43,8 MiB, SHA256 `9841c47b7bf756c3b439d982d71589f53994ef64d15de9a66ae47886e6e73859`
- Bản portable: `C:\Users\ABC\Desktop\UltraTeam\artifacts\release62\3TView-1.0.0-preview.62\3TView-Portable-1.0.0-preview.62.zip` — 58,6 MiB, SHA256 `3767d968f3a60f01795f8cc9e3c98527ff7d0eb610408df3810fa78d009c05b1`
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

