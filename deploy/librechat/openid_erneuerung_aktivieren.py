#!/usr/bin/env python3
"""Abgestimmte Token-Laufzeiten und native OpenID-Erneuerung ohne Cache aktivieren."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import time
import urllib.request

from gateway_aktivieren import aufnahme_sperren


HOME = Path.home()
QUELLE = Path(__file__).resolve().parent
RUNTIME = HOME / ".local/share/blueprinthub/librechat"
ENV = HOME / ".config/blueprinthub/librechat.env"
VARIABLE = "OPENID_REUSE_MAX_SESSION_AGE_MS"


def umgebung_schreiben(inhalt):
    zwischen = ENV.with_name(f"{ENV.name}.neu-{os.getpid()}")
    try:
        with zwischen.open("xb") as f:
            os.fchmod(f.fileno(), 0o600)
            f.write(inhalt)
            f.flush()
            os.fsync(f.fileno())
        zwischen.replace(ENV)
    finally:
        zwischen.unlink(missing_ok=True)


def librechat_starten():
    subprocess.run(["docker", "compose", "up", "-d", "--no-deps", "--force-recreate", "api"],
                   cwd=RUNTIME, check=True)
    for _ in range(90):
        try:
            with urllib.request.urlopen("http://127.0.0.1:3080/api/config", timeout=5) as response:
                if response.status == 200:
                    return
        except OSError:
            time.sleep(1)
    raise RuntimeError("LibreChat wurde nach der Aktualisierung nicht bereit.")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--nur-pruefen", action="store_true")
    args = parser.parse_args()
    if not (RUNTIME / ".env").is_symlink() or (RUNTIME / ".env").resolve() != ENV:
        raise RuntimeError("Unerwartete LibreChat-Umgebungsdatei; keine Aenderung.")
    vorher = ENV.read_bytes()
    zeilen = vorher.decode().splitlines(keepends=True)
    treffer = [i for i, z in enumerate(zeilen) if z.startswith(VARIABLE + "=")]
    if len(treffer) > 1:
        raise RuntimeError("Doppelte OpenID-Cache-Konfiguration; keine Aenderung.")
    if treffer:
        zeilen[treffer[0]] = f"{VARIABLE}=0\n"
    else:
        if zeilen and not zeilen[-1].endswith("\n"):
            zeilen[-1] += "\n"
        zeilen.append(f"{VARIABLE}=0\n")
    nachher = "".join(zeilen).encode()
    befehl = ["python3", str(QUELLE / "gateway_aktivieren.py")]
    if args.nur_pruefen:
        befehl.append("--nur-pruefen")
    subprocess.run(befehl, check=True)
    if args.nur_pruefen:
        print("OpenID-Aktualisierung geprueft; kein produktiver Dienst geaendert.")
        return
    zugang, intake = aufnahme_sperren(300)
    try:
        if ENV.read_bytes() != vorher:
            raise RuntimeError("Private Konfiguration zwischenzeitlich geaendert; Abbruch.")
        backup = ENV.parent / f"openid-erneuerung-vorher-{time.time_ns()}"
        backup.mkdir(mode=0o700)
        shutil.copy2(ENV, backup / ENV.name)
        try:
            umgebung_schreiben(nachher)
            librechat_starten()
            subprocess.run(["docker", "exec", "blueprinthub-librechat-api-1", "node", "-e",
                            f"if(process.env.{VARIABLE} !== '0')process.exit(1)"], check=True)
        except (OSError, RuntimeError, subprocess.SubprocessError):
            umgebung_schreiben(vorher)
            librechat_starten()
            raise
    finally:
        intake.close()
        zugang.close()
    print("OpenID-Erneuerung aktiv: ID 10 Minuten, Modellzugriff 15 Minuten, kein Sitzungstoken-Cache.")


if __name__ == "__main__":
    main()
