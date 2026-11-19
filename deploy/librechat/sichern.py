#!/usr/bin/env python3
"""LibreChat-Daten fuer das bereits verschluesselte USB-Vollbackup exportieren."""
import argparse
import gzip
import json
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess


def sichern(ziel):
    home = Path.home()
    runtime = home / ".local/share/blueprinthub/librechat"
    konfiguration = json.loads((home / ".config/blueprinthub/librechat.json").read_text())["LibreChat"]
    ziel.mkdir(mode=0o700, parents=True)
    with sqlite3.connect(f"file:{konfiguration['Datenbank']}?mode=ro", uri=True) as quelle:
        with sqlite3.connect(ziel / "identitaet.db") as kopie:
            quelle.backup(kopie)
            if kopie.execute("PRAGMA integrity_check").fetchone()[0] != "ok":
                raise RuntimeError("LibreChat-Identitaetsdatenbank ist beschaedigt.")

    basis = ["docker", "compose", "--project-directory", str(runtime)]
    with (ziel / "mongo.archive.gz").open("wb") as archiv:
        subprocess.run(basis + ["exec", "-T", "mongodb", "sh", "-c",
            'exec mongodump --username "$MONGO_INITDB_ROOT_USERNAME" '
            '--password "$MONGO_INITDB_ROOT_PASSWORD" --authenticationDatabase admin '
            '--db LibreChat --archive --gzip'], check=True, stdout=archiv, timeout=300)
    with gzip.open(ziel / "mongo.archive.gz", "rb") as archiv:
        while archiv.read(1024 * 1024):
            pass

    for name in ("uploads", "skills"):
        quelle = runtime / name
        if quelle.is_symlink() or any(p.is_symlink() for p in quelle.rglob("*")):
            raise RuntimeError("Symbolischer Link in LibreChat-Dateidaten: " + name)
        shutil.copytree(quelle, ziel / name)
    for name in ("compose.yaml", "librechat.yaml"):
        shutil.copy2(runtime / name, ziel / name)
    subprocess.run(basis + ["cp", "api:/app/client/public/images", str(ziel / "images")],
                   check=True, timeout=120)
    print("LibreChat: MongoDB-Export, SQLite-Snapshot und Dateien gesichert; private Schluessel liegen im Konfigurationsbackup.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ziel", type=Path)
    args = parser.parse_args()
    os.umask(0o077)
    sichern(args.ziel)
