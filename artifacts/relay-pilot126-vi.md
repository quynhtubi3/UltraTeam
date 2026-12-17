# Thử nghiệm đường truyền 3TViewer 126

## Phạm vi

Dùng máy chủ thử nghiệm 126 cùng ứng dụng Portable 125. Gói chuyển đổi chỉ dành cho máy chủ 113. Nếu đã đổi phiên bản máy chủ, dừng để kiểm tra lại cấu hình và đường dẫn đang dùng.

Khi có khả năng cần đổi TURN, máy chủ bắt đầu chuẩn bị trong 50 giây cuối của thời hạn quyền hiện tại. Máy chủ lần lượt xin hai bộ thông tin, giữ trong bộ nhớ của phiên và chỉ dùng một lần khi cả hai đầu xác thực lại. Công việc chạy riêng, tối đa một phiên mỗi lượt, nên khi nhiều phiên đến hạn cùng lúc vẫn có thể phải xin TURN theo cách cũ. Cấu hình mặc định 0 không chạy bước chuẩn bị. Cơ chế thử yêu cầu thời hạn TURN dài hơn thời hạn quyền ít nhất 120 giây.

Nếu xin thiếu một bộ, về muộn hoặc không đủ thời hạn, máy chủ dùng quy trình cấp thông thường. Nếu phiên kết thúc, kết quả muộn bị bỏ. Giai đoạn này vẫn phải tạm dừng để tạo lại kết nối ICE. Chưa có đường truyền dự phòng chạy song song.

Preview.122 ghi tuổi đường truyền, thời gian còn quyền phiên và thời gian TURN ước tính. Preview.126 gồm các thay đổi này và hỗ trợ cấu hình cloudflareTurn.renewableCredentialSeconds. Giá trị mặc định 0 giữ hành vi cũ. Gói thử dùng 21600 giây khi hai đầu hỗ trợ gia hạn tại chỗ và phiên được phép gia hạn. Nếu người dùng thu hồi quyền hoặc phiên hết hạn, thông tin TURN còn hiệu lực cũng không cấp quyền điều khiển. Thời gian dài hơn làm tăng khoảng thời gian có thể dùng thông tin TURN nếu bị lộ.

Nhật ký transport-timing chỉ ghi số liệu và nhãn đã định trước. turnEstimateMs được tính từ thời hạn dự kiến của máy chủ tại lúc phê duyệt rồi trừ thời gian cục bộ. Có sai số do truyền tin và xác nhận quyền. Thiếu trường này nghĩa là chưa có giá trị. Giá trị âm không chứng minh dịch vụ TURN từ chối Refresh. Chỉ phân tích TURN khi đường truyền thực tế là relay.

## Cách đọc kết quả

Mỗi phiên có tối đa hai lượt thử phục hồi do đứng hình trong 60 giây trượt. Giữa hai lượt, máy xem phải thực sự trình bày được hình mới. Hình nền đứng yên không tự kích hoạt cơ chế này. Bộ đếm không cấp thêm thời gian truy cập. Lỗi liên tiếp vượt giới hạn vẫn có thể kết thúc phiên.
 
| Dấu hiệu | Cách đối chiếu |
| --- | --- |
| first-presentation và input-ready | Đo riêng lúc có hình và lúc máy xem sẵn sàng gửi thao tác. Đo thêm phản hồi thực tế bằng thao tác thủ công trên đúng tab. |
| rtpGapMs và presentationGapMs | Tuổi gói video và tuổi hình hiển thị gần nhất tại mốc ghi. Nếu nguồn vẫn phát và gói vẫn đến nhưng hình đứng, kiểm tra hàng đợi, giải mã và hiển thị. |
| stall-limit | Đã chạm giới hạn phục hồi đứng hình. Đối chiếu log máy phát cùng thời điểm. |
| host-request hoặc viewer-request | Đầu nào yêu cầu tạm dừng trước. Đọc thêm local-suspend ở đầu này. |
| host-signal-lost hoặc viewer-signal-lost | Máy chủ thấy mất kênh báo hiệu bên nào trước. Kiểm tra cả IIS và mạng của đầu đó. |
| relay-cancelled hoặc relay-rotation | Phân biệt hủy cấp TURN với đổi thông tin TURN theo lịch. |
| renewal-proof-timeout hoặc renewal-reconnect | Kiểm tra xác nhận gia hạn của hai đầu và khả năng giữ kênh. |

Máy chủ ghi sự kiện đầu tiên mà nó xử lý. Chưa thể kết luận nguyên nhân gốc chỉ từ một mã. Máy chủ cũ có thể thiếu mã này.

## Kiểm tra trước khi triển khai

Gói máy chủ dành cho backend preview.113, cổng loopback 18081 và phiên tự gia hạn mỗi 600 giây. Xác nhận thư mục đích chưa tồn tại và kiểm tra mã SHA-256 trước khi giải nén trên 166.

~~~powershell
& {
    $ErrorActionPreference = 'Stop'
    $zip = 'C:\3TViewer-Server166-preview126.zip'
    $dest = 'C:\3TView-Server166-preview126'
    $hash = '6380DBFEDDF2D9717B191C0CCFE7524FEC3347A610E4F6E4CCB2826BC4C6451E'
    if ((Get-FileHash -LiteralPath $zip).Hash -ne $hash) { throw 'Sai goi' }
    if (Test-Path -LiteralPath $dest) { throw 'Thu muc da ton tai' }
    Expand-Archive -LiteralPath $zip -DestinationPath $dest
    & (Join-Path $dest '1-KIEM-TRA.cmd')
}
~~~

Chỉ bước kiểm tra trên có thể thực hiện khi đang có người dùng. Bước 2-CAP-NHAT.cmd sẽ ngắt tất cả phiên trên backend này. Chỉ chạy khi đã duyệt kế hoạch, sẵn sàng bảo trì và có đường truy cập quản trị độc lập. Bước áp dụng tạo bản sao cấu hình riêng trong thư mục bảo vệ, kiểm tra trước khi dừng tiến trình cũ và sao lưu trạng thái đã dừng. Khi khởi động bằng cấu hình gốc, tùy chọn thử nghiệm 6 giờ sẽ không còn. Giữ đường dẫn PILOT_CONFIG và BACKUP tại máy chủ. Không gửi cấu hình, mã PIN, khóa hoặc token. Nếu khởi động thất bại, kiểm tra log tại máy chủ và đối chiếu trạng thái với bản sao lưu trước khi cân nhắc quay về bản cũ.

## Đo trên máy thật

1. Trên A, C và D, đóng ứng dụng khi không còn phiên cần giữ. Giải nén bản portable vào thư mục riêng. Chạy 3TView.exe trên A. Người vận hành C và D chủ động mở chế độ nhận hỗ trợ bằng lối tắt nhắm tới 3TView.exe của bản thử với tham số --receive-support. Kiểm tra phiên bản 125 ở cả ba máy.
2. Trước khi chuyển backend, đo đối chứng A → C và A → C, D trên cùng mạng, cùng nội dung trong 35 phút mỗi lượt. Bản máy chủ cũ chưa cung cấp thời hạn TURN. Sau khi triển khai kiểm tra /health và /ready, xác minh phiên bản, chạy lại cùng điều kiện rồi thử 90 phút. Kiểm tra loại đường thực tế từng lượt.
3. Ghi mốc đầu tiên có hình, mỗi lần renewed, suspended, peer-lost, signal-lost, resume và connected. Theo dõi số khung hình trình bày, RTT và mất gói trong media.csv. Đối chiếu log cả hai đầu. Kiểm tra riêng D mất mạng 5, 15, 25 và 60 giây trong khi C đang hoạt động. Không gộp mất mạng chủ đích với lỗi tự phát.
4. Nếu ổn định, thử ít nhất 6 giờ 15 phút để đi qua lần thay TURN bắt buộc. Bản 126 dùng cơ chế tạm dừng và phục hồi có xác thực ở mốc này, có thể khựng hình. Mục tiêu tiếp theo là chuẩn bị đường mới trước khi bỏ đường cũ. Nếu lỗi lặp lại trước mốc 6 giờ, kiểm tra trạng thái ICE, mạng hai đầu và signaling trước khi thay đổi TTL thêm.

## Tiêu chí quyết định

Giữ riêng số lần tạm dừng, số lần tự hồi có hình, thời gian mất hình và số lần phải mở lại phiên. So sánh từng tuyến trực tiếp hoặc relay với cùng số phiên, thời lượng và nội dung. Dừng mở rộng nếu C bị ảnh hưởng khi D rớt mạng, có phiên tự kết thúc, điều khiển sai máy, hoặc sau thu hồi quyền vẫn nối lại được. Lưu báo cáo lỗi ở cả hai đầu ngay khi phát sinh.

## Bằng chứng cục bộ

296 bài máy chủ đạt trong build/126-server.log. Đồng hồ mô phỏng đi qua 36 lượt gia hạn tại chỗ rồi chuyển sang lần thứ 37. Khi đã chuẩn bị xong, số lần gọi bộ cấp thử nghiệm trong lúc nối lại giảm từ 2 xuống 0. Tổng số lần gọi trong trường hợp thành công vẫn là 4 tính từ lúc mở phiên. Trường hợp chuẩn bị lỗi có thể phát sinh thêm lần gọi. Các lượt thử còn bao gồm cấp thiếu, phản hồi muộn và ngắt phiên khi đang chuẩn bị. Chưa đo trên Cloudflare thật hoặc xác nhận độ gián đoạn thực tế.
