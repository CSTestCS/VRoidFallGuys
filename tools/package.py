"""Builds the release zip: python3 tools/package.py <BepInEx IL2CPP zip> <VRoidFallGuys.dll>"""
import sys, zipfile
from pathlib import Path

loader, plugin = map(Path, sys.argv[1:3])
root = Path(__file__).resolve().parent.parent
pkg = root / "package"
out = root / "release" / "VRoidFallGuys.zip"
out.parent.mkdir(exist_ok=True)
mod = "BepInEx/plugins/VRoidFallGuys/"

with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    def put(name, data):
        info = zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0))
        info.compress_type = zipfile.ZIP_DEFLATED
        z.writestr(info, data)

    with zipfile.ZipFile(loader) as src:
        for e in src.infolist():
            if not e.is_dir() and e.filename != "changelog.txt":
                put(e.filename, src.read(e))
    put("FallGuys_client.ini", (pkg / "FallGuys_client.ini").read_bytes())
    put("BepInEx/config/BepInEx.cfg", (pkg / "BepInEx.cfg").read_bytes())
    put(mod + "VRoidFallGuys.dll", plugin.read_bytes())
    put(mod + "THIRD-PARTY.txt", (pkg / "THIRD-PARTY.txt").read_bytes())
    put(mod + "Avatars/Avatars can go here.txt", b"Optional: .vrm files in this folder are where the F8 window opens.\r\n")
    put("VRoidFallGuys README.txt", (pkg / "README.txt").read_bytes())
print(out, out.stat().st_size // 1024, "KB")
