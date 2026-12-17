# Cập nhật 3TViewer trên máy 166

Bản này dùng chung ThreeTView.Signaling và WSS /ws qua IIS. Không cần cổng mới, sửa IIS, tạo bảng hoặc khởi động s3t.support. Máy 166 cần truy cập được SQL Server của s3t.support. Danh sách nằm trong RAM của **một** tiến trình signaling. Khi backend khởi động lại, nhân viên phải đăng nhập lại.

## 1. Chuẩn bị qua RDP

Chọn giờ bảo trì. Giữ nguyên bản server đang chạy, cấu hình, thư mục state, khóa và chứng chỉ. Sao lưu cấu hình và state theo quy trình hiện tại. Không ghi đè thư mục server cũ. Chép ZIP server vào C:\Temp và mở **Windows PowerShell 64-bit với quyền Administrator** bằng đúng tài khoản đang chạy backend.

```powershell
Expand-Archive -LiteralPath C:\Temp\3TViewer-Server166-Staff.zip -DestinationPath C:\3TViewer-Staff166
Set-Location C:\3TViewer-Staff166
$private = 'C:\3TView-IIS443\private'
Get-NetTCPConnection -LocalPort 18081 -State Listen | Select-Object LocalAddress,OwningProcess
Get-ChildItem $private -Recurse -File -Filter '*cloudflare*.json' | Select-Object FullName
Invoke-RestMethod http://127.0.0.1:18081/ready
```

Xác nhận đích là listener 127.0.0.1:18081. Lấy **đúng đường dẫn NOVA_SIGNAL_CONFIG của tiến trình hiện tại** từ lệnh khởi chạy hoặc bản ghi vận hành. Có thể xem tab Environment của tiến trình ThreeTView.Signaling.exe trong Process Explorer. Không tự chọn file mới nhất. Bản preview.129 từng dùng trial-cloudflare.json bên trong thư mục before-preview129-... thay cho backend-cloudflare.json. Không đăng toàn bộ biến môi trường lên chat. Script dành cho backend chạy trực tiếp, có backend.pid và thư mục private được bảo vệ. Nếu backend là Windows Service, dùng trình quản lý dịch vụ thay vì script chuyển tiến trình.

## 2. Tạo cấu hình SQL riêng

Tạo C:\3TView-IIS443\private\support-settings.json trong thư mục ACL giới hạn. Chỉ đưa khóa ConnectionStrings.DefaultConnection từ s3t.support vào file mới. Không thay file NOVA_SIGNAL_CONFIG. Mẫu dưới đây cần được điền bằng cấu hình thực tế tại máy 166.

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=TEN_DNS_SQL;Database=TEN_DB;Integrated Security=True;Encrypt=True;TrustServerCertificate=False"
  }
}
```

Dùng tài khoản SQL hoặc tài khoản Windows chỉ có quyền SELECT trên các cột UserID, Username, Fullname, IsBanned, Password của dbo.Users. Không chép cấu hình thật vào thư mục web, app, gói ZIP hoặc máy khách. Microsoft.Data.SqlClient mặc định kiểm tra chứng chỉ SQL. Nếu gặp -2146893019, kiểm tra chuỗi CA và tên DNS trong chứng chỉ, nhờ quản trị SQL cung cấp chuỗi chứng chỉ đáng tin cậy. Không bỏ qua xác minh TLS. Chạy lại Plan đến khi có SUPPORT_SQL_OK.

## 3. Kiểm tra, chuyển và xác nhận

Thay giá trị $cfg bằng đường dẫn đã xác minh ở bước 1. Chạy từng lệnh trong cùng cửa sổ. Plan chỉ kiểm tra. Nếu PowerShell chặn file tải xuống, đối chiếu SHA256 trước, kiểm tra nội dung và dùng Unblock-File riêng cho Staff166.ps1 theo chính sách máy.

```powershell
$cfg = Read-Host 'Duong dan NOVA_SIGNAL_CONFIG dang dung'
.\Staff166.ps1 -Action Plan -Config $cfg
```

Chỉ tiếp tục khi CONFIG_VALID, SUPPORT_SQL_OK, PLAN_OK, đường dẫn backend đúng. Đóng các client 3TViewer đang kết nối, kể cả máy chỉ chờ nhận hỗ trợ, đến khi /ready trả peers bằng 0. Apply yêu cầu gõ Apply để xác nhận gián đoạn ngắn. Script kiểm tra PID trước khi dừng, lưu đường dẫn cũ vào private\staff166-switch.json, giữ nguyên state và dùng lại cấu hình hiện tại. Nó thử chạy lại EXE cũ khi bản mới không khởi động được. Không khôi phục state cũ sau khi đã cấp phiên mới.

```powershell
.\Staff166.ps1 -Action Apply -Config $cfg
.\Staff166.ps1 -Action Verify
Invoke-RestMethod https://3tview.ezsoft.vn/health
```

Kết quả mong đợi là LOCAL_AND_PUBLIC_STAFF_OK và supportPresence bằng 1. Health chỉ cho biết giao thức đã bật. Phải kiểm tra đăng nhập thật để xác nhận SQL. Script chạy tiến trình nền trong phiên Windows hiện tại. Không tạo Windows Service hoặc tác vụ tự khởi động. Ngắt kết nối RDP, tránh Sign out khi chưa cấu hình cơ chế duy trì tiến trình. Cập nhật lệnh khởi động hiện có để đặt NOVA_SIGNAL_CONFIG=$cfg, NOVA_SUPPORT_CONFIG=C:\3TView-IIS443\private\support-settings.json và chạy C:\3TViewer-Staff166\app\ThreeTView.Signaling.exe. Sau khi reboot, nếu không có listener và đã Apply, có thể chạy .\Staff166.ps1 -Action Start.

## 4. Kiểm tra trên hai máy

1. Thoát 3TCloud Plugin cũ. Giải nén ZIP plugin vào thư mục riêng trên máy nhân viên và máy khách. Chạy s3t.einvoice.exe. Cần Windows x64, .NET Core Desktop 3.1 và .NET Desktop 10. Giữ nguyên ViewerRuntime. Không cần SQL trên client. Không sao chép appsettings.json của bản cũ.
2. Trang s3t.cloud phải có nút Yêu cầu nhân viên hỗ trợ của bản đã tích hợp và gọi đúng PluginPort. Mở danh sách trên máy khách. Danh sách trống nếu chưa ai đăng nhập.
3. Nhân viên đăng nhập từ menu khay bằng tài khoản /Admin/User/Login của s3t.support. Khách thấy tên gọi kèm mã ngẫu nhiên. Không chia sẻ tài khoản hay PIN qua chat. Các kết nối cùng tài khoản hiện một dòng. Đăng xuất phiên cuối thì dòng biến mất.
4. Thử mất mạng ở máy nhân viên. Khi socket đóng, server loại ngay. Nếu không phát hiện được đóng socket, quá 45 giây kể từ heartbeat cuối cộng chu kỳ quét 1 giây thì loại. Ping mỗi 15 giây, kiểm tra khóa mỗi 60 giây, đăng nhập tối đa 4 giờ. Phiên mất kết nối ngắn thử tiếp tục bằng mã tạm trong RAM. Nếu hết hạn, khởi động lại server hoặc mất kết nối lâu, đăng nhập lại. Máy khách mất mạng sẽ xóa danh sách và tự thử lại.
5. Dữ liệu công khai cho ứng dụng xem danh sách chỉ gồm tên gọi và mã ngắn ngẫu nhiên. Người xem không phải đăng nhập. Chức năng này không cấp quyền xem hoặc điều khiển máy. Nếu IIS đổi khóa công khai TLS, cập nhật PublicKeyHash trong SupportSession.cs và pin trong SupportListForm.cs, build lại plugin và ViewerRuntime trước khi chuyển khóa.

## 5. Quay lại bản cũ

Đóng khách và nhân viên, đợi peers = 0. Từ C:\3TViewer-Staff166 chạy:

```powershell
.\Staff166.ps1 -Action Rollback
Invoke-RestMethod https://3tview.ezsoft.vn/health
```

Xác nhận bằng Rollback. Nếu không có listener và còn bản ghi chuyển, Rollback sẽ chạy lại EXE cũ. Khôi phục lệnh startup ban đầu nếu đã thay. Bản cũ không có danh sách trực tuyến. Nếu script dừng ở bước kiểm tra, giữ nguyên hệ thống và ghi lại mã lỗi, không gửi nội dung file private.
