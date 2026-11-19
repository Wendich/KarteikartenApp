#!/usr/bin/env python3
"""Revisionsgebundener, fortsetzbarer Download der gewuenschten GGUF-Quantisierung."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import subprocess
import time

REPO = "unsloth/Qwen3.5-122B-A10B-GGUF"
REVISION = "51eab4d59d53f573fb9206cb3ce613f1d0aa392b"
ZIEL = Path("/srv/models/qwen35-122b-ud-q4-k-xl")
TEILE = [
    ("Qwen3.5-122B-A10B-UD-Q4_K_XL-00001-of-00003.gguf", 10943552,
     "467c9bd92ea518539cf75bf5a5fbfbd35e9a0b40d766ccaa67bf120e12041df3"),
    ("Qwen3.5-122B-A10B-UD-Q4_K_XL-00002-of-00003.gguf", 49640779424,
     "ecdbd42d43b0df9fa0ef9a584e09e95a43966ef03a122aba0b87a99d44d9ad98"),
    ("Qwen3.5-122B-A10B-UD-Q4_K_XL-00003-of-00003.gguf", 27378273056,
     "13300e0f059e6fa21aa0fabde2a554f9deea366c0e54f268045769b214b28c97"),
]


def herunterladen(teil):
    name, groesse, sha = teil
    pfad = ZIEL / name
    temp = ZIEL / (name + ".partial")
    if not pfad.exists():
        url = f"https://huggingface.co/{REPO}/resolve/{REVISION}/UD-Q4_K_XL/{name}?download=true"
        letzter_fehler = None
        for versuch in range(1, 7):
            print(f"{name}: Download/Fortsetzung, Versuch {versuch}", flush=True)
            prozess = subprocess.Popen([
                "curl", "--fail", "--location", "--silent", "--show-error",
                "--retry", "5", "--retry-delay", "10", "--connect-timeout", "30",
                "--speed-time", "180", "--speed-limit", "1024", "--continue-at", "-",
                "--output", str(temp), url,
            ])
            try:
                while prozess.poll() is None:
                    try:
                        code = prozess.wait(timeout=120)
                    except subprocess.TimeoutExpired:
                        fertig = temp.stat().st_size if temp.exists() else 0
                        print(f"{name}: {fertig / 1e9:.2f} / {groesse / 1e9:.2f} GB", flush=True)
                    else:
                        break
                if prozess.returncode == 0 and temp.stat().st_size == groesse:
                    break
                letzter_fehler = f"curl={prozess.returncode}, Groesse={temp.stat().st_size if temp.exists() else 0}"
                print(f"{name}: Download noch unvollstaendig ({letzter_fehler}).", flush=True)
                time.sleep(15)
            finally:
                if prozess.poll() is None:
                    prozess.terminate()
                    prozess.wait(timeout=15)
        else:
            raise RuntimeError(f"{name}: Download fehlgeschlagen: {letzter_fehler}")
        pruefen(temp, groesse, sha)
        temp.replace(pfad)
    else:
        pruefen(pfad, groesse, sha)
    print(f"{name}: Groesse und SHA256 stimmen.", flush=True)


def pruefen(pfad, groesse, sha):
    if pfad.stat().st_size != groesse:
        raise RuntimeError(f"Falsche Dateigroesse: {pfad.name}")
    digest = hashlib.sha256()
    with pfad.open("rb") as quelle:
        while block := quelle.read(8 * 1024 * 1024):
            digest.update(block)
    if digest.hexdigest() != sha:
        raise RuntimeError(f"SHA256-Pruefung fehlgeschlagen: {pfad.name}")


def main():
    ZIEL.mkdir(exist_ok=True)
    with ThreadPoolExecutor(max_workers=3) as pool:
        list(pool.map(herunterladen, TEILE))
    manifest = {"repository": REPO, "revision": REVISION, "quantization": "UD-Q4_K_XL",
                "bytes": sum(t[1] for t in TEILE),
                "files": [{"name": n, "bytes": b, "sha256": h} for n, b, h in TEILE]}
    (ZIEL / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print(f"Alle 3 Modellteile geprueft: {manifest['bytes'] / 1e9:.2f} GB.", flush=True)


if __name__ == "__main__":
    main()
