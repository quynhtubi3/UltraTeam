# Triển khai hỗ trợ trực tuyến 3TViewer

Triển khai theo thứ tự SQL → 166 → web 3TCloud → plugin trên máy nhân viên và khách. Dùng cùng đợt phát hành vì tham số ShowOnlineSupport đã đổi. Thử trên môi trường kiểm thử trước. Các gói không bao gồm mật khẩu SQL hay khóa ký. Không gửi các giá trị đó qua chat hoặc chụp màn hình.

## 1. Chuẩn bị trên SQL và máy 166

1. Giải nén 3TViewer-Desk166.zip thành C:\3TViewer-Desk166. Giữ nguyên thư mục bản cũ và các tệp private để có thể khôi phục.
2. Trong SSMS, chọn đúng database eZSupport, chạy SupportHistory.sql. Tài khoản dịch vụ cần SELECT trên dbo.Users và SELECT, INSERT, UPDATE trên dbo.ThreeTSupportHistory. Script chỉ tạo bảng mới nếu bảng chưa có. Không chạy trên master.
3. Sao lưu C:\3TView-IIS443\private\support-settings.json vào cùng thư mục private có phân quyền. Giữ nguyên ConnectionStrings.DefaultConnection đang chạy. Nếu mật khẩu đã từng lộ, thay mật khẩu và cập nhật các dịch vụ dùng chung.
4. Tạo khóa ngẫu nhiên một lần trong PowerShell trên máy quản trị riêng. Lưu kết quả trong kho bí mật nội bộ. Dùng cùng giá trị cho web và 166. Không đưa khóa vào plugin, mã JS hoặc wwwroot.

~~~powershell
$b = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($b) } finally { $rng.Dispose() }
[Convert]::ToBase64String($b)
~~~

Thêm thuộc tính dưới đây ở cấp gốc trong support-settings.json và cấu hình phía máy chủ của s3t.cloud. Đặt dấu phẩy giữa hai thuộc tính, giữ nguyên các mục khác và thay giá trị mẫu bằng kết quả vừa tạo.

~~~json
"SupportDesk": {
  "SigningKey": "THAY_BANG_KHOA_BASE64"
}
~~~

Trên web có thể dùng biến môi trường SupportDesk__SigningKey của IIS thay cho khóa trong JSON. Tệp private trên 166 được đọc trực tiếp nên cần có khóa trong tệp. Đồng bộ giờ hai máy.

**Đổi nơi lưu lịch sử**. Mặc định dùng DefaultConnection. Có thể thêm ConnectionStrings.SupportHistory trên 166 để trỏ tới SQL Server khác đã chạy cùng script. Hoặc thêm thuộc tính Folder trong SupportDesk trên 166, ví dụ "Folder": "C:\\3TView-IIS443\\private\\history". Khi đó lịch sử lưu từng JSON riêng trong thư mục có quyền ghi, ưu tiên hơn SQL. Không dùng thư mục web. Đăng nhập nhân viên vẫn dùng dbo.Users của DefaultConnection. Không có tự chuyển dữ liệu cũ khi đổi kho. Muốn dùng loại DB khác, triển khai IDeskStore trong server.

## 2. Chuyển backend qua RDP

Mở PowerShell quản trị trên 166. Ưu tiên đọc đường dẫn cấu hình từ lần chuyển Staff trước. Nếu không có hồ sơ, kiểm tra lại đường dẫn NOVA_SIGNAL_CONFIG thực tế trước khi dùng đường dẫn routes149 bên dưới.

~~~powershell
Set-Location C:\3TViewer-Desk166
$privateDir = 'C:\3TView-IIS443\private'
$record = Join-Path $privateDir 'staff166-switch.json'
if (Test-Path -LiteralPath $record) {
    $cfg = (Get-Content -LiteralPath $record -Raw | ConvertFrom-Json).config
} else {
    $cfg = Join-Path $privateDir 'routes149-dc7867aa24804e02bd01c8cfeb472cc1.json'
}
$cfg
.\Desk166.ps1 -Action Plan -Config $cfg
~~~

Cần thấy CONFIG_VALID, SUPPORT_DESK_OK và PLAN_OK. Nếu có lỗi thì dừng tại đây. Kiểm tra tên cột IsAdmin, quyền bảng, cấu hình và giá trị khóa. Plan kiểm tra cấu trúc và quyền SQL, không ghi phiên thử vào SQL. Với Folder, Plan kiểm tra quyền tạo tệp tạm. Script dành cho tiến trình độc lập trên 127.0.0.1:18081 như bản Staff. Không dùng nếu backend đã chuyển sang Windows Service.

Hẹn thời gian bảo trì. Yêu cầu thoát 3TViewer, đăng xuất plugin và đóng các cửa sổ hỗ trợ. Kiểm tra không còn phiên chat đang xử lý. Chỉ chạy Apply khi peers bằng 0. Gõ Apply khi được hỏi.

~~~powershell
Invoke-RestMethod http://127.0.0.1:18081/ready
.\Desk166.ps1 -Action Apply -Config $cfg
.\Desk166.ps1 -Action Verify
Invoke-RestMethod http://127.0.0.1:18081/health
~~~

Kết quả mong đợi là LOCAL_AND_PUBLIC_DESK_OK, supportPresence = 1 và supportDesk = 1. Script lưu desk166-switch.json riêng. Không ghi đè hồ sơ Staff. Giữ C:\3TViewer-Desk166 cố định. Nếu có tác vụ khởi động bản cũ, cập nhật tác vụ đó để gọi Desk166.ps1 -Action Start khi cổng trống. Script không tự cài Windows Service hoặc sửa tác vụ khởi động.

## 3. Web và plugin

- Sao lưu website và cấu hình IIS. 3TCloud-Desk-Web.zip là bản vá web Release x64 netcoreapp3.1 từ source hiện tại, chỉ dùng cho website cùng phiên bản mã nguồn và phụ thuộc. Dừng app pool, giải nén chép đúng cấu trúc vào thư mục website, cấu hình khóa ký như bước 1, chạy lại app pool. Không chép appsettings.json của máy phát triển. Nếu website khác phiên bản, hợp nhất HomeController.cs, _LayoutCloud.cshtml, public.js và menu.bar.css rồi publish lại từ nhánh web đang dùng.
- Đóng plugin ở khay hệ thống và 3TViewer, cài 3TCloud-Plugin-Desk-Setup-x64.exe trên máy nhân viên lẫn khách. Mở plugin và tải lại web bằng Ctrl+F5. Khách không cần tài khoản nhân viên. Các origin được phép trong Startup.CloudOrigins gồm https://3tcloud.vn, https://3ts.net.vn, https://3ts.net.vn:5004, https://vdev.sapiai.com và https://localhost:44360.
- Nếu không mở được danh sách, kiểm tra trạng thái HTTP của /support/customer-ticket khi đã đăng nhập. HTTP 503 thường do chưa đặt khóa. Không gửi nội dung phản hồi chứa vé. Nếu server từ chối vé, kiểm tra khóa, giờ máy và phiên đăng nhập. Vé khách có hiệu lực 4 giờ. Đóng cửa sổ hỗ trợ khi đổi người dùng trên máy chung.

## 4. Kiểm thử với hai máy

1. Đăng nhập nhân viên A và quản trị B. Chỉ B có menu Danh sách hỗ trợ viên đang hoạt động. Đồng hồ cập nhật mỗi giây, dữ liệu làm mới khoảng 3 giây. Plugin gửi ping định kỳ, sau 45 giây không nhận ping server loại phiên khỏi danh sách online.
2. Trên 3TCloud chọn Yêu cầu hỗ trợ. Nhấn số sao hoặc Xem đánh giá, thử lọc theo sao, ngày, nội dung, có bình luận và thứ tự. Điểm trung bình tính trên toàn bộ đánh giá. Form lọc 500 đánh giá gần nhất.
3. Với Queue166, chọn A để gửi đích danh hoặc giữ Gửi cho tất cả hỗ trợ viên để tạo một yêu cầu chung. Khi không có người trực tuyến, khách chưa gửi được. Dùng hai tài khoản khách khác nhau để thử cả hai loại. Chỉ A thấy yêu cầu đích danh. A và B cùng thấy yêu cầu chung. Đích danh xếp trước chung, trong mỗi nhóm yêu cầu cũ nhất đứng đầu.
4. A mở Danh sách yêu cầu hỗ trợ, đối chiếu loại, tài khoản, người yêu cầu, nội dung và phút chờ. Khi A từ chối yêu cầu chung, B vẫn nhận được. Lý do được lưu riêng trong Payload.Declines. Nếu A và B cùng nhận một yêu cầu chung khác thì chỉ một người thành công. Bấm Tiếp nhận hỗ trợ, chat hai chiều, kiểm tra B thấy khách và đồng hồ. Mỗi nhân viên xử lý một phiên một lúc.
5. Thử từ chối Chia sẻ màn hình trước. Lần tiếp theo chỉ đồng ý trên máy thử khi đã hiểu quyền xem và điều khiển. Sau khi đồng ý, 3TViewer bật nhận bằng PIN cho cửa sổ đó, lấy ID/PIN tạm rồi chuyển gói mã hóa qua 166 cho bên đã yêu cầu. Bản tin trả lời có hạn 20 giây, yêu cầu chia sẻ có hạn 90 giây. Đóng cửa sổ chia sẻ để dừng xem. Dùng Kết thúc hỗ trợ để kết thúc nghiệp vụ. Không lưu PIN vào bảng lịch sử.
6. Khách chấm 1–5 sao, có thể bình luận. Kiểm tra sau khi tải lại danh sách. Đóng form chat không tự kết thúc yêu cầu. Nếu mất mạng, mở lại đúng tài khoản để tiếp tục hoặc kết thúc. Thời lượng tính từ tiếp nhận đến khi bấm kết thúc, bao gồm thời gian gián đoạn. Tin nhắn giữ tối đa 200 dòng trong bộ nhớ phiên và không lưu sau khi kết thúc hoặc khởi động lại server.
7. Kiểm tra SQL khi dùng kho SQL. Payload chứa tài khoản, tên, mô tả, IP do backend nhận, máy và thời điểm. Phân quyền phù hợp vì có dữ liệu khách hàng. Bình luận đánh giá có thể được khách khác đọc nên tránh thông tin nhạy cảm.

~~~sql
SELECT TOP (20) RequestId, StaffId, RequestedUtc, StartedUtc, EndedUtc,
       DurationSeconds, Stars, Comment
FROM dbo.ThreeTSupportHistory
ORDER BY RequestedUtc DESC;
~~~

## 5. Khôi phục

Đóng các kết nối và phiên hỗ trợ. Từ C:\3TViewer-Desk166 chạy .\Desk166.ps1 -Action Rollback và xác nhận Rollback. Kiểm tra lại /ready. Khôi phục website, cấu hình riêng, tác vụ khởi động và plugin trước đó cùng đợt. Giữ bảng lịch sử. Nếu Apply thất bại và script đã khởi động bản cũ, kiểm tra đường dẫn tiến trình và hồ sơ desk166-switch.json trước khi thử lại. Không xóa hồ sơ đang dùng.
