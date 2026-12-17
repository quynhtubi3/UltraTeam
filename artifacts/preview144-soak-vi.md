# Bốn phiên song song · 16/12/2026

## Gia hạn phiên

39/39 bài trong RenewableSessionTests đạt khi bật REALTIME_RENEWAL_TEST. Bài theo đồng hồ thực dùng hai đầu giả lập, kiểm tra gián đoạn giữa lúc xác thực và hai lần gia hạn trong khoảng 106 giây.

Hai bài FourStreamsRotateAcrossSimulatedDayAfterOneHostLoss dùng SessionHub cục bộ, đồng hồ mô phỏng, socket và dịch vụ cấp TURN giả lập. Mỗi lượt có bốn phiên, mỗi phiên gia hạn 152 lần, cách nhau khoảng 570 giây với quyền có hạn 600 giây. Một Host mất kết nối tại lần thứ 5 và quay lại sau 2 giây. Cả bốn phiên giữ nguyên mã phiên. Khi dừng gia hạn, cả bốn hết hạn đúng quy định.

Ba phiên đầu mỗi phiên đổi cặp thông tin TURN 4 lần. Phiên thứ tư được cấp lại sớm khi kết nối lại nên chỉ đổi định kỳ 3 lần. Trong lượt gây lỗi ở lần gia hạn 37, nhà cung cấp giả lập chỉ cấp thành công một đầu của cặp đầu tiên. Hệ thống cấp lại trọn cặp cho đúng một phiên. Ba phiên khác không phải xin lại.

Giữ mã phiên vẫn có thể kèm khoảng ngừng hình khi đổi đường truyền. Bài này không đo thời gian thiết lập lại video ở mốc 6 giờ. Chưa kiểm chứng máy chủ 166 bằng bài này.

Kết quả chi tiết nằm trong `build/soak144final/results.trx`.

## Video H.264 cục bộ

4/4 bài `turn_quad_*` đạt. Mỗi bài gây lỗi cho một luồng. Số liệu tính đến lúc nhận khung hình, chưa bao gồm giải mã và hiển thị trên máy thật.

| Kịch bản | Phát hiện | Nhận lại hình từ lúc cắt | Khung nhận đủ ở ba luồng còn lại |
|---|---:|---:|---:|
| Cắt UDP | 4.141 ms | 4.982 ms | 1.370 |
| Chuyển sang UDP khác khi TLS bị chặn | 4.101 ms | 4.305 ms | 1.312 |
| Cắt UDP sau khi ổn định | 3.100 ms | 3.942 ms | 1.904 |
| Gián đoạn 1.600 ms | Không đổi kết nối | Có hình lại trên cùng kết nối | 1.287 |

Khoảng cách lớn nhất giữa hai khung ở ba luồng còn lại là 70,1 ms trong cả bốn bài. Nhật ký ở `build/quad144-recheck.log`. Bước tiếp theo là đo trên các máy thật qua mốc 6 giờ với cùng phiên bản ứng dụng, đối chiếu nhật ký hai đầu nếu có gián đoạn.
