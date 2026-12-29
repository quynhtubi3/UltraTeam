# Bộ cài 3TView (Inno Setup, per-user)

## Yêu cầu build

- Inno Setup 6 với `ISCC.exe`, kèm các tệp ngôn ngữ tiếng Anh, Hàn và Nhật. Các bản dịch trong kho dùng định dạng Inno Setup 6.5 trở lên.
- Chạy `scripts/build-release.ps1`. Script tự dò `ISCC.exe` trong Program Files,
  `%LOCALAPPDATA%\Programs`, biến môi trường `INNO_SETUP_HOME`, registry và PATH.
- Nếu thiếu Inno Setup, script dừng và in hướng dẫn. Script **không tự cài công cụ**
  và **không thay đổi cấu hình hệ thống**.

## Hành vi của bộ cài

Gói thử nghiệm Internet có thể dùng `scripts/build-release.ps1 -ServiceProfile
<đường-dẫn-profile-công-khai>`. Profile chỉ được chứa `url`,
`certificateSha256`, `development: false`, `environment: production|staging`;
không chấp nhận token, password, CA riêng hoặc khóa. Gói dùng TLS hệ thống,
hostname và leaf pin; không cài certificate store. Profile riêng người dùng đã
lưu vẫn có ưu tiên khi nâng cấp. Profile đóng kèm là cấu hình mặc định, không
phải endpoint document đã ký và không chứng minh video Internet đã hoạt động.

- Cài theo từng người dùng vào `%LOCALAPPDATA%\Programs\3TView`;
  `PrivilegesRequired=lowest`, không yêu cầu quyền quản trị.
- Tạo lối tắt Start Menu; lối tắt Desktop là tùy chọn.
- Có trình gỡ cài đặt chuẩn trong Start Menu và Apps & Features (khóa HKCU).
- **Không** tạo dịch vụ nền, tác vụ hẹn giờ, mục Run/autostart hay quy tắc tường lửa.
- Dữ liệu người dùng nằm ngoài thư mục cài đặt, tại `%LOCALAPPDATA%\3TView`,
  và **được giữ lại khi gỡ cài đặt**. Trình gỡ cài đặt hỏi riêng (mặc định Không)
  nếu người dùng muốn xóa dữ liệu; chế độ silent luôn giữ lại.
- Từ `1.0.0-preview.3`, cài đè chỉ thay các tệp trong payload, không dọn cả thư mục
  `{app}`. Tệp không thuộc bộ cài được giữ lại khi cài/cài đè/gỡ. Một số binary cũ
  sau đổi thương hiệu có thể còn trong thư mục; không tự xóa chúng bằng wildcard.
- Hồ sơ nâng cấp từ NovaRemote có thể vẫn nằm tại `%LOCALAPPDATA%\NovaRemote`;
  việc gỡ im lặng không xóa thư mục này. Xem `RENAMING_3TVIEW_VI.md`.

## Kiểm định đã chạy (2026-10-29)

- Inno Setup **6.7.3** (per-user), Windows 10 Pro Education 22H2 x64, tài khoản
  chạy bộ cài **không nâng quyền**.
- Cài im lặng, cài đè cùng phiên bản, gỡ, và cài lại từ trạng thái sạch đều exit 0.
- Shortcut Start Menu trỏ đúng; shortcut Desktop chỉ tạo khi chọn và bị gỡ sạch.
- Không tạo service, scheduled task, mục Run hay quy tắc tường lửa.
- Báo cáo ngày 29/10 là của thương hiệu NovaRemote và hồ sơ
  `%LOCALAPPDATA%\NovaRemote\identity.dpapi`, không phải phép đo mới sau đổi tên.
  Các kết quả nâng cấp 3TView được ghi riêng để không đổi nhãn bằng chứng lịch sử.
- Bộ cài đã dùng `/VERYSILENT`; **chưa** kiểm định wizard tương tác, SmartScreen,
  Windows 11 hoặc tài khoản Windows chuẩn không thuộc nhóm Administrators.

Chi tiết và hash từng bản dựng nằm trong `artifacts/phase4a-report.md` và
`RELEASE-REPORT.md` của thư mục phát hành.

## Kiểm định nâng cấp ngày 04/11/2026

Đã chạy bộ cài thực tế với AppId thử nghiệm riêng, payload NovaRemote cũ và
3TView preview.3 trong thư mục `.tools/installer-q-*`. Cài cũ, nâng cấp, cài đè
và gỡ đều exit 0. Ứng dụng mới đọc đúng ID DPAPI do ứng dụng cũ tạo. Tệp ghi chú
và tệp con không thuộc payload vẫn giữ SHA256 sau nâng cấp/cài đè/gỡ. Đăng ký
HKCU của sản phẩm thật không thay đổi. Không tự xóa fixture sau kiểm tra.

Đây là kiểm định giữ dữ liệu với AppId cô lập, không phải chứng nhận nâng cấp
mọi phiên bản, shortcut cũ, tài khoản chuẩn, Windows 11 hoặc phiên video vật lý.
Không có profile thật, phiên capture hoặc server Internet nào được dùng.

## Giấy phép Inno Setup

Đã xem `license.txt` của Inno Setup (bản quyền Jordan Russell / Martijn Laan,
1997–2026), ngày 2026-10-29:

- Được phép dùng cho **mọi mục đích, kể cả thương mại**, được sửa và phân phối lại
  nếu giữ thông báo bản quyền và danh sách điều kiện.
- Bản phân phối nhị phân phải giữ thông báo bản quyền và địa chỉ website hiện có.
- Không được xuyên tạc nguồn gốc; bản sửa đổi phải ghi rõ là bản sửa đổi.
- 3TView **không phân phối lại trình biên dịch Inno Setup**; chỉ phân phối
  `3TView-Setup.exe` do nó tạo ra. Ghi công Inno Setup trong tài liệu là
  khuyến khích, không bắt buộc.

Bản dịch giao diện `Vietnamese.isl` lấy từ kho chính thức `jrsoftware/issrc`
(`Files/Languages/Unofficial/Vietnamese.isl`), tác giả memecoder, cập nhật 2023-10-26.
Giữ nguyên phần ghi công trong tệp.

Hai tệp [tiếng Trung giản thể](https://github.com/jrsoftware/issrc/blob/main/Files/Languages/ChineseSimplified.isl)
và [tiếng Trung phồn thể](https://github.com/jrsoftware/issrc/blob/main/Files/Languages/ChineseTraditional.isl)
lấy từ kho Inno Setup. Phần đầu mỗi tệp ghi công những người đóng góp.

## Kiểm tra sáu ngôn ngữ

`InstallerLanguages.iss` dùng cùng thứ tự và mã ngôn ngữ với `UiLanguage.cs`.
`LanguagePicker.iss` đặt nút cờ cạnh ô tạo lối tắt trên trang tùy chọn.
Nhấn nút để mở danh sách sáu ngôn ngữ rồi chọn một dòng. Nội dung hướng dẫn
đổi ngay trong cùng cửa sổ. Khi nâng cấp,
ngôn ngữ hiện có được chọn sẵn và chỉ thay đổi khi người dùng chọn lại.
Cài đặt im lặng giữ nguyên ngôn ngữ đã lưu. Nếu chưa có lựa chọn, bộ cài dùng
ngôn ngữ khởi động của Inno Setup, có thể chỉ định bằng `/LANG`.
Thông báo hệ thống, lỗi tích hợp sẵn và trình gỡ cài đặt dùng ngôn ngữ khởi động này.

Chạy `& .\scripts\test-installer-languages.ps1` để kiểm tra thông báo cài đặt,
gỡ cài đặt và tùy chọn ngôn ngữ của cả hồ sơ hiện tại lẫn hồ sơ cũ trong thư mục thử riêng.
Bài thử ẩn kiểm tra bố cục, mở và đóng danh sách, chọn từng ngôn ngữ, giữ
trạng thái ô tạo lối tắt và kiểm tra mã đã lưu sau khi hoàn tất.

## Chữ ký số

Bản phát hành hiện tại **chưa ký Authenticode**. Bộ cài hiển thị thông báo trước khi
cài và báo cáo phát hành ghi rõ trạng thái này. Chỉ ký bằng chứng chỉ của tổ chức
sau khi có phê duyệt và quy trình bảo vệ khóa riêng.
