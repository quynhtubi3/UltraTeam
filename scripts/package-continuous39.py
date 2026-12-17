"""Package tested preview.39 clients and a separately operator-approved server update."""
from pathlib import Path
import argparse
import hashlib
import json
import shutil
import subprocess
import zipfile

args = argparse.ArgumentParser()
args.add_argument('--release', type=Path, required=True)
args.add_argument('--output', type=Path, required=True)
options = args.parse_args()
repo = Path(__file__).resolve().parents[1]
release = options.release.resolve()
output = options.output.resolve()
version = '1.0.0-preview.39'
manifest = json.loads((release / 'release-manifest.json').read_text(encoding='utf-8-sig'))
if manifest['applicationVersion'] != version or manifest['tests'] != {'server': 219, 'desktop': 167, 'native': 22}:
    raise RuntimeError('Version or actual regression counts differ; review before packaging.')
dirty = subprocess.check_output(['git', '-C', str(repo), 'status', '--porcelain'], text=True).splitlines()
if any(line[3:] != 'scripts/desktop-local-e2e.ps1' for line in dirty):
    raise RuntimeError('Unreviewed source changes; preserve and review before packaging.')
commit = subprocess.check_output(['git', '-C', str(repo), 'rev-parse', 'HEAD'], text=True).strip()
if manifest['gitCommit'] != commit or manifest['sourceDirty'] != bool(dirty):
    raise RuntimeError('Release source metadata does not match the reviewed checkpoint.')
sha = lambda b: hashlib.sha256(b).hexdigest().upper()
for item in manifest['payload']:
    path = (release / 'portable' / item['path']).resolve()
    if not path.is_relative_to(release / 'portable') or sha(path.read_bytes()) != item['sha256'].upper():
        raise RuntimeError('Portable payload verification failed.')
for role in ('installer', 'portable'):
    item = manifest['artifacts'][role]
    if sha((release / item['name']).read_bytes()) != item['sha256'].upper():
        raise RuntimeError('Release archive hash mismatch.')
profile = json.loads((release / 'portable/service-profile.json').read_text(encoding='utf-8-sig'))
if profile['url'] != 'wss://3tview.ezsoft.vn/ws' or profile.get('development') or profile.get('trustedRootFile'):
    raise RuntimeError('Unexpected public service profile.')

server = release / 'server-app'
if not (server / 'ThreeTView.Signaling.exe').is_file():
    raise RuntimeError('Publish the self-contained server first.')
for folder in (release / 'portable', server):
    for path in folder.rglob('*'):
        if path.is_symlink():
            raise RuntimeError('Linked payload rejected.')
        if path.is_file() and (path.suffix.lower() in {'.pfx', '.p12', '.pem', '.key', '.dpapi', '.pdb'} or
                path.name.lower() in {'server.json', 'host.json', 'viewer.json', 'cloudflare-turn.token'} or
                path.name.lower().endswith('tests.exe')):
            raise RuntimeError('Unexpected/private payload file.')

names = ['3TView-Setup-preview39.exe', '3TView-Portable-preview39.zip',
         '3TView-CapNhat-DuyTri-preview39.zip', '3TView-HuongDan-preview39.txt', '3TView-SHA256-preview39.txt']
output.mkdir(parents=True, exist_ok=True)
if any((output / name).exists() for name in names):
    raise RuntimeError('A delivery file already exists; refusing to overwrite.')

files = {}
server_root = '3TView-Server166-preview39'
update_root = '3TView-UpdateContinuous-preview39'
payload = {'applicationVersion': version, 'sourceCommit': commit, 'files': []}
for folder, prefix in ((server, 'app'), (release / 'portable/licenses', 'licenses')):
    for path in sorted(folder.rglob('*')):
        if path.is_file():
            relative = prefix + '/' + path.relative_to(folder).as_posix()
            data = path.read_bytes()
            files[server_root + '/' + relative] = data
            payload['files'].append({'path': relative, 'sha256': sha(data)})
notice = (repo / 'THIRD_PARTY_NOTICES.md').read_bytes()
files[server_root + '/THIRD_PARTY_NOTICES.md'] = notice
payload['files'].append({'path': 'THIRD_PARTY_NOTICES.md', 'sha256': sha(notice)})
payload_bytes = json.dumps(payload, indent=2).encode('utf-8')
files[server_root + '/PAYLOAD.json'] = payload_bytes
files[server_root + '/SOURCE.txt'] = (f'{version}\r\ncommit={commit}\r\nsourceDirty={manifest["sourceDirty"]}\r\n'
    'Only the preserved local E2E runner differs; runtime source is committed.\r\n').encode('ascii')
files[update_root + '/Update-Continuous166.ps1'] = (repo / 'deploy/windows/Update-Continuous166.ps1').read_bytes()
for name, extra in (('1-KIEM-TRA.cmd', ''), ('2-CAP-NHAT.cmd', ' -Apply')):
    files[update_root + '/' + name] = ('@echo off\r\npowershell.exe -NoProfile -File "%~dp0Update-Continuous166.ps1"'
        f' -ExpectedManifestSha256 {sha(payload_bytes)}{extra}\r\n'
        'set "THREETVIEW_RESULT=%ERRORLEVEL%"\r\necho RESULT_CODE=%THREETVIEW_RESULT%\r\npause\r\nexit /b %THREETVIEW_RESULT%\r\n').encode('ascii')
guide = (repo / 'docs/preview39-guide.txt').read_bytes()
files[update_root + '/DOC-TRUOC.txt'] = guide
files[server_root + '/README-VI.txt'] = guide
server_zip = output / names[2]
with zipfile.ZipFile(server_zip, 'x', compression=zipfile.ZIP_DEFLATED) as archive:
    for name, data in sorted(files.items()):
        archive.writestr(name, data)
with zipfile.ZipFile(server_zip) as archive:
    if archive.testzip() is not None or any(archive.read(name) != data for name, data in files.items()):
        raise RuntimeError('Server bundle verification failed.')

for source, target in ((release / manifest['artifacts']['installer']['name'], output / names[0]),
                       (release / manifest['artifacts']['portable']['name'], output / names[1])):
    shutil.copyfile(source, target)
    if sha(source.read_bytes()) != sha(target.read_bytes()):
        raise RuntimeError('Delivery copy differs.')
with zipfile.ZipFile(output / names[1]) as archive:
    if archive.testzip() is not None:
        raise RuntimeError('Portable archive verification failed.')
(output / names[3]).write_bytes(guide)
hashes = {name: sha((output / name).read_bytes()) for name in names[:-1]}
(output / names[-1]).write_text('\r\n'.join(value + '  ' + name for name, value in hashes.items()) + '\r\n', encoding='ascii')
(release / 'continuous39-delivery.json').write_text(json.dumps(hashes, indent=2), encoding='utf-8')
for name, value in hashes.items():
    print(name, 'SHA256', value)
print('PREVIEW39_DELIVERY_VERIFIED; unsigned preview; no server deployment performed.')
