# Preview.143 — Máy được điều khiển đặt Scale 125% trước khi kết nối

## Kết quả hiện có

Người dùng xác nhận Scale 125% (120 DPI) được đặt trước khi kết nối trên máy đích. Thử bổ sung 9 điểm bấm và nhả trên mỗi desktop vật lý 1920×1080, 2560×1440 và 3840×2160 với video 1600×900. Cả 27 trường hợp đều đạt qua bộ giả lập đầu vào. Bài thử cấp vùng vật lý cho Host, chưa kiểm tra Windows cấp vùng đó ra sao trên thiết bị thật.

Máy A chạy preview.138. Hai nhật ký Viewer ngày 15/12 có sự kiện gia hạn thành công. Lần mất báo hiệu lúc 18 giờ 22 thuộc tiến trình Host đang chờ. Chưa xác định được lần ngắt người dùng mô tả trong các nhật ký này. Máy A đã có nhận biết DPI theo màn hình khi kiểm tra. Chưa đo máy đích.

Engine cũ yêu cầu nhận biết DPI sau một số thao tác với cửa sổ và bỏ qua kết quả. Bản 143 khai báo PerMonitorV2 ngay trong manifest. Việc này loại bỏ phụ thuộc vào thứ tự khởi tạo. Chưa xác nhận lệnh cũ thất bại trên máy đích.

Chuột đi từ vùng video thực, qua tọa độ chuẩn hóa, sang vùng desktop vật lý rồi tới màn hình ảo Windows. Không nhân thêm 1,2 vào vị trí bấm. Trong mô hình chia trục thành 65.536 mức, công thức cũ lệch một pixel tại 7 trong 1.920 vị trí ngang và 3 trong 1.080 vị trí dọc. Công thức mới nhắm giữa pixel, không còn sai ở hai trục này trong mô phỏng. Đây chưa phải phép đo chuột thật và sai số đó không đủ giải thích mất toàn bộ thao tác.

## Khi tái hiện

1. Giữ nguyên máy A, mạng, độ phân giải và ứng dụng đích. Chạy cùng bản thử ở hai đầu. Ghi thời điểm bắt đầu và lúc mất thao tác. Không đổi Scale giữa phiên. So sánh hai lượt 100% và 125% khi có thể, đăng nhập lại Windows nếu được yêu cầu.
2. Trên máy đích mở Notepad thường. Thử thủ công bấm gần bốn góc và giữa, kéo chọn chữ, dùng phím mũi tên. So sánh một tab, chia đôi, rồi F11. Quan sát đồng hồ hoặc nội dung chuyển động để phân biệt mất hình và mất điều khiển. Chạy qua ít nhất hai lần gia hạn.
3. Lưu báo cáo ở cả hai đầu ngay sau lỗi. Ghép sự kiện theo thời điểm và phiên. systemDpi là DPI hệ thống, không xác định riêng DPI của màn hình phụ. physicalMatch so vùng desktop với chế độ hiển thị vật lý. Nếu thiếu trường này thì chưa so sánh được. Video mã hóa nhỏ hơn desktop vẫn có thể đúng.
4. Đối chiếu chênh lệch mouseApplied, keyApplied, inputDropped và releaseFailures giữa các mốc của cùng tiến trình Host. Đây là bộ đếm tổng hợp, không phải xác nhận ứng dụng đích đã nhận phím. Nếu hình chạy mà số thao tác không tăng, kiểm tra focus, quyền điều khiển và kênh nhập. Nếu cả hình và thao tác dừng, tìm sự kiện đầu tiên trước signal-lost, peer-lost hoặc local-suspend trên cả hai máy.

Trong transport.cpp, khi có sự kiện chờ mà kênh nhập không ghi được liên tục 500 ms, Viewer đánh dấu đường truyền hiện tại lỗi. Gửi thất bại hoặc Host không giải phóng được phím cũng có nhánh dừng đường truyền. Đây là cơ chế tránh kẹt phím, không đồng nghĩa phiên đã hết quyền. Không điều chỉnh các ngưỡng này trong bản sửa DPI.

## Kiểm tra chéo tỷ lệ hai máy

Mô phỏng 13 mức trên từng đầu gồm 100%, 110%, 120%, 125%, 150%, 175%, 200%, 225%, 250%, 275%, 300%, 350% và 400%. Quy đổi sang DPI nguyên gần nhất. Giữ kích thước vật lý của Host, thay đổi vị trí đích theo DPI và kích thước cửa sổ Viewer độc lập. Với 4 độ phân giải 1366×768, 1920×1080, 2560×1440, 3840×2160 và 9 điểm mỗi lượt, 6.084 lần bấm và nhả mô phỏng đều đạt trong giới hạn làm tròn. Kết quả không kiểm chứng thay đổi DPI giữa phiên, API Windows trên máy thật hay độ bền đường truyền.

## Phạm vi

338/338 bài ứng dụng và 15/15 bài native chọn lọc đạt, gồm 68.040 kiểm tra đầu vào mô phỏng. Ma trận DPI thay đổi kích thước cửa sổ Viewer và kiểm tra ánh xạ tới desktop vật lý giả lập. Cần thử riêng Host thật đặt 125%. Chưa thay đổi máy chủ 166.
