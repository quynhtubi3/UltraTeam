# Thử nghiệm TURN qua TLS trên Windows

Bản dùng thử được biên dịch trong thư mục riêng với tùy chọn CMake `NOVA_TURN_TLS_PILOT=ON`. Mặc định tùy chọn tắt. Cần MSVC, Windows SDK có C++/WinRT và Python 3. Khi đổi thư viện nền, phải rà lại các điểm tích hợp vì quy trình tạo hai bản nguồn trong thư mục build chỉ nhận đúng mã SHA-256 đã kiểm tra. Giữ giấy phép MPL cùng mã nguồn tương ứng của thư viện khi phân phối.

## Phạm vi

Chỉ dùng signaling thử nghiệm qua WSS trên localhost hoặc 127.0.0.1 có cổng tường minh. Giữ kiểm tra chứng chỉ, xác thực hai đầu, phiên còn hiệu lực và mọi giới hạn điều khiển. Không đưa tùy chọn này vào hồ sơ khách hàng. Máy chủ thử phải bật EnableTlsFallback và trả turnTlsServers riêng cho đúng người tham gia. Không nhập token Cloudflare lên máy khách.

- Không có turnTlsPilot thì ứng dụng không khai báo khả năng TLS và vẫn dùng tuyến cũ.
- Với turnTlsPilot bằng fallback, lần kết nối đầu giữ cấu hình mặc định. Gia hạn tại chỗ giữ nguyên đường truyền. Khi khôi phục đã được xác thực và cần dựng lại ICE, kể cả lúc chuyển thế hệ, giữ STUN và TURN UDP thứ nhất, cho ICE thử thêm một TURN TLS, ưu tiên 443 rồi 5349 nếu nhà cung cấp chỉ trả cổng này. Không có thông tin TLS thì giữ danh sách UDP ban đầu. Không tự mở thêm phiên khi hết hạn.
- Với turnTlsPilot bằng tls-only, phải có địa chỉ TLS từ phản hồi xác thực. Chỉ dùng các cổng 443 và 5349 của turn.cloudflare.com. Không gửi gói tới địa chỉ đánh dấu nội bộ. Phải kiểm tra cặp ICE được chọn trước khi kết luận video đã qua chuyển tiếp.
- Thư viện ICE xử lý xác thực TURN và các kênh dữ liệu. Windows xác minh chứng chỉ kết nối TLS. Mỗi luồng giới hạn 128 mục gửi và 128 mục nhận. Luồng nền không truy cập con trỏ phiên. Cần đo tải CPU của chu kỳ lấy dữ liệu 4 ms khi chạy nhiều phiên.

## Kiểm tra tách biệt

Chạy CTest cho turn_tls_framing, turn_pair_data, turn_agent_allocation, network_contracts và chat_local_sctp trong thư mục build thử. Bài kiểm tra agent liên kết bộ mô phỏng trong bộ nhớ thay thế các hàm vào ra TLS. Nó không dùng tài khoản thực. Bài thử ThreeTView.TurnFrames.exe --challenge kết nối thật tới Cloudflare nhưng chỉ chờ yêu cầu xác thực, không gửi tên và mật khẩu.

Còn phải thử cấp phát thực, truyền hai chiều, hoạt động qua mốc gia hạn, ngắt kết nối chủ động trong lúc chờ, đo độ trễ và tải với nhiều phiên. Chưa bật trên 166 hoặc đưa vào bản phát hành.

## Kết quả ngày 15/12/2026

- Cấu hình Windows mặc định đạt 24/24 bài hồi quy native, loại trừ native_gpu_resources. Nhật ký build/regression-tls129-ctest.log.
- Cấu hình thử TLS đạt 5/5 bài. Nhật ký build/tls129-ctest.log.
- Bài turn_pair_data sử dụng hai ICE agent thật, hai địa chỉ TEST-NET giả lập và bộ chuyển tiếp trong bộ nhớ. Cả hai bên phải nhận đúng dữ liệu qua ChannelData và từng luồng phải được đóng đúng một lần. Đạt 20/20 lượt lặp trong build/tls129-pair-repeat.log. Luồng này không qua socket TLS thật.
- Bài live challenge trên máy A nhận được yêu cầu xác thực 401 hợp lệ trên 443 và 5349. Chưa cấp phát thật hoặc chạy video qua các cổng này. Chưa đo được mức giảm rớt phiên.

## Bài thử video tách biệt

Ba mươi khung hình H.264 thử nghiệm tổng hợp do tests/relay_video_fixture.py tạo và kiểm tra giải mã độc lập. Phát lặp năm lượt với hai PeerConnection, so sánh từng khung theo timestamp, buộc hai ICE candidate là relay và kiểm tra tín hiệu ngược qua SCTP. Bài turn_relay_h264 chạy bằng TURN mô phỏng trong bộ nhớ. 6/6 bài đạt trong build/media129-ctest.log. Bản chạy trên 166 dùng ThreeTView.RelayMedia.exe riêng, không liên kết mô phỏng. Truyền SHA-256 của tệp này vào thuộc tính MSBuild MediaProbeSha256 khi publish ThreeTView.RelayCheck. Thiếu hoặc sai mã thì dừng trước khi xin thông tin TURN. Chưa kiểm chứng qua Cloudflare ở bước video.

## Xác nhận trên máy 166 ngày 15/12/2026

Gói 129 dừng tại allocate443. Gói 129b sửa việc gửi lặp Allocate khi chờ phản hồi TLS và tạo mã giao dịch mới sau yêu cầu xác thực. Nhật ký cũ thiếu chi tiết để kết luận nguyên nhân trên 166.

Người vận hành đã đối chiếu SHA-256 của 3TViewer-Video166-129b.zip và chạy trên 166. Đã nhận TURN_TLS_VIDEO_OK frames=150/150 reverse=ok ports=443,5349 và RESULT_CODE=0. Hai đầu trong cùng một tiến trình dùng Cloudflare thật. Video H.264 tổng hợp đi một chiều trong khoảng 5 giây, chiều ngược gửi thông điệp ready qua SCTP. Ba bài mô phỏng cục bộ turn_pair_data, turn_agent_allocation và turn_relay_h264 đạt cả ba lượt mỗi bài trong build/relay129b-repeat.log.

Bước tiếp theo là thử mất UDP trong môi trường cô lập và kiểm tra chuyển sang TLS trong cùng phiên còn quyền. Cần kiểm tra qua các mốc gia hạn, sau đó thử hai máy khác mạng và nhiều phiên đồng thời. Chưa bật TLS dự phòng cho khách hàng.

## Khôi phục khi UDP không phản hồi

Bài turn_udp_loss_h264 nhận yêu cầu Allocate qua UDP trên loopback nhưng cố ý không trả lời. Bài thử đóng kết nối đầu và mô phỏng bước tạo lại hai PeerConnection với quyền khôi phục đã có. Cả hai vẫn gửi Allocate qua UDP trong khi TURN mô phỏng cung cấp đường dự phòng. Kiểm tra cặp relay trước và sau 150 khung hình, xác minh fingerprint và thông điệp ready chiều ngược. Chưa mô phỏng cắt UDP giữa lúc video đang phát hoặc đo thời gian tự phát hiện lỗi của ứng dụng.

Kiểm thử cục bộ đạt 8/8 bài native và 90/90 bài máy chủ đã chọn. Nhật ký build/129-fallback.log và build/129-fallback-server.log. Máy chủ thử cấp lại thông tin riêng từng đầu, đổi nonce và giữ hạn khi khôi phục thông thường. Chưa triển khai lên 166.

## Cắt UDP giữa luồng video ngày 15/12/2026

Hai PeerConnection dùng ICE, DTLS và SRTP với hai socket TURN mô phỏng trên loopback. Sau khi nhận đủ 30 khung hình, bộ thử bỏ mọi gói UDP theo cả hai chiều, vẫn giữ cổng mở. Lượt đối chứng chờ PeerConnection báo lỗi. Lượt thử lấy mẫu số byte SCTP đến khi gửi ping. Sau khi phát hiện, chương trình thử tạo cặp mới bằng cấu hình khôi phục, xác minh đường relay và fingerprint, nhận tín hiệu ready và so sánh 150 khung H.264. Phần dự phòng thay socket TLS bằng bộ chuyển tiếp trong bộ nhớ.

| Phép đo | Chờ trạng thái ICE/PeerConnection | Phát hiện sớm |
| --- | ---: | ---: |
| Từ lúc cắt đến khi phát hiện | 28.967 ms | 8.212 ms |
| Từ lúc cắt đến khung đầu được ghép lại | 29.469 ms | 8.719 ms |
| Khung đúng sau khôi phục | 150/150 | 150/150 |

Mỗi cột là một lượt. Xem build/129-midstream.log và build/129-early.log. Đây là thời gian tại bộ ghép khung. Bài thử bỏ qua WSS, xác thực lại, cấp TURN thật, lùi thời gian thử lại và dựng hình. Kết quả không dự báo thời gian trên máy khách.

Trong bản thử localhost, chỉ Host ở chế độ fallback đã nhận pong và có trường turnTlsServers mới theo dõi. Ở ngưỡng thông thường cần chín lần gửi ping liên tiếp trong ít nhất tám giây không có thêm dữ liệu SCTP nhận về và không có báo cáo nhận video RTCP mới. Gián đoạn lịch lấy mẫu trên hai giây, không gửi được hoặc đang gia hạn sẽ đặt lại bộ đếm. Màn hình tĩnh vẫn trao đổi ping và pong. Khi đủ điều kiện sẽ đi qua quy trình tạm dừng và xác thực lại hiện có. Sự kiện relay-peer-silent được ghi vào báo cáo. Cần đo thêm trường hợp nghẽn SCTP nhưng video vẫn chạy, nhiều phiên và hai mạng thật trước khi bật rộng rãi.

## Hai phiên đồng thời và phản hồi bị trễ

Ngày 15/12/2026, bài turn_dual_h264 chạy hai cặp PeerConnection cùng tiến trình, dùng hai cặp socket UDP loopback độc lập. Phiên C phát H.264 tổng hợp 30 khung/giây, giữ lại phản hồi ping ở tầng ứng dụng nhưng vẫn gửi báo cáo nhận video. Phiên D phát đủ 30 khung rồi bị bỏ toàn bộ gói UDP hai chiều, sau đó thử khôi phục qua bộ chuyển tiếp trong bộ nhớ. Bộ thử xác minh nội dung và dấu thời gian mỗi khung, đường relay được chọn, fingerprint và phản hồi chiều ngược sau khi khôi phục.

Bộ mô phỏng ban đầu từ chối yêu cầu TURN Refresh hợp lệ sau khoảng 15 giây. Lượt này dừng ở khung 446 của C. Đã bổ sung xử lý Refresh sau bước kiểm tra tính toàn vẹn trong bộ mô phỏng. Không dùng lần dừng đó làm bằng chứng lỗi máy chủ thực.

| Lượt | C nhận / gửi | Khoảng cách khung C p95 | Lớn nhất | D phát hiện mất UDP | D nhận lại hình | D sau khôi phục |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 461/461 | 46,341 ms | 55,280 ms | 8,175 s | 8,696 s | 150/150 |
| 2 | 457/457 | 46,372 ms | 48,974 ms | 8,151 s | 8,641 s | 150/150 |
| 3 | 460/460 | 46,596 ms | 49,097 ms | 8,208 s | 8,710 s | 150/150 |

Nhật ký build/129-dual.log. Hai bộ phát hiện quan sát cùng luồng C. Cả ba lần cách cũ chỉ đếm byte ứng dụng đều yêu cầu khôi phục nhầm. Cách mới dùng thêm số báo cáo nhận video RTCP của đúng phiên nên không yêu cầu khôi phục C. Chỉ quan sát phản hồi có sẵn, không cấp quyền hoặc gia hạn phiên dựa trên RTCP. Cần thử riêng khi chỉ kênh điều khiển hỏng kéo dài mà video còn chạy.

Thời gian đo tại điểm ghép khung, chưa gồm hiển thị thật. Việc giữ phản hồi ping mô phỏng thiếu phản hồi ứng dụng, chưa gây nghẽn hàng đợi SCTP thực. Chưa chạy ba máy vật lý, chưa có WSS xác thực lại trong bài thử này và chưa triển khai lên 166.

Một lượt turn_early_h264 dừng tại verify-route trong build/129-dual-suite.log. Chưa xác định nguyên nhân. Bổ sung phân loại lỗi fingerprint và loại tuyến, chỉ chờ tối đa một giây trong bộ mô phỏng nếu chưa có cặp ICE. Giữ kiểm tra hai đầu relay và fingerprint. Ba lượt sau trong build/129-verify.log đều đạt, không ghi nhận phải chờ. Lần chạy cuối build/129-dual-final.log đạt 11/11, C nhận 458/458, D nhận lại khung đầu sau 8,656 giây và đủ 150/150 khung. Tiếp tục theo dõi lỗi xác minh khi thử qua mạng thật.

## Khôi phục sau khi đường truyền đã ổn định ngày 15/12/2026

Trong bản thử cục bộ, Host dùng ngưỡng nhanh sau ba mẫu liên tiếp có dữ liệu SCTP tăng, mỗi mẫu có báo cáo RTCP mới trong hai giây gần nhất và RTT từ 0 đến 350 ms. Sau đó cần ít nhất năm lần gửi ping trong ít nhất bốn giây mà cả hai nguồn phản hồi đều im lặng. Khi RTT tăng cao, quay về ngưỡng tám giây. Gửi bị chặn, gián đoạn lấy mẫu quá hai giây hoặc đang gia hạn đều xóa bằng chứng mất đường truyền. Quyền truy cập vẫn phụ thuộc vào xác thực và hạn phiên.

Bộ kiểm thử build/129-warm-suite.log đạt 12/12. Phiên D mất UDP sau 30 khung nhận lại hình sau 8,725 giây, C nhận đủ 461/461. Khi D đã truyền 120 khung với phản hồi ổn định, phát hiện sau 4,050 giây và nhận khung đầu sau 4,570 giây, C nhận đủ 427/427. Cả hai lượt D đều nhận đủ 150 khung sau khôi phục. Thời gian tính từ lúc chặn UDP đến điểm ghép khung, chưa gồm xác thực lại qua máy chủ thật và vẽ lên màn hình. Bài thử dùng video tổng hợp và mô phỏng đường dự phòng trong bộ nhớ. Cần kiểm tra tiếp trên ba máy thật trước khi áp dụng cho khách hàng.

Ba lần lặp trong build/129-warm-repeat.log đều đạt. D nhận lại hình sau 4,571, 4,590 và 4,590 giây. C nhận đủ lần lượt 426/426, 427/427 và 427/427 khung.
