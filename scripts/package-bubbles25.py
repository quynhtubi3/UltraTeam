from pathlib import Path
import hashlib, json, shutil, zipfile

repo = Path.cwd()
desktop = Path.home() / 'Desktop'
release = Path((repo / '.tools/bubbles-preview25-release-root.txt').read_text(encoding='utf-8-sig').strip()) / '3TView-1.0.0-preview.25'
manifest = json.loads((release / 'release-manifest.json').read_text(encoding='utf-8-sig'))
assert manifest['applicationVersion'] == '1.0.0-preview.25' and not manifest['sourceDirty']
assert manifest['tests'] == {'server': 130, 'desktop': 82, 'native': 15}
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
copies = [(release / '3TView-Setup.exe', '3TView-Setup-preview25.exe'),
          (release / '3TView-Portable-1.0.0-preview.25.zip', '3TView-Portable-preview25.zip')]
for _, name in copies:
    if (desktop / name).exists():
        raise RuntimeError('Refusing to overwrite ' + name)
for original, name in copies:
    target = desktop / name
    shutil.copyfile(original, target)
    assert sha(original) == sha(target)
    outputs[name] = sha(target)
    print(name, 'SHA256', outputs[name])
with zipfile.ZipFile(desktop / '3TView-Portable-preview25.zip') as archive:
    assert archive.testzip() is None
guide = (repo / 'docs/preview25-guide.txt').read_text(encoding='utf-8-sig')
(desktop / '3TView-HuongDan-preview25.txt').write_text(guide, encoding='utf-8-sig')
(desktop / '3TView-SHA256-preview25.txt').write_text('\r\n'.join(value + '  ' + name for name, value in outputs.items()) + '\r\n', encoding='ascii')
(repo / '.tools/bubbles-preview25-hashes.json').write_text(json.dumps(outputs, indent=2))
print('PREVIEW25_PACKAGES_VALIDATED')
