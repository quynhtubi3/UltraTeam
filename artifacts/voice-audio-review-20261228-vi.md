# 3TViewer · Kiểm tra giọng nói và tiếng máy ngày 28/12/2026

## Phạm vi

Kiểm tra trên một máy Windows. Hai đầu thử chạy cục bộ với tín hiệu tổng hợp. Không thu âm micro, không ghi âm màn hình, không thay đổi máy 166 và không thay đổi cách cấp quyền. Các phép đo bắt đầu ở thời điểm gửi gói, do đó chưa tính thời gian thu micro, loa phát ra không khí và mạng Internet.

## Những lỗi đã xử lý

- Bộ nhận từng bỏ qua gói dừng micro dài bốn ký tự. Hàng đợi mới nhận gói dừng, bỏ các khối đang chờ của đúng người nói và hỗ trợ cả vị trí 10–12. Gói dừng vẫn phụ thuộc vào kênh truyền của phiên.
- Sau khi chuyển cuộc trò chuyện, tắt tiếng hoặc hết hạn, luồng phát cũ phải dừng ngay cả khi có yêu cầu bật lại rất nhanh. Chỉ cho phép phát lại trên đường tiếng còn hiệu lực. Phần thu bỏ mẫu dở dang khi Windows báo gián đoạn.
- Micro dùng sự kiện báo có mẫu mới. Khi xử lý chậm, trình đọc chỉ lấy tối đa ba khối mới nhất, mỗi khối dài 20 ms. Loa thoại bắt đầu phát từ khối đầu và giữ tối đa bốn khối, tương ứng 80 ms so với mức 160 ms ban đầu. Các giới hạn này áp dụng riêng từng khâu, không phải giới hạn tổng độ trễ.
- Phân biệt loa đầy tạm thời và loa kẹt. Nếu loa liên tục báo đầy trong 500 ms, ứng dụng đóng thiết bị và chỉ thử mở lại khi có tiếng mới sau khoảng nghỉ 1,5 giây. Khối bị bỏ không làm giảm âm lượng tiếng máy. Nếu micro ngừng trả mẫu, ứng dụng phát hiện sau khoảng 1,5 giây thay cho 8,5 giây.
- Khi mất một gói bắt tay âm thanh, ứng dụng thử lại sau 200 ms trong ba lần gửi đầu, sau đó giãn ra mỗi giây. Luồng WASAPI đăng ký tác vụ Audio với [MMCSS của Windows](https://learn.microsoft.com/en-us/windows/win32/api/avrt/nf-avrt-avsetmmthreadcharacteristicsw). Nếu không đăng ký được, luồng dùng lịch chạy bình thường.

## Kết quả đo

| Tình huống | Khối đã nộp / đã gửi | P95 từ lúc gửi đến lúc nộp vào Windows | Số lần bộ đệm về 0 |
|---|---:|---:|---:|
| Trước sửa, một luồng | 950 / 950 | Chưa đo | 4 |
| Trước sửa, bốn luồng | 3.945 / 3.950 | Chưa đo | 20 |
| Sau sửa, một luồng, ba lượt | 2.850 / 2.850 | 11–18 ms | 1, 2, 1 |
| Sau sửa, bốn luồng, ba lượt | 11.850 / 11.850 | 13–39 ms | 5, 13, 9 |
| Gửi dồn theo đợt, ba lượt | 918 / 918 | 39–41 ms | 16, 17, 23 |

Các khoảng P95 là giá trị nhỏ nhất và lớn nhất giữa các luồng và các lượt. Thời gian tới khối đầu một luồng là 22,5 ms trong lượt trước sửa và 31,9–35,4 ms trong ba lượt sau sửa. Chưa có cơ sở kết luận đầu câu nhanh hơn. Tải máy giữa các lượt khác nhau. Khoảng chờ dài nhất giữa hai lần kiểm tra bộ đệm khi chạy bốn luồng giảm từ 54,6 ms trong lượt trước xuống 5,5–6,1 ms ở ba lượt sau.

Mỗi lượt gửi dồn chủ động bỏ 12 khối tại nguồn, ngừng gửi 160 ms và bỏ qua phản hồi bắt tay đầu tiên. Cả ba lượt tiếp tục phát trên cùng kênh. Từ lúc bắt đầu chuẩn bị thiết bị đến phản hồi tiếp theo mất 271–285 ms. Những khối bị bỏ ở nguồn không thể nghe lại và không được tính vào số đã gửi. Không có khối cũ phát lại trong 15 lần tắt bật nhanh. Cả 15 lần gửi sau khi hết quyền đều bị chặn.

Qua ba lượt thử kênh thoại nhóm, đã kiểm tra đúng 900/900 khối cả hai chiều cùng tín hiệu dừng. P95 theo lượt là 2,73 ms, 1,18 ms và 1,25 ms. Khối chậm nhất mất 69,63 ms. Đây là số đo giữa hai đầu WebRTC trên cùng máy. Bài thử riêng cho kênh micro hai chiều cũng khớp 150 khối mỗi chiều.

## Đo trực tiếp đường loa chat thoại

Phép thử mở ngõ ra WinMM qua ChatDevices.dll, gửi khối im lặng dài 20 ms, thử một luồng rồi bốn luồng. Phương án ba bộ đệm gặp 16 lần đầy trong 3.000 lượt gửi. Phương án bốn bộ đệm gặp 4 lần đầy trong 3.000 lượt gửi, đều ở lượt đầu và cả bốn lần đều khi chạy nhiều luồng. Đã chọn bốn bộ đệm. Không gặp lỗi ghi thiết bị. Bài này đo số khối Windows chấp nhận, chưa thể xác nhận chất lượng nghe bằng tai. Có thể lặp lại bằng `python tests/voice_silent_output.py` sau khi dựng ChatDevices bản Release.

Trong lần xác minh cuối bằng tập lệnh trên, loa nhận 198/200 khối ở lượt một luồng và 800/800 khối ở lượt chạy bốn luồng. Tổng cộng phương án bốn bộ đệm có 6 lần đầy trên 4.000 lượt gửi. Hiện tượng đầy ngắn vẫn có thể xảy ra ngay cả khi chỉ có một luồng.

## Kiểm thử hồi quy

Đạt 378 bài ứng dụng, 15 bài native và 1 bài kiểm tra vòng đệm WinMM. Bản Release của ứng dụng chính và SDK đều chứa ChatDevices.dll trùng mã băm với thư viện đã đo. Không triển khai hoặc tạo bộ cài.

Nhật ký nằm ở `build/voice28`. Xem `baseline.log`, `strict1.log` đến `strict3.log`, `pair.log`, `pair2.log`, `pair3.log`, `three0.log` đến `three2.log`, `four1.log` đến `four3.log`, `silent-final.log`, `verified-desktop.log`, `native-post.log`, `voice-tests.log` và `speech/report.json`.

## Cách đọc phép đo

- Bài `--media-pair` truyền hai chiều qua WebRTC cục bộ, kiểm tra gói dừng, thứ tự xử lý trong hàng đợi và phân tách người nói. Thời gian đo gồm cả thời gian bài thử chờ đọc dữ liệu.
- Bài `--audio-check` gửi các khối PCM 10 ms và kiểm tra nội dung trước khi nộp vào WASAPI ở chế độ im lặng. Chỉ số P95 cho biết 95% số khối được nộp trong khoảng thời gian ghi trong bảng hoặc nhanh hơn. Số lần bộ đệm về 0 gồm cả lần cố ý dừng gửi 500 ms ở luồng đầu. Chỉ số này không đo trực tiếp số tiếng rè tai người nghe thấy.
- Bài `ChatCallProof` dùng hai giọng đọc tổng hợp Windows qua nhánh hỗ trợ WebSocket cục bộ. Bên A nhận đúng 89.280 mẫu từ B. Bên B nhận đúng 90.320 mẫu từ A. Từng mẫu khớp bản gốc, không có mẫu chạm ngưỡng cắt của PCM 16 bit. Nhánh này tách biệt với kênh thoại WebRTC của ứng dụng chính.

## Kiểm tra còn cần trên thiết bị thật

Hai người ở hai đầu bật micro bằng thao tác của mình. Thử nói luân phiên rồi nói đồng thời khi máy khách phát tiếng. So sánh tai nghe và loa ngoài để phân biệt tiếng lọt qua micro với tiếng máy bị gửi ngược. Thử đổi cuộc trò chuyện, tắt bật nhanh, tháo và cắm lại thiết bị, rồi cho mạng gián đoạn ngắn. Kiểm tra tiếng có tự trở lại khi quyền còn hiệu lực, có mất đầu câu, lặp tiếng cũ, vọng hoặc phát sang cuộc trò chuyện khác không. Khi dừng chia sẻ hay kết thúc phiên, tiếng phải ngừng.
