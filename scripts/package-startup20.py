from pathlib import Path
import hashlib,json,shutil,zipfile
repo=Path.cwd();desktop=Path.home()/'Desktop'
release=Path((repo/'.tools/startup-preview20-release-root.txt').read_text(encoding='utf-8-sig').strip())/'3TView-1.0.0-preview.20'
manifest=json.loads((release/'release-manifest.json').read_text(encoding='utf-8-sig'))
assert manifest['applicationVersion']=='1.0.0-preview.20' and not manifest['sourceDirty']
assert manifest['tests']=={'server':130,'desktop':74,'native':14}
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
profile=json.loads((release/'portable/service-profile.json').read_text(encoding='utf-8-sig'))
assert profile['url']=='wss://3tview.ezsoft.vn/ws' and not profile.get('development') and not profile.get('trustedRootFile')
for p in (release/'portable').rglob('*'):
 if p.is_file():
  assert not p.is_symlink()
  assert p.suffix.lower() not in {'.pfx','.p12','.pem','.key','.dpapi'}
  assert p.name.lower() not in {'host.json','viewer.json','server.json','cloudflare-turn.token','3tview.staticrecoverytests.exe','3tview.chattests.exe'}
outputs={}
for original,name in [(release/'3TView-Setup.exe','3TView-Setup-preview20.exe'),(release/'3TView-Portable-1.0.0-preview.20.zip','3TView-Portable-preview20.zip')]:
 target=desktop/name
 if target.exists():raise RuntimeError('Refusing to overwrite '+str(target))
 shutil.copyfile(original,target);assert sha(original)==sha(target)
 outputs[name]=sha(target)
 print(name,'SHA256',outputs[name])
with zipfile.ZipFile(desktop/'3TView-Portable-preview20.zip') as z:
 assert z.testzip() is None
guide='''3TView preview.20 — Sửa watchdog khung đầu và bổ sung chẩn đoán

Thoát hoàn toàn bản cũ trên A và C. Cài cùng 3TView-Setup-preview20.exe trên cả hai.
Kiểm tra dòng phiên bản là 1.0.0-preview.20. Không chỉ chép riêng engine hoặc EXE.
Nếu dùng portable, giải nén vào thư mục mới rồi chạy 3TView.exe trong đó.

Giữ signaling preview.18 đang chạy trên máy 166. KHÔNG cần cập nhật server,
không đổi firewall, TLS, token TURN hoặc thời hạn phiên cho bản sửa này.

Bản sửa giữ đủ thời hạn khởi đầu 15 giây khi chưa giải mã khung nào; watchdog
phục hồi 5 giây chỉ áp dụng sau khi đã giải mã. Không vô hiệu timeout hoặc quyền.
Giữ bản sửa IDR từ NV12 desktop thật của preview.19. Bổ sung giai đoạn lỗi,
HRESULT và bộ đếm RTP/drop vào báo cáo an toàn, không ghi exception text/token.
Lỗi C dừng sau 0,56 giây vẫn chưa có đủ chi tiết từ nhật ký cũ để kết luận gốc.

Thử A xem C trước: Host C tự chấp thuận chỉ xem. Kiểm tra có desktop thật,
cuộn tài liệu và để desktop tĩnh. Sau đó ngắt, thử C xem A với Host A tự duyệt.
Nếu còn đen/ngắt: bấm Lưu báo cáo lỗi trên cả hai ngay sau lỗi, gửi hai ZIP
và hướng kết nối/thời điểm. Không gửi ID, PIN, token hoặc thư mục cấu hình.

Hồi quy: 130 signaling, 74 desktop, 14 CTest PASS. Bộ cài Preview chưa ký số;
chưa bảo đảm hoạt động trên mọi mạng/hardware, chưa có truyền file.
Mạng chặn UDP vẫn là giới hạn; không bỏ kiểm tra chứng chỉ để thử kết nối.
'''
(desktop/'3TView-HuongDan-preview20.txt').write_text(guide,encoding='utf-8-sig')
(desktop/'3TView-SHA256-preview20.txt').write_text('\r\n'.join(h+'  '+n for n,h in outputs.items())+'\r\n',encoding='ascii')
(repo/'.tools/static-recovery-preview20-hashes.json').write_text(json.dumps(outputs,indent=2))
print('PREVIEW20_PACKAGES_VALIDATED')
