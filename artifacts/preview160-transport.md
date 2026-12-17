# 3TViewer preview.160 — Kiểm tra kết nối cục bộ

Luồng H.264 tổng hợp chạy trên cùng máy. Mỗi lượt bốn luồng ngắt một đường truyền trong khi ba luồng độc lập tiếp tục phát. Các điểm chuyển đường truyền được tạo trong bài thử. Bài này không chạy qua máy 166, không đo độ trễ chuột đến màn hình và không xác nhận tốc độ qua Internet.

| Kịch bản | Khung nhận đủ ở các luồng còn lại | FPS thấp nhất | P95 truyền cao nhất (ms) | P95 khoảng cách khung cao nhất (ms) | Khoảng cách tối đa (ms) | Số lần vượt 100 ms | Hình đầu tiên từ lúc ngắt (ms) |
|---|---:|---:|---:|---:|---:|---:|---:|
| chain | 445 | 29.98 | 1.60 | 47.32 | 87.16 | 0 | 5055 |
| quad-rotate | 1310 | 29.99 | 2.87 | 47.60 | 65.03 | 0 | 4297 |
| quad-gap-2 | 1296 | 29.98 | 2.54 | 47.86 | 49.75 | 0 | Giữ kết nối |
| quad-gap-5 | 2079 | 29.98 | 2.64 | 47.99 | 92.44 | 0 | 5844 |
| quad-gap-15 | 2978 | 29.99 | 2.69 | 48.00 | 69.22 | 0 | 15847 |
| quad-gap-25 | 3876 | 29.99 | 2.29 | 47.62 | 72.49 | 0 | 25837 |
| quad-gap-60 | 7027 | 30.00 | 2.01 | 47.42 | 75.59 | 0 | 60844 |

P95 được tính riêng cho từng luồng rồi lấy giá trị lớn nhất trong lượt. Thời gian truyền bắt đầu ở lệnh gửi khung và kết thúc khi bên nhận kiểm tra đủ dữ liệu. Các lượt quad-gap từ 5 giây trở lên chờ đến lúc mạng mô phỏng trở lại rồi mở cặp kết nối thay thế, chưa bao gồm thời gian xác thực lại qua máy chủ thật.

## Phạm vi sửa và kiểm thử

- Khi kết nối lại trước lần gia hạn đầu, cho thử lại một lần trong cùng kỳ quyền nếu đã có hình trước đó và không nhận được gói RTP nào trong 15 giây. Không thử lại khi bị thu hồi quyền, đã hết hạn hoặc người dùng đã ngắt.
- Khi đã đủ điều kiện thử đường thay thế và vẫn đang kiểm tra ICE, giữ mốc 12 giây chờ yên. Nếu địa chỉ kết nối mới liên tục đến, giới hạn giai đoạn đó ở 18 giây. Không thay đổi thời hạn phiên.
- Kịch bản chain đóng cặp trực tiếp rồi thử UDP và chuyển tiếp TLS mô phỏng. Kịch bản quad-rotate chặn TLS để thử một đường UDP khác. Không xác nhận chuyển liền mạch trên một phiên Internet thực.
- Kiểm thử đạt 362 bài ứng dụng, 15 bài native, 112 bài máy chủ được chọn. Nhật ký ở build/ui-160.log, build/ct160.log, build/lease160final.log và build/matrix160.log.
- Chạy lại bài đo sau khi biên dịch bằng scripts/transport-matrix.ps1.

## Gia hạn và giới hạn

150 chu kỳ với thời hạn mỗi lượt 600 giây, đồng hồ mô phỏng tiến 582 giây mỗi chu kỳ. Tổng cộng 24 giờ 15 phút mô phỏng. Bài riêng chạy khoảng 105 giây thực kiểm tra hai lần gia hạn khi bị gián đoạn. Máy chủ chấp nhận khôi phục ở 89 giây trong bài kiểm tra còn quyền và từ chối ở 90 giây. Quyền hết hạn hoặc bị thu hồi dừng khôi phục.

## Kiểm tra tiếp trên máy thật

Dùng bản 160 trên A, C, D. Mở A → C và A → D, kiểm tra đường trực tiếp và chuyển tiếp. Chỉ ngắt mạng D trong 5, 15, 25, 60 giây, theo dõi C, kiểm tra tab D, chat và điều khiển khi mạng trở lại. Đo riêng độ trễ từ thao tác tới hiển thị và theo dõi qua nhiều lần gia hạn.
