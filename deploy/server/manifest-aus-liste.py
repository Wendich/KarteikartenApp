#!/usr/bin/env python3
"""Schreibt das Pruefmanifest (manifest.json) fuer ein selbst geladenes Modell.

Hintergrund: modellwechsel.py verlangt neben der GGUF-Datei ein manifest.json im Modellordner
und vergleicht Repo, Revision, Quantisierung, Dateinamen, Groessen und sha256 damit. Modelle,
die mit modelle-herunterladen.py kamen, haben es schon. Die drei grossen Modelle vom
Dezember 2026 wurden stattdessen mit ~/.local/share/blueprinthub/modelle-laden/laden.sh
geholt; dieses Skript macht aus dessen <name>.json dasselbe Manifest. Die Pruefsummen werden
dabei nicht neu gerechnet - laden.sh hat jede Datei schon nach dem Laden geprueft.

Aufruf:  python3 manifest-aus-liste.py qwen3-235b-a22b-q3-k-xl [weitere Ordnernamen]
         python3 manifest-aus-liste.py --alle
         python3 manifest-aus-liste.py --pruefen <Ordnername>   (nur vergleichen)
"""
import argparse
import json
from pathlib import Path
import sys

QUELLE = Path.home() / ".local/share/blueprinthub/modelle-laden"
MODELLE = Path("/srv/models")


def manifest_bauen(angaben):
    dateien = [{"name": d["name"], "bytes": d["groesse"], "sha256": d["sha256"]}
               for d in angaben["dateien"]]
    return {
        "repository": angaben["repo"],
        "revision": angaben["revision"],
        "quantization": angaben["quant"],
        "bytes": sum(d["bytes"] for d in dateien),
        "files": dateien,
    }


def einer(ordnername, nur_pruefen):
    quelle = QUELLE / f"{ordnername}.json"
    if not quelle.is_file():
        print(f"  {ordnername}: keine Ladebeschreibung in {quelle}", file=sys.stderr)
        return False
    angaben = json.loads(quelle.read_text(encoding="utf-8"))
    ziel_ordner = MODELLE / angaben.get("ordner", ordnername)
    if not ziel_ordner.is_dir():
        print(f"  {ordnername}: Modellordner fehlt: {ziel_ordner}", file=sys.stderr)
        return False

    manifest = manifest_bauen(angaben)

    # Die Groessen muessen zu dem passen, was wirklich auf der Platte liegt - sonst waere das
    # Manifest eine Behauptung ueber Dateien, die es so nicht gibt.
    for datei in manifest["files"]:
        pfad = ziel_ordner / datei["name"]
        if not pfad.is_file():
            print(f"  {ordnername}: Datei fehlt: {datei['name']}", file=sys.stderr)
            return False
        if pfad.stat().st_size != datei["bytes"]:
            print(f"  {ordnername}: {datei['name']} ist {pfad.stat().st_size} Bytes gross, "
                  f"die Liste sagt {datei['bytes']}", file=sys.stderr)
            return False

    ziel = ziel_ordner / "manifest.json"
    neu = json.dumps(manifest, indent=2, ensure_ascii=False) + "\n"
    if ziel.is_file() and ziel.read_text(encoding="utf-8") == neu:
        print(f"  {ordnername}: Manifest ist schon richtig.")
        return True
    if nur_pruefen:
        print(f"  {ordnername}: Manifest fehlt oder weicht ab.")
        return False
    ziel.write_text(neu, encoding="utf-8")
    print(f"  {ordnername}: Manifest geschrieben ({len(manifest['files'])} Dateien, "
          f"{manifest['bytes'] // 1000 ** 3} GB).")
    return True


def main():
    zerleger = argparse.ArgumentParser(description=__doc__,
                                       formatter_class=argparse.RawDescriptionHelpFormatter)
    zerleger.add_argument("ordner", nargs="*", help="Ordnername unter /srv/models")
    zerleger.add_argument("--alle", action="store_true", help="alles, wofuer es eine Ladebeschreibung gibt")
    zerleger.add_argument("--pruefen", action="store_true", help="nichts schreiben, nur vergleichen")
    werte = zerleger.parse_args()

    namen = list(werte.ordner)
    if werte.alle:
        namen = sorted(p.stem for p in QUELLE.glob("*.json"))
    if not namen:
        zerleger.error("Kein Ordner angegeben (oder --alle).")

    gut = True
    for name in namen:
        gut = einer(name, werte.pruefen) and gut
    return 0 if gut else 1


if __name__ == "__main__":
    sys.exit(main())
