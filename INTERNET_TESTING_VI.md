# 3TView — chuẩn bị kiểm định hai máy khác mạng

Ngày 28/10/2026. Người dùng đã yêu cầu chuẩn bị kết nối khác mạng trong khi máy B
không sẵn sàng. Đây là công việc chuẩn bị/kiểm thử cục bộ, không phải kết luận
Phase 2B đã hoàn tất hoặc kiểm định Internet đã đạt. Không triển khai remote input,
giao diện nâng cao hoặc công khai server thử nghiệm trên A.

## 1. Luồng hoạt động và giới hạn thực tế

Host và Viewer dùng cùng Video Engine H.264 và WebRTC hiện có. Signaling WSS
chuyển thông điệp xác thực, yêu cầu xem, approval, SDP và ICE; không giải mã video.
ICE thử kết nối trực tiếp và dùng TURN khi cần. Để chứng minh relay hoạt động,
lượt đầu cấu hình `relayOnly: true` trên cả hai máy, không dựa vào kết nối trực tiếp
vô tình thành công. Sau đó mới thử policy `all` (relayOnly false) và ghi candidate
thực tế được chọn.

Build đã kiểm tra sử dụng libdatachannel 0.24.6 với **libjuice**, hỗ trợ TURN UDP.
Trong đúng source đang cài, `src/impl/icetransport.cpp` bỏ qua TURN TCP/TLS và
giới hạn hai TURN server; chỉ chọn một STUN server. Native mới từ chối cấu hình
vượt khả năng này trước khi signaling/capture thay vì âm thầm bỏ qua. Không coi
TURN TLS chạy được chỉ vì constructor IceServer đọc được URL `turns:`.

Nếu mạng chặn toàn bộ UDP, build hiện tại **chưa có fallback được kiểm chứng**.
Không đổi `turns:` thành `turn:` để giả vờ giữ TLS, không tắt mã hóa, không viết
UDP/RTP/DTLS/NAT traversal riêng. Muốn TURN TCP/TLS cần milestone backend và kiểm
định riêng; không rewrite Video Engine để giải quyết việc này.

Media vẫn dùng DTLS-SRTP khi TURN control connection dùng UDP. TURN authentication
không thay thế xác thực peer: TLS signaling, token, approval và session-bound
SDP/DTLS fingerprint vẫn bắt buộc. Signaling vẫn là bên được tin để bind danh tính.
Không tuyên bố bảo vệ trước một signaling server đã bị xâm nhập.

## 2. Hạ tầng phải cung cấp trước khi chạy thật

- Endpoint `wss://<hostname>:<port>/ws` chạy **ThreeTView signaling protocol v2**.
  WebSocket server của sản phẩm khác không tự tương thích. Leaf certificate và
  hostname/SAN phải hợp lệ; đối chiếu leaf SHA256 bằng kênh độc lập.
- Có TURN UDP của dịch vụ được quản trị, ví dụ coturn, hỗ trợ username/password.
  Ưu tiên credentials ngắn hạn riêng cho mỗi vai trò, đủ thời lượng thử. Shared
  secret phát hành TURN phải ở server quản trị, không nằm trong Host/Viewer.
- Signaling administrator phải đăng ký đúng deviceId/role và SHA256 token tương
  ứng. Không thay URL của host.json/viewer.json LAN rồi cho rằng token tự được
  server khác chấp nhận. Không chép server PFX/password hoặc Host token sang Viewer.
- Quyền truy cập endpoint, rate limits, quotas TURN, thời hạn token và logging phải
  được người quản trị xem xét. Server phát triển cục bộ chưa là dịch vụ công cộng
  được harden. Không port-forward 8443 của A ra Internet để chạy demo.
- Nếu quản trị dùng reverse proxy, client pin certificate của **endpoint TLS mà
  client kết nối**. Kestrel backend giữ bind loopback/private; proxy phải xác minh
  TLS upstream phù hợp nếu dùng HTTPS upstream. Không bật bypass chain/hostname.
  Việc triển khai proxy, DNS, firewall/router không được script này tự thực hiện.

Không có endpoint/credential hợp lệ hoặc thiếu máy B thì giữ các kiểm thử thực tế
UNVERIFIED. Không dùng tên miền ví dụ làm một dịch vụ thật.

## 3. Chuẩn bị cấu hình bí mật riêng trên từng máy

Mẫu source ở `examples/internet/host.template.json` và `viewer.template.json` chỉ
chứa placeholder, **không chạy được nguyên trạng**. Quản trị cung cấp cấu hình
đã điền qua kênh bí mật được cho phép. Chỉ Host nhận host config, chỉ Viewer nhận
viewer config. Không chuyển toàn bộ thư mục `.tools`.

Một STUN tùy chọn có dạng `stun:<hostname>:3478`; TURN dùng object:

```json
{
  "url": "turn:relay.example.invalid:3478?transport=udp",
  "username": "ISSUER_PROVIDED_TEMPORARY_USERNAME",
  "password": "ISSUER_PROVIDED_TEMPORARY_PASSWORD"
}
```

Mẫu trên chưa là credential và không chứng minh TURN allocation hoạt động.
Token signaling là chuỗi random 32-byte biểu diễn bằng 64 hex theo provisioner
hiện có; server lưu digest. TURN username/password do issuer của TURN cấp, không
phải token signaling. Có thể khai báo `turnCredentialsExpiresUnix` bằng Unix UTC
seconds; launcher từ chối khi còn ít hơn 2×Seconds+95 giây để chừa thời gian chờ
approval, chạy và cleanup. Đây là kiểm tra offline,
chưa có tự động cấp/refresh TURN credentials trong ThreeTView.

Không đặt password vào URL, CLI hoặc log. Đối với CA công cộng, bỏ trường
trustedRootFile để WinHTTP dùng normal OS chain/hostname validation rồi kiểm pin.
Với CA riêng, chỉ dùng public root DER đã đối chiếu độc lập, có đường dẫn tuyệt
đối tại máy đó. Native giữ custom-root chain/EKU/validity/hostname và leaf pin;
không tự cài CA vào trust store. Pin phải được cấp lại có xác thực khi cert đổi.

Không giữ `bindAddress` LAN cũ khi máy đã chuyển NIC/IP. Bỏ trường đó cho ICE chọn
interface, hoặc chỉ định địa chỉ thật đang gán tại máy. Dải `icePortBegin/End` nếu
có phải 1..32 cổng trên 1023, ví dụ 50000..50009. Endpoint TURN cũng cần relay
allocation ports theo cấu hình dịch vụ; đây không phải cùng dải cổng của client.

Tạo thư mục riêng **trước khi nhận file chứa bí mật** (không cần admin):

```powershell
$dir=Join-Path $env:USERPROFILE 'ThreeTView\.tools\internet-host'
if(Test-Path -LiteralPath $dir){throw 'Chon thu muc moi; khong ghi de credential'}
New-Item -ItemType Directory -Path $dir|Out-Null
$identity=[Security.Principal.WindowsIdentity]::GetCurrent().Name
icacls.exe $dir /inheritance:r /grant:r ('{0}:(OI)(CI)F' -f $identity)
if($LASTEXITCODE -ne 0){throw 'Khong nhan credential vao thu muc chua bao ve'}
```

Sau đó nhận **chỉ host.json** vào đó qua kênh bảo mật; Viewer tương tự với
`internet-viewer/viewer.json`. Chỉnh đường dẫn repository thực tế. File copy từ
nguồn có ACL riêng có thể giữ quyền khác; phải kiểm tra lại. Launcher từ chối
credential file cấp Allow ngoài current user, SYSTEM và local Administrators.
Không in token trong output gửi hỗ trợ. Mẫu `.json` chứa bí mật thực phải ở `.tools`.

## 4. Build và kiểm tra offline

Giữ commit gốc và bản thay đổi; hai máy phải có binary được ghi provenance/hash,
không báo cùng commit khi một máy chạy archive cũ. Thực hiện build theo
NETWORK_WINDOWS.md. Build mới có native ICE validation và launcher Internet.

Các lệnh dưới dùng script bình thường, **không thay đổi execution policy**. Nếu bị
chặn, dừng để xin operator phê duyệt phạm vi tiến trình hoặc quản trị ký script.
Không tự thêm ExecutionPolicy Bypass theo quyền dành cho script khác.

```powershell
# Trên A, thay pin bằng 64 hex đã đối chiếu độc lập; config phải là file thật:
powershell -NoProfile -File scripts/run-internet.ps1 -Role Host -Config .tools/internet-host/host.json -ExpectedServerPin <VERIFIED_LEAF_PIN> -RequireRelay -ValidateOnly
# Trên B, người vận hành chạy tại chỗ:
powershell -NoProfile -File scripts/run-internet.ps1 -Role Viewer -Config .tools/internet-viewer/viewer.json -ExpectedServerPin <VERIFIED_LEAF_PIN> -RequireRelay -ValidateOnly
```

Không gõ dấu `<...>` thật. ValidateOnly chỉ kiểm tra cấu hình/ACL và interface
cục bộ; không resolve DNS, không xác minh TLS trực tuyến, không allocate TURN,
không gửi credentials, không chụp màn hình hoặc sửa firewall/trust store.

Hồi quy offline có thể tái hiện bằng lệnh sau sau khi operator cho phép chạy
script theo chính sách máy. Thư mục output phải mới:

```powershell
powershell -NoProfile -File scripts/test-internet-config.ps1 -OutputDirectory artifacts/network/internet-config-tests-01
```

Bộ này chạy sáu native rejection cases, 11 kiểm tra ValidateOnly, hai AST parser
và hai JSON template; không là TURN allocation hoặc kiểm thử Internet. Xem kết quả
đã thực thi tại [báo cáo](artifacts/internet-preparation-report.md).

## 5. Phiên hai máy khác mạng đầu tiên, 720p view-only

Chỉ thực hiện khi hai người vận hành sẵn sàng, hạ tầng/credentials hợp lệ, đúng
build và cả hai ValidateOnly đã đạt. Không chạy benchmark/build khác cùng lúc.
Đóng dữ liệu nhạy cảm trên Host. Mỗi lượt dùng TestId và output directory mới.

```powershell
# A: signaling đã được admin vận hành riêng; lệnh này chỉ chạy Host.
powershell -NoProfile -File scripts/run-internet.ps1 -Role Host -Config .tools/internet-host/host.json -ExpectedServerPin <VERIFIED_LEAF_PIN> -Height 720 -Seconds 120 -AllowSoftware -RequireRelay -TestId internet-relay-720-01 -OutputDirectory artifacts/network/internet-relay-720-01-host
# B: thực hiện tại máy B, không giả định agent có quyền chạy từ xa.
powershell -NoProfile -File scripts/run-internet.ps1 -Role Viewer -Config .tools/internet-viewer/viewer.json -ExpectedServerPin <VERIFIED_LEAF_PIN> -Height 720 -Seconds 60 -AllowSoftware -RequireRelay -TestId internet-relay-720-01 -OutputDirectory artifacts/network/internet-relay-720-01-viewer
```

A xác nhận người B qua kênh độc lập rồi nhấn **Approve view-only**. Trước approval
không capture/encoder. B phải nhìn thấy đúng desktop A và thay đổi thật trên A.
Không dùng fixture sinh frame thay DXGI. Host có thể dùng workload cửa sổ cục bộ
trong LAN_TESTING_VI.md; ghi rõ bắt đầu/kết thúc, loại startup khỏi steady-state.

Hai log phải có PEER_AUTHENTICATED và ICE_SELECTED local=relay nếu cả hai bật
relayOnly. Launcher -RequireRelay từ chối kết quả không ghi nhận local relay.
Không kết luận relay thành công chỉ vì có địa chỉ TURN trong config. Native H.264
decode/present count phải tăng, lỗi và hàng đợi phải được ghi. Sau lượt này mới
thử relayOnly=false để đánh giá lựa chọn trực tiếp/fallback. Khi UDP bị chặn,
fail có thông báo là giới hạn hiện tại, không phải lý do tắt bảo mật.

Mọi thay đổi Windows Firewall/NAT/router phải được duyệt riêng. Rule LAN cũ chỉ
cho peer LAN, không được mở rộng thành Any/Public để sửa nhanh. Không tự sửa
firewall, không dùng UPnP, không mở dịch vụ quản trị TURN cho client.

## 6. Thu số đo, ngắt và thu hồi

Mỗi role lưu inventory không có secret, stdout/stderr và CSV hiện có. Chỉ chuyển
artifacts lượt thử; không chuyển configs, PFX, TURN credentials hoặc snapshot.

```powershell
python scripts/profile-network.py artifacts/network/internet-relay-720-01-host artifacts/network/internet-relay-720-01-viewer
```

Đối chiếu source/binary hash, phần cứng, đường relay/direct, encoded/decoded/
presented FPS, frame gap p50/95/99, RTT/jitter/loss, bitrate thật, CPU/RAM,
queue peak, drops, connection time, first video và cleanup. Khác clock QPC giữa
hai máy: báo estimated capture-to-Present-return cùng clock_uncertainty_ms,
không gọi là độ trễ visible display. GPU không có counter là UNVERIFIED/n/a.

Nhấn Esc trên Host trước hạn Viewer; B phải dừng nhận frame mới. Không resume
grant bị revoke. Thử sai token/pin/CA/hostname, hết hạn, signaling mất, mạng gián
đoạn, relay unreachable và nhiều reconnect sau khi happy path đạt. Thu resource
counts sau warmup và cleanup; giữ WinHTTP/WebIO Event retention là release gate.
Địa chỉ IP khác nhau hay hai process không đủ chứng minh hai mạng vật lý khác
nhau: ghi xác nhận operator, đường ISP/LAN và candidate pair của cả hai.

## 7. Trạng thái bàn giao

- Native kiểm tra khả năng ICE/transport và regression fixtures: có mã thật.
- Launcher cấu hình/ghi nhận kết quả Internet, require relay và template: có mã.
- Authenticated WSS/approval/fingerprint/H.264/cleanup: tái sử dụng đường hiện có.
- Endpoint thật, TURN allocation, hai máy khác mạng, UDP-blocked fallback,
  Internet FPS/latency, revocation và tài nguyên kéo dài: **UNVERIFIED**.
- TURN TCP/TLS trên build libjuice: **UNSUPPORTED**, không phải tính năng đã hoàn tất.
- Automatic TURN credential issuance/refresh và production server hardening:
  chưa triển khai; quản trị cấp credential trước lượt thử. Không chốt thương mại.

Nguồn API: [libdatachannel reference](https://libdatachannel.org/pages/reference.html),
[libjuice](https://github.com/paullouisageneau/libjuice),
[coturn server options](https://github.com/coturn/coturn/blob/master/README.turnserver).
Ưu tiên source checkout đã pin khi đánh giá khả năng build thực tế.
