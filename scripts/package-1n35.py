"""Copy a clean, tested release and a separate non-deploying server archive."""
from pathlib import Path
import hashlib
import json
import shutil
import zipfile

repo = Path.cwd()
desktop = Path.home() / 'Desktop'
release = Path((repo / '.tools/1n-preview35-release-root.txt').read_text(encoding='utf-8-sig').strip()) / '3TView-1.0.0-preview.35'
manifest = json.loads((release / 'release-manifest.json').read_text(encoding='utf-8-sig'))
assert manifest['applicationVersion'] == '1.0.0-preview.35' and not manifest['sourceDirty']
assert manifest['tests'] == {'server': 150, 'desktop': 137, 'native': 17}
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
profile = json.loads((release / 'portable/service-profile.json').read_text(encoding='utf-8-sig'))
assert profile['url'] == 'wss://3tview.ezsoft.vn/ws'
assert not profile.get('development') and not profile.get('trustedRootFile')
server = release / 'server-app'
assert (server / 'ThreeTView.Signaling.exe').is_file()
for directory in (release / 'portable', server):
    for path in directory.rglob('*'):
        assert not path.is_symlink()
        if path.is_file():
            assert path.suffix.lower() not in {'.pfx', '.p12', '.pem', '.key', '.dpapi'}
            assert path.name.lower() not in {'host.json', 'viewer.json', 'server.json', 'cloudflare-turn.token'}
            assert not path.name.lower().endswith('tests.exe')
copies = [(release / '3TView-Setup.exe', '3TView-Setup-preview35.exe'),
          (release / '3TView-Portable-1.0.0-preview.35.zip', '3TView-Portable-preview35.zip')]
names = [name for _, name in copies] + ['3TView-Server166-preview35.zip', '3TView-HuongDan-preview35.txt', '3TView-SHA256-preview35.txt']
for name in names:
    if (desktop / name).exists():
        raise RuntimeError('Refusing to overwrite ' + name)
outputs = {}
for original, name in copies:
    target = desktop / name
    shutil.copyfile(original, target)
    assert sha(original) == sha(target)
    outputs[name] = sha(target)
with zipfile.ZipFile(desktop / '3TView-Portable-preview35.zip') as archive:
    assert archive.testzip() is None
server_manifest = {'applicationVersion': '1.0.0-preview.35', 'sourceCommit': manifest.get('gitCommit', manifest.get('sourceCommit')), 'files': []}
server_zip = desktop / '3TView-Server166-preview35.zip'
with zipfile.ZipFile(server_zip, 'x', compression=zipfile.ZIP_DEFLATED) as archive:
    for directory, prefix in [(server, 'app'), (release / 'portable/licenses', 'licenses')]:
        for path in sorted(directory.rglob('*')):
            if path.is_file():
                name = prefix + '/' + path.relative_to(directory).as_posix()
                archive.write(path, name)
                server_manifest['files'].append({'path': name, 'sha256': sha(path)})
    notice = release / 'portable/THIRD_PARTY_NOTICES.md'
    assert notice.is_file()
    archive.write(notice, notice.name)
    server_manifest['files'].append({'path': notice.name, 'sha256': sha(notice)})
    archive.writestr('PAYLOAD.json', json.dumps(server_manifest, indent=2))
    archive.writestr('README-VI.txt', ('Server preview35: CHI CHUAN BI, KHONG TU CAP NHAT.\n'
        'Giai nen vao thu muc moi, khong ghi de C:\\3TView-IIS443 hoac state dang chay.\n'
        'Kiem tra PAYLOAD.json; validate-config chi kiem tra, khong bat listener.\n'
        'Khong co credential, PFX, TURN token hay updater trong goi nay.\n'
        'Can ra soat backend hien tai va sao luu state khi da dung backend truoc khi doi binary.\n'
        'Quota mac dinh van 1/1. 1:N can operator duyet maxSessionsPerViewer=4, maxViewersPerHost=1.\n'
        'Khong doi sessionSeconds, TLS, TURN, IIS, firewall. Khong chay 2 backend cung state.\n'))
with zipfile.ZipFile(server_zip) as archive:
    assert archive.testzip() is None
outputs[server_zip.name] = sha(server_zip)
(desktop / '3TView-HuongDan-preview35.txt').write_text((repo / 'docs/preview35-guide.txt').read_text(encoding='utf-8'), encoding='utf-8-sig')
(desktop / '3TView-SHA256-preview35.txt').write_text('\r\n'.join(value + '  ' + name for name, value in outputs.items()) + '\r\n', encoding='ascii')
(repo / '.tools/1n-preview35-hashes.json').write_text(json.dumps(outputs, indent=2))
for name, value in outputs.items():
    print(name, 'SHA256', value)
print('PREVIEW35_PACKAGES_VALIDATED; server archive is preparation only')
