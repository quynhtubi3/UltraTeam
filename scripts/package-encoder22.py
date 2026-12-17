from pathlib import Path
import hashlib, json, shutil, zipfile

repo = Path.cwd()
desktop = Path.home() / 'Desktop'
release = Path((repo / '.tools/encoder-preview22-release-root.txt').read_text(encoding='utf-8-sig').strip()) / '3TView-1.0.0-preview.22'
manifest = json.loads((release / 'release-manifest.json').read_text(encoding='utf-8-sig'))
assert manifest['applicationVersion'] == '1.0.0-preview.22' and not manifest['sourceDirty']
assert manifest['tests'] == {'server': 130, 'desktop': 74, 'native': 15}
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
copies = [(release / '3TView-Setup.exe', '3TView-Setup-preview22.exe'),
          (release / '3TView-Portable-1.0.0-preview.22.zip', '3TView-Portable-preview22.zip')]
for _, name in copies:
    if (desktop / name).exists():
        raise RuntimeError('Refusing to overwrite ' + name)
for original, name in copies:
    target = desktop / name
    shutil.copyfile(original, target)
    assert sha(original) == sha(target)
    outputs[name] = sha(target)
    print(name, 'SHA256', outputs[name])
with zipfile.ZipFile(desktop / '3TView-Portable-preview22.zip') as archive:
    assert archive.testzip() is None
guide = '''3TView preview.22 — Sửa lỗi encoder khung đầu trên C

1. Thoát hẳn bản cũ trên A và C. Cài 3TView-Setup-preview22.exe trên cả hai.
   Kiểm tra góc cửa sổ ghi 1.0.0-preview.22. Không chép riêng EXE hoặc engine.
   Nếu dùng portable, giải nén vào thư mục mới rồi chạy 3TView.exe trong đó.
2. Giữ server preview.18 trên máy 166. Không cần cập nhật server, firewall,
   chứng chỉ, TURN token hoặc thời hạn phiên cho bản sửa này.
3. Thử A xem C trước. Trên C tự chấp thuận chỉ xem. Không gửi ID/mật khẩu.
   Kiểm tra desktop thật, cuộn tài liệu, kéo cửa sổ rồi để desktop tĩnh.
4. Ngắt kết nối rồi thử C xem A, Host A tự chấp thuận. Không tự duyệt phiên.
5. Nếu còn đen hoặc tự ngắt: bấm Lưu báo cáo lỗi ở C và A ngay sau lỗi.
   Gửi hai ZIP báo cáo cùng hướng kết nối/thời điểm; không gửi cấu hình riêng.

Bản .22 bổ sung kiểm tra tỷ lệ điểm ảnh, kiểu thuộc tính, ghép thuộc tính đúng API và giải phóng output cũ trước khi đổi định dạng.\nBáo cáo C preview.20 cho thấy 0xC00D6D61 (MF_E_TRANSFORM_STREAM_CHANGE)
ở host-first-frame. Bản này thử thương lượng đầu ra H.264 tương thích có giới
hạn; nếu hardware encoder không chấp nhận, chỉ thử phần mềm một lần khi đã
được phép và chưa có khung đầu. Báo rõ fallback, không khẳng định GPU hoạt động.

Đã build Release, 130 signaling / 74 desktop / 15 CTest PASS, bao gồm kiểm thử
desktop thật -> H.264 -> giải mã -> Direct3D Present trên A. Kiểm thử MFT giả
chỉ xác nhận luồng xử lý, không thay thế kiểm tra encoder thực tế trên C.
Chưa xác nhận bản này hết lỗi A ↔ C cho tới khi thử hai máy. Preview chưa ký số.
Giới hạn TURN UDP và vấn đề giữ Event WinHTTP/WebIO vẫn cần theo dõi.
'''
(desktop / '3TView-HuongDan-preview22.txt').write_text(guide, encoding='utf-8-sig')
(desktop / '3TView-SHA256-preview22.txt').write_text('\r\n'.join(value + '  ' + name for name, value in outputs.items()) + '\r\n', encoding='ascii')
(repo / '.tools/encoder-preview22-hashes.json').write_text(json.dumps(outputs, indent=2))
print('PREVIEW22_PACKAGES_VALIDATED')
