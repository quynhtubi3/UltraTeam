# Kiểm tra cấp đường truyền TURN qua TLS

Công cụ riêng cho quản trị viên, chỉ chạy trên máy giữ cấu hình Cloudflare. Không thay thế tiến trình signaling, không mở cổng và không cập nhật máy khách. Chỉ dùng khi được phép cấp thông tin TURN thử nghiệm. Không sao chép tệp cấu hình hay token sang máy khách.

Sau khi build, chạy trên máy chủ với đường dẫn cấu hình riêng đang dùng.

```powershell
& .\ThreeTView.RelayCheck.exe --check-tls-allocation $config
```

Công cụ lấy thông tin xác thực ngắn hạn từ cùng bộ cấp thông tin của signaling. Chỉ kiểm tra các địa chỉ TLS mà Cloudflare trả về cho turn.cloudflare.com trên cổng 443 và 5349. Mỗi cổng có 12 giây để kết nối, xác thực, cấp và gia hạn, sau đó tối đa 2 giây để yêu cầu thu hồi. Khi gặp lỗi giữa chừng, công cụ đóng kết nối. Nếu chưa nhận được xác nhận thu hồi, tài nguyên có thể còn tồn tại tới lúc hết hạn phía nhà cung cấp.

| Kết quả | Ý nghĩa |
| --- | --- |
| config | Không đọc hoặc xác thực được cấu hình hay tệp khóa |
| issuance | Chưa lấy được thông tin xác thực tạm thời |
| TURN_TLS_NOT_OFFERED | Phản hồi không có địa chỉ TLS được hỗ trợ |
| tcp, tls | Kết nối TCP hoặc xác thực chứng chỉ thất bại |
| challenge, allocate | Chưa hoàn thành xác thực hoặc chưa có địa chỉ chuyển tiếp hợp lệ |
| refresh, release | Chưa xác minh được gia hạn hoặc thu hồi |
| TURN_TLS_ALLOCATION_OK | Xác minh đủ ba bước trên cổng tương ứng |

Mã thoát 0 khi mọi cổng TLS được cung cấp đều đạt, 1 khi thiếu địa chỉ hoặc có lỗi, 2 khi sai tham số. Chỉ chia sẻ các dòng kết quả. Kết quả trên máy chủ không phản ánh mạng của máy khách. Vẫn cần thử truyền dữ liệu hai chiều và video trên hai mạng. Công cụ chưa được nối vào luồng WebRTC.

Tham khảo [RFC 8489](https://www.rfc-editor.org/rfc/rfc8489.html), [RFC 8656](https://www.rfc-editor.org/rfc/rfc8656.html) và [mẫu kiểm tra RFC 5769](https://www.rfc-editor.org/rfc/rfc5769.html#section-2.1).

## Kiểm tra video trên 166

Gói Video166 có tệp 1-KIEM-TRA-VIDEO.cmd. Giải nén vào thư mục riêng, giữ nguyên các tệp cạnh nhau. Chạy một lần trên 166 với tài khoản được phép đọc cấu hình thử nghiệm 126. Không dùng trình cập nhật backend. Nếu hiện PILOT_CONFIG_NOT_FOUND, kiểm tra lại cấu hình đang dùng thay vì chép khóa sang máy khác.

Bài thử dùng hai đầu WebRTC trên cùng máy 166, mỗi đầu nhận thông tin xác thực TURN tạm thời riêng. Chỉ truyền đoạn mẫu chuyển động tổng hợp qua Cloudflare, khoảng 560 KB nội dung video mỗi chiều đi và về, chưa tính chi phí giao thức. Không đọc màn hình, micro, lịch sử hay tệp của phiên thật. Không cần máy khách. Lệnh --check-tls-media kiểm tra SHA-256 của chương trình con, giới hạn thời gian chạy và chỉ xuất kết quả chẩn đoán.

TURN_TLS_VIDEO_OK yêu cầu cả hai đầu chọn relay, xác thực DTLS, nhận được phản hồi ngược và nhận đủ 150 khung H.264 khớp từng byte. Cổng 443 dành cho đầu phát, 5349 cho đầu nhận. Không chứng minh hiệu năng hai mạng khách, chất lượng hiển thị hay khả năng khôi phục phiên. Lỗi ice-dtls có thể liên quan đường đi giữa hai địa chỉ chuyển tiếp. Không suy diễn máy chủ quá tải từ một bài thử thất bại.

Chỉ gửi lại dòng TLS_TRACE nếu có, TURN_TLS_VIDEO..., MEDIA_RECEIVED nếu có và RESULT_CODE. Không gửi cấu hình, thông tin đăng nhập hay token.
