#!/usr/bin/env python3
"""Monero/P2Pool unprivilegiert mit revisionsgebundenen Downloads vorbereiten."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import urllib.request

ROOT = Path.home() / ".local/share/blueprinthub/mining"
SOURCE = Path(__file__).resolve().parent
MONERO_SHA = "ba2928962c101b609434bf8c1b43ad59ebe96c5525977284ca599d8bf0f02d10"
P2POOL_SHA = "eeab5aca0edf4756cb295c5fda5b2d5344208aecbbdcb2ffd8471dfe14e6c2c5"
SIGNER = "81AC591FE9C4B65C5806AFC3F0AF4D462A0BDF92"


def fetch(url, path):
    with urllib.request.urlopen(url, timeout=90) as response, path.open("wb") as output:
        shutil.copyfileobj(response, output)


def install_binary(url, sha, name, version, temporary):
    dest = ROOT / name
    manifest_path = ROOT / (name + "-download.json")
    if dest.exists():
        manifest = json.loads(manifest_path.read_text())
        binary = dest / manifest["binary"]
        if manifest["archive_sha256"] != sha or hashlib.sha256(binary.read_bytes()).hexdigest() != manifest["binary_sha256"]:
            raise RuntimeError(f"Bestehendes {name} hat eine unerwartete Pruefsumme.")
        return binary
    archive = temporary / (name + ".archive")
    fetch(url, archive)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != sha:
        raise RuntimeError(f"{name}: SHA256 stimmt nicht mit dem offiziellen Release ueberein.")
    unpacked = temporary / (name + "-unpacked")
    with tarfile.open(archive) as package:
        package.extractall(unpacked, filter="data")
    matches = [file for file in unpacked.rglob(name) if file.is_file()]
    if len(matches) != 1:
        raise RuntimeError(f"{name}: Programm nicht eindeutig im Archiv gefunden.")
    shutil.copytree(unpacked, dest)
    binary = dest / matches[0].relative_to(unpacked)
    binary.chmod(0o700)
    manifest_path.write_text(json.dumps({
        "version": version, "source": url, "archive_sha256": sha,
        "binary": str(binary.relative_to(dest)), "binary_sha256": hashlib.sha256(binary.read_bytes()).hexdigest(),
    }, indent=2) + "\n")
    return binary


def main():
    ROOT.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="blueprinthub-monero-") as temporary:
        work = Path(temporary)
        key, hashes, gpg_home = work / "binaryfate.asc", work / "hashes.txt", work / "gpg"
        gpg_home.mkdir(mode=0o700)
        fetch("https://raw.githubusercontent.com/monero-project/monero/master/utils/gpg_keys/binaryfate.asc", key)
        fetch("https://www.getmonero.org/downloads/hashes.txt", hashes)
        base = ["gpg", "--batch", "--homedir", str(gpg_home)]
        info = subprocess.check_output(base + ["--with-colons", "--show-keys", str(key)], text=True)
        fingerprints = [line.split(":")[9] for line in info.splitlines() if line.startswith("fpr:")]
        if SIGNER not in fingerprints:
            raise RuntimeError("Offizieller Monero-Signierschluessel hat einen unerwarteten Fingerprint.")
        subprocess.run(base + ["--import", str(key)], check=True, stdout=subprocess.DEVNULL)
        verification = subprocess.run(base + ["--status-fd", "1", "--verify", str(hashes)],
                                      check=True, capture_output=True, text=True)
        if f"[GNUPG:] VALIDSIG {SIGNER}" not in verification.stdout:
            raise RuntimeError("Monero-Hashliste nicht vom erwarteten Schluessel signiert.")
        if f"{MONERO_SHA}  monero-linux-x64-v0.18.5.4.tar.bz2" not in hashes.read_text():
            raise RuntimeError("Gepruefte Hashliste enthaelt nicht die erwartete Monero-Version.")
        monerod = install_binary(
            "https://downloads.getmonero.org/cli/monero-linux-x64-v0.18.5.4.tar.bz2",
            MONERO_SHA, "monerod", "0.18.5.4", work)
        p2pool = install_binary(
            "https://github.com/SChernykh/p2pool/releases/download/v4.18.1/p2pool-v4.18.1-linux-x64.tar.gz",
            P2POOL_SHA, "p2pool", "4.18.1", work)
        (ROOT / "monero-signature.json").write_text(json.dumps({
            "fingerprint": SIGNER, "valid_signature": True, "archive_sha256": MONERO_SHA,
            "hash_list_sha256": hashlib.sha256(hashes.read_bytes()).hexdigest(),
        }, indent=2) + "\n")
    subprocess.run([str(monerod), "--version"], check=True)
    subprocess.run([str(p2pool), "--version"], check=True)
    print("MONERO:", monerod, flush=True)
    print("P2POOL:", p2pool, flush=True)
    print("Monero-Signatur/Archiv und P2Pool-Archiv geprueft. Noch keine Dienste gestartet.", flush=True)


if __name__ == "__main__":
    main()
