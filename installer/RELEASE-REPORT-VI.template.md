# 3TView {{APP_VERSION}} — báo cáo phát hành

- Kênh phát hành: **{{CHANNEL}}**
- Phiên bản ứng dụng: `{{APP_VERSION}}`
- File version: `{{FILE_VERSION}}` · Assembly version: `{{ASSEMBLY_VERSION}}`
- Commit nguồn (bất biến): `{{COMMIT}}` (rút gọn `{{SHORT_COMMIT}}`)
- Thời điểm đóng gói (UTC): `{{BUILT_UTC}}`
- Trạng thái Git: {{GIT_STATE}}
- Thư mục phát hành: `{{RELEASE_DIR}}`
- Số tệp payload: {{PAYLOAD_COUNT}}

## Kết quả kiểm thử

{{TEST_RESULTS}}

Log kiểm thử nằm trong cùng thư mục (`tests-server.log`, `tests-desktop.log`, `tests-native.log`).

## Gói phát hành

- Bộ cài: {{INSTALLER}}
- Bản portable: {{PORTABLE}}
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

{{PUBLIC_SERVICE}}

## Ký số

{{SIGNATURE}}

## Chưa được xác minh trong báo cáo này

- Chưa chạy cài đặt/gỡ cài đặt thật trên Windows nếu chưa có phê duyệt riêng của người vận hành.
- Chưa có máy chủ signaling HTTPS/WSS công cộng, DNS, chứng chỉ công cộng hoặc coturn thật.
- Chưa kiểm thử endpoint bootstrap và chữ ký trên hạ tầng thật.
- Chưa kiểm thử NAT khác nhau, TURN qua Internet thật, độ trễ/FPS/mất gói thực tế.
- Chưa ký số Authenticode và chưa kiểm định SmartScreen.

Không có tuyên bố sẵn sàng thương mại cho tới khi các mục trên được người vận hành
cấp quyền và kiểm chứng.
