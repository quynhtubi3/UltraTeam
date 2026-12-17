# Kiểm thử chat trong phiên — thanh nhỏ gọn, source 2026-11-18

Từ preview.24, không còn ô tích quyền chat. Host tự bấm **Cho xem + nhắn tin**
hoặc **Điều khiển + nhắn tin**. Cả hai cấp quyền chat khi phiên đã xác thực và
kênh sẵn sàng; chỉ nút thứ hai cấp chuột/phím. Không có nhắn tin trước chấp thuận.
Thanh nhỏ: **‹** mở chat, **−** thu gọn; **× chỉ đóng chat về tab nhỏ, không ngắt
phiên**. Dùng nút **Ngắt phiên / Dừng chia sẻ** hoặc nút ngắt trong cửa sổ chính
để kết thúc. Không thay đổi server 166 cho phần giao diện này.

Đã tái sử dụng truyền file hiện có, không cần database. Luôn triển khai WPF/native
cùng bộ, giữ cấu hình WSS/TURN/quyền đang dùng. Đây là source work, chưa có bộ cài
mới cho thay đổi thanh chat. Kết quả và giới hạn: `artifacts/compact-chat-report.md`.

## Thanh chat nhiều máy

- Mặc định 290 × 380 DIP; kéo mép dưới để đổi chiều cao (335–600), kéo tiêu đề
  để đưa cửa sổ ra chỗ khác. Ưu tiên cạnh phải ngoài Viewer khi có chỗ; nếu hết
  chỗ sẽ chồng lên cạnh phải, không đổi kích thước video. Thu gọn còn 34 × 100 DIP.
- Chọn một hàng máy để chat riêng. Việc này không đổi tab video/quyền điều khiển.
- Chỉ chọn **Tất cả** khi muốn gửi văn bản riêng đến các kênh đã sẵn sàng. Không
  chuyển tiếp lịch sử riêng; xem ACK/thất bại theo từng người nhận. Không gửi file
  hàng loạt. Không tự gửi lại khi phiên/nonce thay đổi.
- Nhấn Enter để gửi; F1 mở chat trong ngữ cảnh cục bộ/chỉ xem. F1 trong vùng video
  đang điều khiển được giữ cho máy từ xa. Có thể mở chat bằng nút trên toolbar.
- Kẹp giấy → chọn file → xem tên/dung lượng → Xác nhận hoặc Hủy. Người nhận vẫn
  tự chọn thư mục và chấp thuận ghi đè; tệp thực thi có cảnh báo riêng.
- Lịch sử tin/file chung tối đa 200 mục theo thứ tự đến, chỉ trong bộ nhớ. Phiên
  cũ có tối đa 8 bản lịch sử chỉ đọc; không có đường dẫn cục bộ hoặc lệnh gửi/nhận.
  Các hàng chỉ đọc không được gửi. Đóng ứng dụng xóa các bản lịch sử này.
- Cuộn theo tin mới khi ở cuối; đang đọc tin cũ thì giữ vị trí, dùng **↓ Tin mới**.
  Trạng thái “Đã nhận”/✓✓ là ACK nhận tin, không phải xác nhận người dùng đã đọc.

## Kiểm tra tự động trên máy phát triển

Chạy trong thư mục repository, sau khi đã chuẩn bị dependency theo NETWORK_WINDOWS.md:

```powershell
& .\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 3
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

`chat_local_sctp` dùng hai PeerConnection libdatachannel thật trong một tiến trình,
ICE host candidates, DTLS kiểm tra fingerprint và SCTP reliable/ordered. Nó trao
SDP trong bộ nhớ với quyền fixture, không gọi Host approval hoặc SendInput, không
chụp desktop. Đây không phải bằng chứng hai máy vật lý hoặc Internet đã chạy.

Bộ desktop còn tự mở hai **ChatWindow** riêng trong fixture và một tiến trình
`3TView.ChatTests.exe --stdio-fixture`. Nó tự bấm Gửi bằng UI Automation, gọi
handler Enter, truyền văn bản tiếng Việt/emoji/xuống dòng qua DTLS/SCTP thật,
kiểm tra giới hạn và ngắt kênh. Không bấm Host approval, không chụp desktop,
không gọi SendInput. Chạy riêng bằng:

```powershell
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo --filter FullyQualifiedName~SharingWindowTests
```

Cần build native Release trước và chạy trong phiên Windows có giao diện. Các
cửa sổ fixture sẽ tự đóng. Đây là kiểm tra UI/model chat + native transport qua
pipe riêng cho test; chưa thay thế luồng owner IPC/quyền duyệt/video của sản phẩm.

## Thử bằng giao diện thật, cùng máy

```powershell
& .\.tools\dotnet10\dotnet.exe run --project tools/ThreeTView.ChatSmoke -c Release -- --launch-local
```

Công cụ tạo thư mục mới có ACL hạn chế dưới `artifacts/desktop/chat-manual-*`,
chứng chỉ localhost và hai hồ sơ riêng; chạy signaling loopback và hai tiến trình
WPF. CA chỉ được tin qua file, không cài vào Windows. Không đổi firewall, policy,
IIS, server 166 hay hồ sơ khách đang dùng. Không sao chép thư mục thử cho máy khác:
trong đó có credential/PFX thử riêng.

1. Đợi cả hai cửa sổ trực tuyến; ở một cửa sổ bấm **Sao chép ID + mật khẩu**.
2. Dán vào ô ID đối tác của cửa sổ kia. Không gửi các thông tin này vào chat hỗ trợ.
3. Trong hộp yêu cầu Host, tự bấm **Cho xem + nhắn tin**.
   Công cụ không thực hiện hành động chấp thuận này.
4. Xác nhận có desktop thật. Bấm tab **‹ / 3T** để mở chat.
5. Gửi tiếng Việt, dấu câu và emoji hai chiều; kiểm tra thứ tự, thông báo tin mới,
   gửi bằng Enter, giới hạn 2 KB UTF-8 và gửi nhanh. Tin bị từ chối phải giữ bản nháp.
6. Ngắt phiên. Bản nháp bị xóa, lịch sử cũ chỉ đọc trong bộ nhớ; không được
   gửi thêm. Tạo yêu cầu mới nhưng chưa chấp thuận: ô nhập và nút gửi phải bị khóa.
   Từ chối yêu cầu cũng không được mở chat. Không cấp điều khiển trong fixture này.
7. Thử lại có quyền chat, gián đoạn rồi phục hồi mạng: lịch sử cũ chỉ đọc riêng,
   không phát lại tin đang chờ, chỉ gửi khi peer mới đã được xác thực. Thu hồi phiên
   là kết thúc, không tự cấp phiên mới.
8. Đóng cả hai cửa sổ để dừng công cụ. Nó chỉ đóng các tiến trình mình đã mở;
   có giới hạn 15 phút cho lượt chẩn đoán. Giới hạn này không thay đổi sản phẩm.

## Hai máy và Internet

Chỉ thực hiện sau khi triển khai WPF/native cùng bản và signaling hỗ trợ chat từ
.18 theo quy trình có sao lưu. Giữ WSS, chain/hostname/pin, Host approval, quyền điều
khiển và cấu hình TURN hiện có. Lặp lại các bước 3–7 trên hai máy có người vận hành.
Thu kết quả riêng cho direct và relay, không gửi nội dung chat trong báo cáo lỗi.
Không đánh dấu PASS cho đến khi có xác nhận thật từ hai phía.

## Giới hạn và bước tiếp theo

- 2.048 byte UTF-8/tin; phía gửi tối đa 5 tin/giây; hàng đợi mỗi hướng 16 tin.
  Phía nhận cho phép burst 20 tin/giây; dữ liệu sai/replay hoặc tràn hàng đợi đóng
  phần chat, không tự nâng quyền hoặc tiêm input. Video vẫn dùng pipeline hiện có.
- Timeline tối đa 200 mục/kênh, 8 lịch sử phiên cũ và 50 tin gửi Tất cả trong RAM.
  Hàng đợi file tối đa 32 tệp. Không lưu lịch sử chat trong database,
  history.json hay support journal. Đây không phải cam kết xóa RAM vật lý hoặc
  loại nội dung khỏi crash dump/pagefile của hệ điều hành.
- “Đã gửi vào kênh” không có nghĩa là đã đến màn hình hoặc người nhận đã đọc.
  Không hỗ trợ tin offline, thông báo Windows toast hay khôi phục lịch sử.
- Chưa đo tác động chat lên FPS/độ trễ trong phiên desktop thật hoặc Internet.
- Gửi file đã có backpressure, SHA256, hủy và dọn tệp tạm theo protocol hiện có.
  Native đã qua file nhỏ hai chiều và 64 MiB qua SCTP cục bộ thật; contract test
  dùng bridge giả lập để kiểm tra hủy/stall. Chưa chứng minh các trường hợp này
  qua hai máy vật lý trong thanh chat mới.
