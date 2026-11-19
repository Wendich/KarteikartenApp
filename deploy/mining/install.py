#!/usr/bin/env python3
"""Verifizierten XMRig ohne Root-Rechte und mit Desktop-Bedienung installieren."""
import hashlib
import json
from pathlib import Path
import secrets
import shutil
import subprocess
import tarfile
import tempfile
import urllib.request

VERSION = "6.26.0"
ARCHIVE = f"xmrig-{VERSION}-linux-static-x64.tar.gz"
SHA256 = "fc6f8ae5f64e4f17481f7e3be29a1c56949f216a998414188003eae1db20c9e5"
ROOT = Path.home() / ".local/share/blueprinthub/mining"
SOURCE = Path(__file__).resolve().parent
SETTINGS = Path.home() / ".config/blueprinthub/mining.json"
FILES = ("mining.py", "miner_start.py", "wallet.py", "p2pool_runtime.py")


def main():
    ROOT.mkdir(parents=True, exist_ok=True)
    ROOT.chmod(0o700)
    binary = ROOT / "xmrig/xmrig"
    if not binary.exists():
        with tempfile.TemporaryDirectory(prefix="xmrig-install-") as temporary:
            folder = Path(temporary)
            archive = folder / ARCHIVE
            url = f"https://github.com/xmrig/xmrig/releases/download/v{VERSION}/{ARCHIVE}"
            with urllib.request.urlopen(url, timeout=60) as response, archive.open("wb") as output:
                shutil.copyfileobj(response, output)
            digest = hashlib.sha256(archive.read_bytes()).hexdigest()
            if digest != SHA256:
                raise RuntimeError("XMRig-Download stimmt nicht mit der offiziellen SHA256-Pruefsumme ueberein.")
            with tarfile.open(archive) as package:
                package.extractall(folder / "unpacked", filter="data")
            unpacked = folder / "unpacked" / f"xmrig-{VERSION}"
            if not (unpacked / "xmrig").is_file():
                raise RuntimeError("Offizielles XMRig-Paket enthaelt kein erwartetes Programm.")
            shutil.copytree(unpacked, ROOT / "xmrig")
            (ROOT / "download-manifest.json").write_text(json.dumps({
                "version": VERSION, "archive": ARCHIVE, "sha256": digest,
                "source": url, "binary_sha256": hashlib.sha256(binary.read_bytes()).hexdigest()
            }, indent=2) + "\n")
    manifest = json.loads((ROOT / "download-manifest.json").read_text())
    if manifest["sha256"] != SHA256 or hashlib.sha256(binary.read_bytes()).hexdigest() != manifest["binary_sha256"]:
        raise RuntimeError("Vorhandene XMRig-Installation hat eine unerwartete Pruefsumme.")
    binary.chmod(0o700)
    for name in FILES:
        if SOURCE / name != ROOT / name:
            shutil.copy2(SOURCE / name, ROOT / name)
        (ROOT / name).chmod(0o600)
    SETTINGS.parent.mkdir(parents=True, exist_ok=True)
    if not SETTINGS.exists():
        SETTINGS.write_text(json.dumps({
            "wallet": "", "pool": "pool.hashvault.pro:443",
            "control_token": secrets.token_urlsafe(32), "stop_at": None
        }, indent=2) + "\n")
    SETTINGS.chmod(0o600)
    units = Path.home() / ".config/systemd/user"
    units.mkdir(parents=True, exist_ok=True)
    unit = units / "blueprinthub-mining.service"
    if unit.exists() and unit.read_text() != (SOURCE / unit.name).read_text():
        raise RuntimeError("Abweichender bestehender Mining-Dienst; wird nicht ueberschrieben.")
    shutil.copy2(SOURCE / unit.name, unit)
    desktop = Path(subprocess.check_output(["xdg-user-dir", "DESKTOP"], text=True).strip())
    desktop.mkdir(parents=True, exist_ok=True)
    applications = Path.home() / ".local/share/applications"
    applications.mkdir(parents=True, exist_ok=True)
    for name, action, title in [
        ("blueprinthub-monero.desktop", "menu", "Monero Mining (XMRig)"),
        ("blueprinthub-monero-stop.desktop", "stop", "Monero Mining stoppen"),
    ]:
        entry = ("[Desktop Entry]\nVersion=1.0\nType=Application\n"
            f"Name={title}\nComment=Nachrangiges CPU-Mining, automatische KI-Pause, GPU aus\n"
            f'Exec=/usr/bin/python3 "{ROOT / "mining.py"}" {action}\n'
            "Terminal=true\nIcon=utilities-system-monitor\nCategories=System;\n"
            "StartupNotify=false\nX-BlueprintHub-Mining=true\n")
        for target in (desktop / name, applications / name):
            if target.exists() and "X-BlueprintHub-Mining=true" not in target.read_text():
                raise RuntimeError(f"Bestehende fremde Desktop-Verknuepfung wird nicht ueberschrieben: {target}")
            target.write_text(entry)
            target.chmod(0o755)
            subprocess.run(["desktop-file-validate", str(target)], check=True)
        trust = subprocess.run(["gio", "set", str(desktop / name), "metadata::trusted", "true"],
                               capture_output=True, text=True)
        if trust.returncode:
            print("HINWEIS: Desktop muss den Launcher beim ersten Oeffnen bestaetigen:", trust.stderr.strip())
    subprocess.run(["systemd-analyze", "--user", "verify", str(unit)], check=True)
    subprocess.run(["systemctl", "--user", "daemon-reload"], check=True)
    subprocess.run([str(binary), "--version"], check=True)
    subprocess.run(["python3", str(ROOT / "mining.py"), "probe"], check=True)
    print("INSTALLIERT: XMRig mit offiziellen SHA256-Pruefsummen, Desktop-Menue und Stop-Verknuepfung.")
    print("Ohne eigene Wallet wird KEIN Pool-Mining gestartet. Noch kein Autostart aktiviert.")


if __name__ == "__main__":
    main()
