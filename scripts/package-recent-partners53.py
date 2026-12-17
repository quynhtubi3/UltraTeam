"""Validate the clean release payload and export preview.53 without overwrites."""
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import sys
import zipfile

repo = Path(__file__).resolve().parent.parent
release = Path(sys.argv[1]).resolve()
desktop = Path.home() / "Desktop"
manifest = json.loads((release / "release-manifest.json").read_text(encoding="utf-8-sig"))
assert manifest["applicationVersion"] == "1.0.0-preview.53"
assert manifest["fileVersion"] == "1.0.0.53" and not manifest["sourceDirty"]
assert manifest["tests"] == {"server": 242, "desktop": 223, "native": 25}
assert manifest["publicServiceConfigured"]

def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()

payload = {}
for item in manifest["payload"]:
    name = item["path"].replace("\\", "/")
    relative = PurePosixPath(name)
    assert not relative.is_absolute() and ".." not in relative.parts and ":" not in name
    assert name not in payload
    assert relative.suffix.lower() not in {".pfx", ".p12", ".pem", ".key", ".dpapi", ".token", ".pdb"}
    assert relative.name.lower() not in {"host.json", "viewer.json", "server.json", "secrets.json", ".env"}
    assert not relative.name.lower().endswith("tests.exe")
    path = release / "portable" / Path(*relative.parts)
    assert not path.is_symlink() and path.stat().st_size == item["bytes"]
    assert sha(path) == item["sha256"]
    payload[name] = item["sha256"]

profile = json.loads((release / "portable/service-profile.json").read_text(encoding="utf-8-sig"))
assert set(profile) == {"url", "certificateSha256", "development", "environment"}
assert profile["url"] == "wss://3tview.ezsoft.vn/ws" and profile["development"] is False
assert profile["environment"] == "production" and len(profile["certificateSha256"]) == 64
assert "engine/3TView.Network.exe" in payload and "3TView.exe" in payload

portable = release / manifest["artifacts"]["portable"]["name"]
installer = release / manifest["artifacts"]["installer"]["name"]
for path, kind in [(portable, "portable"), (installer, "installer")]:
    assert sha(path) == manifest["artifacts"][kind]["sha256"]
with zipfile.ZipFile(portable) as archive:
    entries = [item for item in archive.infolist() if not item.is_dir()]
    assert len(entries) == len(payload)
    for item in entries:
        name = item.filename.replace("\\", "/")
        assert name in payload
        with archive.open(item) as stream:
            assert hashlib.file_digest(stream, "sha256").hexdigest() == payload[name]
    assert archive.testzip() is None

copies = [(installer, desktop / "3TView-Setup-preview53.exe"),
          (portable, desktop / "3TView-Portable-preview53.zip")]
guide = desktop / "3TView-HuongDan-preview53.txt"
hashes = desktop / "3TView-SHA256-preview53.txt"
for target in [*(target for _, target in copies), guide, hashes]:
    if target.exists():
        raise RuntimeError("Refusing to overwrite " + str(target))

for original, target in copies:
    shutil.copyfile(original, target)
    assert sha(target) == sha(original)
guide.write_text((repo / "docs/preview53-guide.txt").read_text(encoding="utf-8-sig"), encoding="utf-8-sig")
outputs = {target.name: sha(target).upper() for _, target in copies}
outputs[guide.name] = sha(guide).upper()
hashes.write_text("\r\n".join(value + "  " + name for name, value in outputs.items()) + "\r\n", encoding="ascii")
(repo / ".tools/recent-partners53-hashes.json").write_text(json.dumps(outputs, indent=2), encoding="ascii")
print("PREVIEW53_EXPORT_VERIFIED payload_files=" + str(len(payload)))
for name, value in outputs.items():
    print(name + " SHA256=" + value)
