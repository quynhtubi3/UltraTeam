from pathlib import Path
import hashlib,zipfile
repo=Path.cwd(); desktop=Path.home()/'Desktop'
files={'Update-OneToMany166.ps1': (repo/'deploy/windows/Update-OneToMany166.ps1').read_bytes()}
for name,extra in [('1-KIEM-TRA.cmd',''),('2-CAP-NHAT.cmd',' -Apply')]:
    files[name]=('@echo off\r\npowershell.exe -NoProfile -File "%~dp0Update-OneToMany166.ps1"'+extra+'\r\nset "THREETVIEW_RESULT=%ERRORLEVEL%"\r\necho RESULT_CODE=%THREETVIEW_RESULT%\r\npause\r\nexit /b %THREETVIEW_RESULT%\r\n').encode('ascii')
files['DOC-TRUOC.txt']=('3TView 1:N server update helper\r\n'
    'Extract ONLY to C:\\3TView-Update1N-preview35. Server package must already be at C:\\3TView-Server166-preview35.\r\n'
    '1-KIEM-TRA.cmd is PLAN ONLY. Send its safe summary before applying.\r\n'
    '2-CAP-NHAT.cmd disconnects existing 3TView sessions; operator must type UPDATE-1N.\r\n'
    'Only quota fields change: maxSessionsPerViewer=4 / maxViewersPerHost=1. SessionSeconds stays unchanged.\r\n'
    'Backs up original config and stopped state inside protected private folder, rechecks PID/start time and listener.\r\n'
    'Keeps TLS/TURN credentials and existing IIS/firewall/trust/services unchanged. No autoapproval.\r\n'
    'No autostart installed. Old launch helpers can restart old binaries: do not run them after update.\r\n'
    'On failure do not run an old binary on state touched by a new binary; keep backups and request review.\r\n'
    'Parser and 7 configuration transformation checks passed on A; actual server166 update remains UNVERIFIED.\r\n').encode('utf-8-sig')
sha=lambda b: hashlib.sha256(b).hexdigest().upper()
files['SHA256SUMS.txt']=('\r\n'.join(sha(b)+'  '+n for n,b in sorted(files.items()))+'\r\n').encode('ascii')
output=desktop/'3TView-Update1N-preview35.zip'
with zipfile.ZipFile(output,'x',compression=zipfile.ZIP_DEFLATED) as a:
    for n,b in files.items(): a.writestr(n,b)
with zipfile.ZipFile(output) as a:
    assert a.testzip() is None
    assert all(a.read(n)==b for n,b in files.items())
print(output.name, 'SHA256', sha(output.read_bytes()))
