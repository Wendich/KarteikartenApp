#!/usr/bin/env python3
"""Revisionsgebundener, fortsetzbarer Download der freigegebenen GGUF-Modelle mit SHA256-Pruefung.

Aufruf:  python3 modelle-herunterladen.py [devstral24b] [gptoss120b] [qwen35b] [gemma26b]   (ohne Argument: alle)
Jeder Zielordner unter /srv/models muss existieren und dem Serverbenutzer gehoeren:
  sudo install -d -o "$USER" -g "$USER" /srv/models/<ordner>
Nach erfolgreicher Pruefung entsteht im Ordner manifest.json, das modellwechsel.py verlangt.
"""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import time

MODELLE = {
    "devstral24b": {
        "repo": "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF",
        "revision": "6e458b8add42681bfd023de5eab93637694aaf82",
        "quantisierung": "Q4_K_M",
        "ordner": "devstral-small-2-24b-q4-k-m",
        "dateien": [("Devstral-Small-2-24B-Instruct-2512-Q4_K_M.gguf", 14334446752,
                     "d14ba9edee1bb4c4996a726deb81e49ae81800a3216f0774634238c380aee496")],
    },
    "gptoss120b": {
        "repo": "ggml-org/gpt-oss-120b-GGUF",
        "revision": "f59990363fbbb67f01bce03e5e7bf0929e3e320b",
        "quantisierung": "MXFP4",
        "ordner": "gpt-oss-120b-mxfp4",
        "dateien": [("gpt-oss-120b-MXFP4.gguf", 63387346208,
                     "582bd40f6886200101f4c4ed9f25f3fe80cc14c86e9e2b37746cd8904a0c622d")],
    },
    # Nur für die KI-Karteikarten: passt ganz auf die Radeon VII (16 GB) und ist dadurch sehr schnell.
    "gemma26b": {
        "repo": "unsloth/gemma-4-26B-A4B-it-GGUF",
        "revision": "c099eb48e663fd284577b04978a94ffccb261841",
        "quantisierung": "UD-Q3_K_XL",
        "ordner": "gemma4-26b-a4b-q3-k-xl",
        "dateien": [("gemma-4-26B-A4B-it-UD-Q3_K_XL.gguf", 12907280096,
                     "90a918830420e6a36e01c0d219e563f1d0ca7f223dffd90ad4e02ef4f3253fde")],
    },
    "qwen35b": {
        "repo": "unsloth/Qwen3.5-35B-A3B-GGUF",
        "revision": "bc014a17be43adabd7066b7a86075ff935c6a4e2",
        "quantisierung": "Q6_K",
        "ordner": "qwen35-35b-a3b-q6-k",
        "dateien": [("Qwen3.5-35B-A3B-Q6_K.gguf", 28852861568,
                     "56ddab06cc049b66fee8cff294c0b0e5e848f3381ed0da1a3a16a7bd80e8280a")],
    },
}
BASIS = Path("/srv/models")


def pruefen(pfad, groesse, sha):
    if pfad.stat().st_size != groesse:
        raise RuntimeError(f"Falsche Dateigroesse: {pfad.name}")
    digest = hashlib.sha256()
    with pfad.open("rb") as quelle:
        while block := quelle.read(8 * 1024 * 1024):
            digest.update(block)
    if digest.hexdigest() != sha:
        raise RuntimeError(f"SHA256-Pruefung fehlgeschlagen: {pfad.name}")


def herunterladen(modell, ziel, name, groesse, sha):
    pfad = ziel / name
    if pfad.exists():
        pruefen(pfad, groesse, sha)
        print(f"{name}: bereits vorhanden, Groesse und SHA256 stimmen.", flush=True)
        return
    temp = ziel / (name + ".partial")
    url = f"https://huggingface.co/{modell['repo']}/resolve/{modell['revision']}/{name}?download=true"
    letzter_fehler = None
    for versuch in range(1, 9):
        print(f"{name}: Download/Fortsetzung, Versuch {versuch}", flush=True)
        prozess = subprocess.Popen([
            "curl", "--fail", "--location", "--silent", "--show-error",
            "--retry", "5", "--retry-delay", "10", "--connect-timeout", "30",
            "--speed-time", "180", "--speed-limit", "1024", "--continue-at", "-",
            "--output", str(temp), url,
        ])
        try:
            while True:
                try:
                    prozess.wait(timeout=120)
                    break
                except subprocess.TimeoutExpired:
                    fertig = temp.stat().st_size if temp.exists() else 0
                    print(f"{name}: {fertig / 1e9:.2f} / {groesse / 1e9:.2f} GB", flush=True)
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
    print(f"{name}: pruefe SHA256 …", flush=True)
    pruefen(temp, groesse, sha)
    temp.replace(pfad)
    print(f"{name}: Groesse und SHA256 stimmen.", flush=True)


def modell_laden(kurz):
    modell = MODELLE[kurz]
    ziel = BASIS / modell["ordner"]
    if not ziel.is_dir():
        raise RuntimeError(f"Zielordner fehlt: {ziel} (sudo install -d -o $USER -g $USER {ziel})")
    for name, groesse, sha in modell["dateien"]:
        herunterladen(modell, ziel, name, groesse, sha)
    manifest = {"repository": modell["repo"], "revision": modell["revision"],
                "quantization": modell["quantisierung"],
                "bytes": sum(d[1] for d in modell["dateien"]),
                "files": [{"name": n, "bytes": b, "sha256": h} for n, b, h in modell["dateien"]]}
    datei = ziel / "manifest.json"
    datei.write_text(json.dumps(manifest, indent=2) + "\n")
    datei.chmod(0o600)
    print(f"{kurz}: fertig und geprueft ({manifest['bytes'] / 1e9:.2f} GB).", flush=True)


def main():
    auswahl = sys.argv[1:] or list(MODELLE)
    unbekannt = [a for a in auswahl if a not in MODELLE]
    if unbekannt:
        raise SystemExit(f"Unbekannt: {', '.join(unbekannt)}; erlaubt: {', '.join(MODELLE)}")
    fehler = []
    with ThreadPoolExecutor(max_workers=3) as pool:
        for kurz, zukunft in [(k, pool.submit(modell_laden, k)) for k in auswahl]:
            try:
                zukunft.result()
            except Exception as e:  # anderen Downloads weiterlaufen lassen
                fehler.append(f"{kurz}: {e}")
    if fehler:
        raise SystemExit("Fehlgeschlagen:\n  " + "\n  ".join(fehler))
    print("Alle gewaehlten Modelle heruntergeladen und geprueft.", flush=True)


if __name__ == "__main__":
    main()
