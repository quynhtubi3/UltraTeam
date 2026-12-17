# 3TViewer preview.133 · Kiểm tra đường truyền

## Phạm vi bản thử

- Giữ giao diện 132, ngoại trừ máy ảnh màu xanh có nháy và dấu tích ngắn khi lưu thành công, cùng biểu tượng thư mục vàng. Lỗi chụp vẫn được báo.
- Con trỏ chữ I dùng mặt nạ trong suốt đúng theo từng hàng điểm ảnh, giữ nguyên điểm bấm. Kiểm tra thêm bằng Notepad trên máy B và trong Remote Desktop mở từ B, ở nền sáng và tối.
- Khi máy chủ cho phép, ICE ưu tiên kết nối trực tiếp và TURN UDP. Yêu cầu cấp đường TURN TLS trong cấu hình hỗn hợp được lùi 650 ms. ICE có thể chọn đường khả dụng ngay, không cần đợi từng đường hết hạn.
- Nếu đường trực tiếp đã xác minh gặp sự cố và có TURN, lần khôi phục đầu ưu tiên relay. Nếu máy chủ cấp cả hai cổng TLS, dùng 443 rồi luân phiên 5349 ở lần thử tiếp theo. Vẫn tôn trọng chế độ chỉ relay của máy chủ.
- Luồng có gia hạn và đủ số liệu phản hồi dùng cả phản hồi video lẫn dữ liệu chiều về để phát hiện gián đoạn. Khôi phục vẫn yêu cầu xác thực lại trong thời hạn cho phép. Dừng chia sẻ hoặc hết quyền sẽ kết thúc phiên.

## Kiểm tra trên máy 166

Đường dẫn dưới đây dựa trên nhật ký khởi chạy preview.129 đã cung cấp. Đối chiếu với cấu hình tiến trình hiện hành nếu đã khởi chạy lại. Chỉ đọc hai tùy chọn, không in thông tin đăng nhập.

```powershell
& {
    $ErrorActionPreference = 'Stop'
    $path = 'C:\3TView-IIS443\private\before-preview129-9af57f2e00c6477cbd9205991a26dd71\trial-cloudflare.json'
    $turn = (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json).cloudflareTurn
    if ($null -eq $turn) { throw 'Khong tim thay cloudflareTurn' }
    [pscustomobject]@{
        EnableTlsFallback = ($turn.enableTlsFallback -eq $true)
        RelayOnly = $turn.relayOnly
    }
}
```

Nếu EnableTlsFallback là False, ứng dụng chưa được cấp đường TLS từ cấu hình này. Nếu RelayOnly là True, P2P bị loại theo chính sách. Kiểm tra khả năng cấp TLS của đúng bản đang chạy trước khi thay đổi cấu hình. Không gửi tệp cấu hình, khóa, ID hay mật khẩu.

## Kiểm thử còn cần trên máy thật

1. Dùng cùng bản thử ở A, C và D. Kiểm tra LAN trước, sau đó hai mạng Internet. Ghi thời điểm khung hình đầu, đường truyền thực tế và độ trễ khi thao tác.
2. Chạy A → C và A → D đồng thời. Trên môi trường thử, làm gián đoạn riêng đường trực tiếp của D rồi UDP của D. Xác nhận C vẫn chạy, D phục hồi trong cùng tab, vẫn giữ chat và không cần nhập lại khi còn quyền. Xác nhận đường mới bằng nhật ký, không suy ra từ việc thấy hình.
3. Để hai phiên chạy tối thiểu 90 phút qua nhiều kỳ gia hạn. Theo dõi hình, âm thanh, chuột và phím. Thử chủ động ngắt D trong lúc phục hồi để bảo đảm phiên đã ngắt không tự mở lại.
4. Nếu có sự cố, lưu báo cáo hai đầu ngay, ghi giờ và thao tác cuối. Bài thử cục bộ dùng các cặp kết nối riêng và video mẫu, chưa xác nhận chuyển tuyến liền mạch trong một phiên Internet.

## Kết quả cục bộ ngày 15/12/2026

- 332/332 ứng dụng, 323/323 máy chủ, 34/34 native không tương tác. Nhật ký trong build/133-Desktop.log, build/133-Signaling.log và build/133-final-tests.log. Hai tệp thực thi Release trong .tools/review133 có phiên bản 1.0.0.133.
- Lần đầu kiểm tra tuyến có một lỗi khi ICE báo địa chỉ phản xạ từ đầu kia. Đã bổ sung đối chiếu địa chỉ, cổng, giao thức với ứng viên trong SDP và kiểm tra tuyến cục bộ ở cả hai đầu. Lượt đầy đủ sau sửa đạt.
- Mốc đầu tiên nhận lại hình sau khi mất UDP trong mô phỏng đối chứng là 30,657 giây. Khi có phát hiện sớm là 9,993 giây, khi đủ phản hồi ổn định ở bài hai luồng là 5,807 giây. Luồng song song nhận 462/462 khung. Đây là các chế độ kiểm thử, không phải phép so bản 132 với 133.
- Bài turn_chain_h264 truyền trực tiếp 30 khung rồi chủ động đóng cặp thử, tạo cặp UDP tiếp theo, mô phỏng mất UDP và tạo cặp dự phòng. Nhận 150/150 khung sau chuyển tiếp, luồng còn lại 465/465. Bài khôi phục qua UDP nhận lại hình sau 4,261 giây.
- 16 con trỏ hệ thống hoàn tất vòng kiểm tra. Chưa thử phiên RDP lồng thật, chưa triển khai lên máy 166.
