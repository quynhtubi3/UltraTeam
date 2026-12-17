from pathlib import Path
import hashlib,json,zipfile,shutil
repo=Path.cwd();desktop=Path.home()/'Desktop'
release=Path((repo/'.tools/chat-preview18-release-root.txt').read_text(encoding='utf-8-sig').strip())/'3TView-1.0.0-preview.18'
sha=lambda b:hashlib.sha256(b).hexdigest().upper()
manifest=json.loads((release/'release-manifest.json').read_text(encoding='utf-8-sig'))
assert manifest['applicationVersion']=='1.0.0-preview.18' and not manifest['sourceDirty']
assert manifest['tests']=={'server':130,'desktop':72,'native':13}
profile=json.loads((release/'portable/service-profile.json').read_text(encoding='utf-8-sig'))
assert profile['url']=='wss://3tview.ezsoft.vn/ws' and profile['certificateSha256']=='EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A'
assert not profile.get('development',False) and not profile.get('trustedRootFile')
for p in (release/'portable').rglob('*'):
 if p.is_file():
  assert not p.is_symlink()
  assert p.suffix.lower() not in {'.pfx','.p12','.pem','.key','.dpapi'}
  assert p.name.lower() not in {'server.json','host.json','viewer.json','cloudflare-turn.token','3tview.chattests.exe'}
for src,name in [(release/'3TView-Setup.exe','3TView-Setup-preview18.exe'),(release/'3TView-Portable-1.0.0-preview.18.zip','3TView-Portable-preview18.zip')]:
 dest=desktop/name
 if dest.exists():raise Exception('Will not overwrite '+str(dest))
 shutil.copyfile(src,dest);assert sha(src.read_bytes())==sha(dest.read_bytes())
 print(name,'SHA256',sha(dest.read_bytes()))
files={}
for p in (release/'server-app').rglob('*'):
 if p.is_file():
  assert not p.is_symlink()
  assert p.suffix.lower() not in {'.pfx','.p12','.pem','.key','.pdb','.dpapi'}
  assert p.name.lower() not in {'server.json','host.json','viewer.json','cloudflare-turn.token'}
  files['app/'+p.relative_to(release/'server-app').as_posix()]=p.read_bytes()
assert 'app/ThreeTView.Signaling.exe' in files
files['THIRD_PARTY_NOTICES.md']=(repo/'THIRD_PARTY_NOTICES.md').read_bytes()
for p in (repo/'licenses').glob('*.txt'):files['licenses/'+p.name]=p.read_bytes()
for name in ['LICENSE.txt','ThirdPartyNotices.txt']:
 p=repo/'.tools/dotnet10'/name
 if p.exists():files['licenses/dotnet-'+name]=p.read_bytes()
payload={'applicationVersion':'1.0.0-preview.18','gitCommit':manifest['gitCommit'],'tests':manifest['tests'],'files':[{'path':n,'bytes':len(b),'sha256':sha(b)} for n,b in sorted(files.items())]}
files['PAYLOAD.json']=json.dumps(payload,indent=2).encode()
payload_hash=sha(files['PAYLOAD.json'])
files['Update-Chat166.ps1']=(repo/'deploy/windows/Update-Chat166.ps1').read_bytes()
for filename,extra in [('1-KIEM-TRA.cmd',''),('2-CAP-NHAT.cmd',' -Apply')]:
 files[filename]=('@echo off\r\npowershell.exe -NoProfile -File "%~dp0Update-Chat166.ps1" -ExpectedManifestSha256 '+payload_hash+extra+'\r\nset "THREETVIEW_UPDATE_RESULT=%ERRORLEVEL%"\r\necho RESULT_CODE=%THREETVIEW_UPDATE_RESULT%\r\npause\r\nexit /b %THREETVIEW_UPDATE_RESULT%\r\n').encode('ascii')
serverguide='''3TView preview.18 — CHỈ DÀNH CHO QUẢN TRỊ MÁY CHỦ 166

Giải nén ZIP vào thư mục MỚI: C:\\3TView-Server166-preview18
Sau giải nén phải có C:\\3TView-Server166-preview18\\app và 1-KIEM-TRA.cmd.
Không chép file vào thư mục backend cũ. Không gửi private/server.json hoặc token.

1. Chạy 1-KIEM-TRA.cmd bằng Administrator. Chỉ kiểm tra, không đổi server.
   Gửi các dòng CURRENT_BACKEND, CURRENT_EXE, SESSION_LIMIT_MINUTES và PLAN_OK.
   Nếu lỗi hoặc Windows chặn script, dừng và gửi thông báo, không đổi policy.
2. Sau khi đã rà soát kết quả và chọn thời điểm ngắt các phiên 3TView, chạy
   2-CAP-NHAT.cmd bằng Administrator; tự nhập UPDATE-CHAT để xác nhận.
   Script kiểm tra lại PID/start time, sao lưu cấu hình và state sau khi backend
   cũ dừng; chuyển đúng listener loopback 18081, giữ nguyên mọi cấu hình/quyền.
3. Chỉ khi có PREVIEW18_BACKEND_READY mới kiểm tra
   https://3tview.ezsoft.vn/health và bắt đầu thử hai máy.
4. Giữ nguyên các thư mục cũ và backup được in ra. Nếu lỗi sau khi dừng backend,
   không tự chạy phiên bản cũ trên state mới; cần rà soát backup trước.

Không thay IIS/TLS/ANCM/firewall/trust store/TURN token hay thời hạn phiên.
Không cài dịch vụ/tự khởi động; đăng xuất hoặc khởi động lại server có thể dừng
backend theo quy trình hiện tại. Gói mới chưa được chạy trên máy 166 lúc đóng gói.
Script đã kiểm tra cú pháp, nhưng chưa xác nhận runtime cập nhật trên server.
Không coi readiness hoặc cập nhật thành công là bằng chứng video/chat Internet.
'''
files['DOC-TRUOC-VI.txt']=serverguide.encode('utf-8-sig')
files['SHA256SUMS.txt']=('\r\n'.join(sha(b)+'  '+n for n,b in sorted(files.items()))+'\r\n').encode()
dest=desktop/'3TView-Server166-preview18.zip'
with zipfile.ZipFile(dest,'x',compression=zipfile.ZIP_DEFLATED) as z:
 for n,b in files.items():z.writestr(n,b)
with zipfile.ZipFile(dest) as z:
 assert set(z.namelist())==set(files)
 for n,b in files.items():assert sha(z.read(n))==sha(b)
print(dest.name,'SHA256',sha(dest.read_bytes()))
print('SERVER_MANIFEST_SHA256',payload_hash)
print('SERVER_UPDATER_SHA256',sha(files['Update-Chat166.ps1']))
guide='''3TView preview.18 — Thử hai máy

Đây là bản Preview chưa ký số, đủ cho kiểm thử có kiểm soát; chưa đạt chứng nhận
ổn định thương mại. Chat cục bộ đã qua 130 signaling, 72 desktop và 13 CTest.
Chưa triển khai gửi file. Chưa xác nhận chat/video hai máy bằng bộ cài này.

Máy 166: dùng riêng 3TView-Server166-preview18.zip, theo DOC-TRUOC-VI.txt trong ZIP.
Kiểm tra trước, xác nhận thủ công rồi mới chuyển backend; không sửa website khác.

Hai máy khách:
1. Thoát hoàn toàn 3TView cũ ở cả hai máy. Cài cùng 3TView-Setup-preview18.exe.
   Gói self-contained: không cần tự cài .NET, CMake hay chạy PowerShell.
   Nếu dùng bản portable: giải nén ZIP vào thư mục mới, chạy 3TView.exe trong đó;
   không tách riêng EXE khỏi engine và các DLL.
2. Xác nhận góc cửa sổ là 1.0.0-preview.18, cả hai đều trực tuyến và có mật khẩu.
   Nếu vẫn dùng địa chỉ LAN cũ: Cài đặt → Dùng máy chủ mặc định của bản cài,
   đọc và tự xác nhận đổi cấu hình. Endpoint đúng: wss://3tview.ezsoft.vn/ws.
3. Ở máy xem, nhập ID/mật khẩu đang hiện của máy chia sẻ. Chọn Cân bằng để thử
   trước; chế độ này là mục tiêu thích ứng, không đảm bảo độ phân giải/FPS.
4. Máy chia sẻ tự đánh dấu Cho phép nhắn tin trong phiên, tự bấm Chấp thuận chỉ xem.
5. Xác nhận desktop thật, kéo cửa sổ/cuộn tài liệu. Mở Nhắn tin ở hai phía,
   gửi tiếng Việt, Enter, emoji; không gửi ID, mật khẩu hay nội dung riêng tư cho hỗ trợ.
6. Ngắt kết nối ở Host: Viewer phải dừng; tin cũ không phát lại sang phiên mới.
   Thử một phiên KHÔNG cấp quyền chat: không được gửi dù vẫn xem được video.
7. Nếu đen/ngắt/không chat được: cả hai bấm Lưu báo cáo lỗi, ghi phiên bản và
   thời điểm, cho biết đã chấp thuận chưa và mạng cùng/khác nhau; không gửi mật khẩu.

Thời hạn thật do cấu hình server quyết định, ứng dụng giới hạn tối đa 60 phút.
Bộ cập nhật này không tự tăng thời hạn server, không đổi PIN hay TURN token.
Không tự sửa firewall hoặc bỏ qua kiểm tra TLS. TURN hiện hỗ trợ UDP; mạng chặn
UDP vẫn là giới hạn đã biết. Chưa tuyên bố chạy ổn trên mọi mạng/thiết bị.
'''
(desktop/'3TView-HuongDan-ThuHaiMay-preview18.txt').write_text(guide,encoding='utf-8-sig')
summary={n:sha((desktop/n).read_bytes()) for n in ['3TView-Setup-preview18.exe','3TView-Portable-preview18.zip','3TView-Server166-preview18.zip','3TView-HuongDan-ThuHaiMay-preview18.txt']}
(desktop/'3TView-SHA256-preview18.txt').write_text('\r\n'.join(h+'  '+n for n,h in summary.items())+'\r\n',encoding='ascii')
(repo/'.tools/chat-preview18-package-hashes.json').write_text(json.dumps(summary,indent=2))
print('CLIENT_PUBLIC_PROFILE_AND_ARCHIVE_HASHES_VERIFIED')
