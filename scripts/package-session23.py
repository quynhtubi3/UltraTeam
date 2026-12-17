from pathlib import Path
import hashlib, json, shutil, zipfile

repo = Path.cwd()
desktop = Path.home() / 'Desktop'
release = Path((repo / '.tools/session-preview23-release-root.txt').read_text(encoding='utf-8-sig').strip()) / '3TView-1.0.0-preview.23'
manifest = json.loads((release / 'release-manifest.json').read_text(encoding='utf-8-sig'))
assert manifest['applicationVersion'] == '1.0.0-preview.23' and not manifest['sourceDirty']
assert manifest['tests'] == {'server': 130, 'desktop': 76, 'native': 15}
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
profile = json.loads((release / 'portable/service-profile.json').read_text(encoding='utf-8-sig'))
assert profile['url'] == 'wss://3tview.ezsoft.vn/ws'
assert not profile.get('development') and not profile.get('trustedRootFile')
for path in (release / 'portable').rglob('*'):
    if path.is_file():
        assert not path.is_symlink()
        assert path.suffix.lower() not in {'.pfx', '.p12', '.pem', '.key', '.dpapi'}
        assert path.name.lower() not in {'host.json', 'viewer.json', 'server.json', 'cloudflare-turn.token'}
        assert not path.name.lower().endswith('tests.exe')
outputs = {}
copies = [(release / '3TView-Setup.exe', '3TView-Setup-preview23.exe'),
          (release / '3TView-Portable-1.0.0-preview.23.zip', '3TView-Portable-preview23.zip')]
for _, name in copies:
    if (desktop / name).exists():
        raise RuntimeError('Refusing to overwrite ' + name)
for original, name in copies:
    target = desktop / name
    shutil.copyfile(original, target)
    assert sha(original) == sha(target)
    outputs[name] = sha(target)
    print(name, 'SHA256', outputs[name])
with zipfile.ZipFile(desktop / '3TView-Portable-preview23.zip') as archive:
    assert archive.testzip() is None
guide = '''3TView preview.23 — Một con trỏ, thanh phiên và chat ở góc dưới

Thoát hẳn bản cũ rồi cài cùng preview.23 trên cả hai máy. Không chép riêng engine.
Nếu dùng portable: giải nén vào thư mục mới rồi chạy 3TView.exe trong đó.
Giữ nguyên máy chủ 166 preview.18; không đổi chứng chỉ, TURN hay firewall.

Máy chia sẻ: thanh 3TView ở góc dưới luôn báo đang chia sẻ và có nút Ngắt.
Bấm Nhắn tin để mở bảng trạng thái/chat. Bấm dấu − hoặc Thu gọn để gấp bảng.
Máy xem: bấm Thu gọn trên cửa sổ video để đưa màn hình lớn xuống taskbar,
giữ thanh 3TView ở góc dưới. Bấm phần tên 3TView để mở lại màn hình.
Bảng chat có thể mở khi video đang thu gọn. Nhắn tin chỉ gửi được khi Host cấp
quyền chat và kênh sẵn sàng; tin mới có số chưa đọc, không tự bật cửa sổ.
Ngắt luôn kết thúc phiên; thu gọn chỉ đổi giao diện, không thay đổi quyền.

Con trỏ cục bộ được ẩn trong đúng vùng video sau khi có hình; giữ con trỏ từ
desktop máy đích. Ra thanh công cụ, bảng chat hoặc viền đen thì dùng trỏ cục bộ.
Không dùng ShowCursor toàn hệ thống và không thay đổi SendInput/quyền điều khiển.

Kiểm thử tự động gồm 130 signaling, 76 desktop, 15 CTest. Chat UI đã gửi tiếng Việt
hai chiều qua ICE/DTLS/SCTP cục bộ, có kiểm tra thu gọn/mở lại và giải phóng cửa sổ.
Đây không phải kết quả kiểm thử hai máy qua Internet. Sau cài, tự chấp thuận một
phiên chỉ xem trước, sau đó chỉ cấp điều khiển/chat khi muốn kiểm thử các quyền đó.
Nếu còn hai con trỏ hoặc có lỗi: ghi hướng kết nối và Lưu báo cáo lỗi ở cả hai.
Không gửi ID, mật khẩu, token hay thư mục cấu hình riêng. Preview chưa ký số.
'''
(desktop / '3TView-HuongDan-preview23.txt').write_text(guide, encoding='utf-8-sig')
(desktop / '3TView-SHA256-preview23.txt').write_text('\r\n'.join(value + '  ' + name for name, value in outputs.items()) + '\r\n', encoding='ascii')
(repo / '.tools/session-preview23-hashes.json').write_text(json.dumps(outputs, indent=2))
print('PREVIEW23_PACKAGES_VALIDATED')
