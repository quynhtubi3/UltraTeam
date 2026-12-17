# 3TViewer preview.114

## Máy khách

Cài preview.114 một lần bằng tài khoản Windows thường. Bản portable, phiên chẩn đoán và ứng dụng đang chạy với quyền quản trị không tự cập nhật. Khi rảnh, bản cài kiểm tra sau 20 giây rồi mỗi 6 giờ nếu đang ở bản mới nhất. Khi kiểm tra lỗi, ứng dụng thử lại sau 30 phút. Tải tệp sẽ tạm dừng nếu đang có phiên. Khi thoát bình thường và có bản mới đã xác minh, ứng dụng hỏi người dùng có muốn mở bộ cài. Chọn Có rồi hoàn tất trình cài thông thường.

## Máy phát hành

Giữ khóa phát hành tại %LOCALAPPDATA%\3TViewerPublisher\release-rsa.dpapi trên máy build. Khóa gắn với tài khoản Windows hiện tại qua DPAPI. Không đưa khóa vào bộ cài, vào Git hoặc lên máy 166. Bảo đảm có phương án khôi phục hồ sơ Windows và khóa trước khi thay máy. Mất khóa có thể khiến các bản cũ phải cập nhật thủ công để nhận khóa mới.

Sau khi kiểm thử và xác nhận đúng bộ cài, chạy scripts/Publish-DesktopFeed.ps1 với -Installer trỏ đến 3TViewer-Setup-previewNNN.exe và -OutputDirectory trỏ đến một thư mục phát hành mới. Chép thêm deploy/windows/Publish-ViewerUpdates.ps1 vào đó. Chỉ chuyển ba tệp trong thư mục này tới quản trị máy 166. Chữ ký RSA bảo vệ thông tin phiên bản, dung lượng và SHA-256 của bộ cài. Chữ ký này độc lập với Windows Authenticode.

## Máy 166

Giải nén vào thư mục riêng ngoài webroot. Chạy Publish-ViewerUpdates.ps1 để kiểm tra kế hoạch. Khi PLAN_OK, chọn lúc không có phiên quan trọng và chạy lại với -Apply, xác nhận bằng PUBLISH. Lần đầu công cụ thêm một quy tắc IIS cho hai đường dẫn tải tĩnh. Thay đổi web.config có thể làm gián đoạn kết nối. Giữ bản sao lưu được in ra. Các lần sau chỉ công bố tệp mới và thay latest.txt. Không đổi backend, TURN, quyền điều khiển hay thông tin đăng nhập.

Kiểm tra /health, /updates/latest.txt và tải thử /updates/3TViewer-Setup-previewNNN.exe trên https://3tview.ezsoft.vn. So SHA-256 với bản gốc. Nếu IIS từ chối phục vụ tệp, kiểm tra quy tắc, Static Content và quyền đọc. Không mở toàn bộ thư mục site. Thử từ một máy cài bản cũ hỗ trợ tính năng này trước khi phổ biến. Bản 113 chưa có trình kiểm tra.

## Phạm vi

Tệp cài không chạy trong các bài thử tự động. Cần kiểm thử trực tiếp IIS và đường nâng cấp giữa hai bản đã cài đặt. Giữ nguyên phiên bản ứng dụng nếu không xác minh được gói.
