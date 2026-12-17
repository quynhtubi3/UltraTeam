# Thử nghiệm đường truyền 3TViewer 123

## Phạm vi

Preview.122 ghi tuổi đường truyền, thời gian còn quyền phiên và thời gian TURN ước tính. Preview.123 gồm các thay đổi này và hỗ trợ cấu hình cloudflareTurn.renewableCredentialSeconds. Giá trị mặc định 0 giữ hành vi cũ. Gói thử dùng 21600 giây khi hai đầu hỗ trợ gia hạn tại chỗ và phiên được phép gia hạn. Nếu người dùng thu hồi quyền hoặc phiên hết hạn, thông tin TURN còn hiệu lực cũng không cấp quyền điều khiển. Thời gian dài hơn làm tăng khoảng thời gian có thể dùng thông tin TURN nếu bị lộ.

Nhật ký transport-timing chỉ ghi số liệu và nhãn đã định trước. turnEstimateMs được tính từ thời hạn dự kiến của máy chủ tại lúc phê duyệt rồi trừ thời gian cục bộ. Có sai số do truyền tin và xác nhận quyền. Thiếu trường này nghĩa là chưa có giá trị. Giá trị âm không chứng minh dịch vụ TURN từ chối Refresh. Chỉ phân tích TURN khi đường truyền thực tế là relay.

## Kiểm tra trước khi triển khai

Gói máy chủ dành cho backend preview.113, cổng loopback 18081 và phiên tự gia hạn mỗi 600 giây. Xác nhận thư mục đích chưa tồn tại và kiểm tra mã SHA-256 trước khi giải nén trên 166.

~~~powershell
& {
    $ErrorActionPreference = 'Stop'
    $zip = 'C:\3TViewer-Server166-preview123.zip'
    $dest = 'C:\3TView-Server166-preview123'
    $hash = '0453F54F00498654D1DE23ADDA9721754174A3987A84ACD17048FB2CCD1B47E3'
    if ((Get-FileHash -LiteralPath $zip).Hash -ne $hash) { throw 'Sai goi' }
    if (Test-Path -LiteralPath $dest) { throw 'Thu muc da ton tai' }
    Expand-Archive -LiteralPath $zip -DestinationPath $dest
    & (Join-Path $dest '1-KIEM-TRA.cmd')
}
~~~

Chỉ bước kiểm tra trên có thể thực hiện khi đang có người dùng. Bước 2-CAP-NHAT.cmd sẽ ngắt tất cả phiên trên backend này. Chỉ chạy khi đã duyệt kế hoạch, sẵn sàng bảo trì và có đường truy cập quản trị độc lập. Bước áp dụng tạo bản sao cấu hình riêng trong thư mục bảo vệ, kiểm tra trước khi dừng tiến trình cũ và sao lưu trạng thái đã dừng. Khi khởi động bằng cấu hình gốc, tùy chọn thử nghiệm 6 giờ sẽ không còn. Giữ đường dẫn PILOT_CONFIG và BACKUP tại máy chủ. Không gửi cấu hình, mã PIN, khóa hoặc token. Nếu khởi động thất bại, kiểm tra log tại máy chủ và đối chiếu trạng thái với bản sao lưu trước khi cân nhắc quay về bản cũ.

## Đo trên máy thật

1. Trên A, C và D, đóng ứng dụng khi không còn phiên cần giữ. Giải nén bản portable vào thư mục riêng. Chạy 3TView.exe trên A. Người vận hành C và D chủ động mở chế độ nhận hỗ trợ bằng lối tắt nhắm tới 3TView.exe của bản thử với tham số --receive-support. Kiểm tra phiên bản 123 ở cả ba máy.
2. Trước khi chuyển backend, đo đối chứng A → C và A → C, D trên cùng mạng, cùng nội dung trong 35 phút mỗi lượt. Bản máy chủ cũ chưa cung cấp thời hạn TURN. Sau khi triển khai kiểm tra /health và /ready, xác minh phiên bản, chạy lại cùng điều kiện rồi thử 90 phút. Kiểm tra loại đường thực tế từng lượt.
3. Ghi mốc đầu tiên có hình, mỗi lần renewed, suspended, peer-lost, signal-lost, resume và connected. Theo dõi số khung hình trình bày, RTT và mất gói trong media.csv. Đối chiếu log cả hai đầu. Kiểm tra riêng D mất mạng 5, 15, 25 và 60 giây trong khi C đang hoạt động. Không gộp mất mạng chủ đích với lỗi tự phát.
4. Nếu ổn định, thử ít nhất 6 giờ 15 phút để đi qua lần thay TURN bắt buộc. Bản 123 dùng cơ chế tạm dừng và phục hồi có xác thực ở mốc này, có thể khựng hình. Mục tiêu tiếp theo là chuẩn bị đường mới trước khi bỏ đường cũ. Nếu lỗi lặp lại trước mốc 6 giờ, kiểm tra trạng thái ICE, mạng hai đầu và signaling trước khi thay đổi TTL thêm.

## Bằng chứng cục bộ

Các tệp build/123-server.log, build/123-server-native.log, build/123-desktop.log và build/package123-ctest.log lần lượt ghi 280, 8, 50 và 24 bài đạt. Không chạy native_gpu_resources. Kiểm thử đồng hồ mô phỏng gia hạn sau mỗi 570 giây, 36 lần giữ kênh rồi lần 37 lấy thông tin mới sau khi hai đầu xác thực. Chưa xác nhận thời gian cấp TURN thực tế của nhà cung cấp, đường truyền Internet hoặc thời gian gián đoạn trên máy thật.
