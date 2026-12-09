#!/usr/bin/env python3
"""Spiegelt openDAWs Klangbibliothek, soweit sie weitergegeben werden darf.

Aufruf:  python3 bibliothek-spiegeln.py <public-ordner>   (macht deploy/opendaw/einrichten.sh)

Warum: assets.opendaw.studio schickt seine CORS-Freigabe nur für https://opendaw.studio.
Von unserer Adresse aus blockt der Browser jede Anfrage dorthin – egal welche Richtlinie wir
setzen. Entweder liegt die Bibliothek also bei uns, oder es gibt keine.

Was gespiegelt wird und warum nur das:
  * Soundfonts (7 Dateien, ~108 MB): CC0 bzw. GPLv3, dürfen weitergegeben werden.
  * Presets (98 Stück, winzig): CC-BY-SA-4.0 und CC0-1.0, Urheber steht im Katalog.
  * Samples (1756 Dateien, ~3 GB): KEINE Lizenzangabe im Katalog. Fremde Audioaufnahmen
    ohne geklärte Rechte verbreiten wir nicht weiter – dafür liegt ein leerer Katalog da,
    damit die Oberfläche eine leere Liste zeigt statt einer Fehlermeldung. Eigene Dateien
    lassen sich in openDAW jederzeit von der Festplatte hineinziehen.
  * Gemeinschafts-Skripte und -Plugins: ebenfalls leerer Katalog (fremder Programmcode).

Die Adressen im Quelltext zeigen danach auf /daw/app/… (siehe einrichten.sh, Abschnitt 3c).
"""
import json
import sys
import urllib.request
from pathlib import Path

ASSETS = "https://assets.opendaw.studio"
KOPF = {"Authorization": "Basic b3BlbkRBVzpwcm90b3R5cGU=", "User-Agent": "blueprinthub-setup"}


def holen(adresse: str, ziel: Path | None = None) -> bytes:
    anfrage = urllib.request.Request(adresse, headers=KOPF)
    with urllib.request.urlopen(anfrage, timeout=600) as antwort:
        daten = antwort.read()
    if ziel is not None:
        ziel.parent.mkdir(parents=True, exist_ok=True)
        teil = ziel.with_name(ziel.name + ".teil")
        teil.write_bytes(daten)
        teil.replace(ziel)
    return daten


def schreiben(ziel: Path, inhalt: dict) -> None:
    ziel.parent.mkdir(parents=True, exist_ok=True)
    ziel.write_text(json.dumps(inhalt, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def soundfonts(public: Path) -> None:
    ordner = public / "soundfonts"
    katalog = json.loads(holen(f"{ASSETS}/soundfonts/index.json"))
    schreiben(ordner / "index.json", katalog)
    for gruppe in katalog.get("folders", []):
        for sf in gruppe.get("soundfonts", []):
            # Die Datei heißt wie die UUID, ohne Endung (so holt openDAW sie auch).
            datei = ordner / sf["uuid"]
            if datei.exists() and datei.stat().st_size == sf.get("size", -1):
                continue
            print(f"  Soundfont {sf['name']} ({sf.get('size', 0) / 1048576:.0f} MB) …")
            holen(f"{ASSETS}/soundfonts/{sf['uuid']}", datei)
    print(f"  {sum(len(g.get('soundfonts', [])) for g in katalog.get('folders', []))} Soundfonts")


def presets(public: Path) -> None:
    ordner = public / "community" / "presets"
    katalog = json.loads(holen(f"{ASSETS}/community/presets/index.json"))
    schreiben(ordner / "index.json", katalog)
    neu = 0
    for eintrag in katalog.get("presets", []):
        datei = ordner / eintrag["url"]
        if datei.exists() and datei.stat().st_size > 0:
            continue
        holen(f"{ASSETS}/community/presets/{eintrag['url']}", datei)
        neu += 1
    print(f"  {len(katalog.get('presets', []))} Presets ({neu} neu geladen)")


def leere_kataloge(public: Path) -> None:
    # Dieselbe Form wie die echten Kataloge, nur ohne Inhalt.
    schreiben(public / "samples" / "index.json", {"version": 1, "folders": []})
    schreiben(public / "community" / "scripts" / "index.json", {"version": 1, "scripts": []})
    schreiben(public / "community" / "wclaps" / "index.json", {"version": 1, "folders": []})
    print("  leere Kataloge für Samples, Gemeinschafts-Skripte und -Plugins")


def main() -> int:
    if len(sys.argv) != 2:
        print("Aufruf: bibliothek-spiegeln.py <public-ordner>")
        return 2
    public = Path(sys.argv[1])
    public.mkdir(parents=True, exist_ok=True)
    soundfonts(public)
    presets(public)
    leere_kataloge(public)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
