#!/usr/bin/env python3
"""Spiegelt die WebCLAP-Plugins für openDAW auf den eigenen Server.

Aufruf:  python3 plugins-spiegeln.py <zielordner>      (macht deploy/opendaw/einrichten.sh)

Warum überhaupt spiegeln: openDAW holt seinen Katalog „Cloud“ sonst von
assets.opendaw.studio. Unsere Seite ist cross-origin-isoliert (COEP require-corp), und
fremde Antworten ohne passende Kopfzeile blockt der Browser – der Katalog bliebe leer.
Außerdem sollen die Plugins ohne fremde Server erreichbar sein.

Wie openDAW die Dateien erwartet (packages/app/studio/src/opendaw-api/OpenWclapAPI.ts):
    <FileRoot>/index.json      Katalog
    <FileRoot>/<uuid>.wclap    das Paket selbst (gzip, ohne .gz im Namen)
FileRoot zeigt nach der Anpassung auf /daw/app/wclaps.

Die UUID eines Plugins darf sich nie ändern: daran erkennt openDAW es in alten Projekten.
Lizenzen und Quellenangaben (credits) werden aus dem Katalog übernommen und in der
Oberfläche angezeigt – die Plugins stehen unter MIT, GPL-3.0 oder AGPL-3.0.
"""
import json
import sys
import urllib.request
from pathlib import Path

KATALOG = "https://assets.opendaw.studio/wclaps/index.json"
DATEIEN = "https://assets.opendaw.studio/wclaps"
# Unter diesem Pfad liefert die Website die Plugins aus (muss zu OpenWclapAPI.FileRoot passen).
EIGENER_PFAD = "/daw/app/wclaps"

# Was gespiegelt wird. Reihenfolge und Auswahl nach Absprache mit dem Betreiber:
# zuerst die drei Werkzeuge, die unter den eingebauten Geräten fehlen, dann Tasten und Synths.
GEWUENSCHT = {
    "9fd374d3-27ab-43cc-b7d3-45c248b95fa0": "Basics – Chorus, Frequency Shifter, Analyser, Reverb",
    "32119152-b810-415c-a621-3f7bc5d8b1a8": "ZL Inflator – Sättigung für Schlagzeug",
    "4434cce5-c8ed-43be-b803-039e892f5074": "Prism – acht Messwerkzeuge (Spektrum, LUFS, Oszilloskop …)",
    "0be855f7-45c8-47aa-8d48-ad396d4a0a8a": "Spectral Stretch",
    "8d30e58f-d7ae-47c9-b6ad-700c5ea54b95": "TapElectric",
    "04e7a4d0-260e-47aa-9d34-de1605f92a8d": "ZL Loudness Match",
    "43285f65-0e01-4a8b-ab2f-a96437d38de4": "Six Sines – FM-Klaviere, Glocken, Bässe",
    "60b18a50-86c8-4281-bfb7-cabdf5289891": "Pro54 – Prophet-5-Nachbau",
    "cbce010f-ca0f-4807-97b5-0b86cb0991d7": "OB-Xf – Oberheim OB-X",
    "6fec82d3-cd6b-4575-99d6-1507c654cf71": "Odin2 – halbmodularer Synth",
    "265b58b9-3f8f-4e66-b98f-3df92dfed6ad": "Surge XT – tausende Klänge",
    "8984c60c-5b4a-46d8-96ba-75ee16036b67": "coopiano – Klavier",
}


def holen(adresse: str, ziel: Path | None = None) -> bytes:
    anfrage = urllib.request.Request(adresse, headers={"User-Agent": "blueprinthub-setup"})
    with urllib.request.urlopen(anfrage, timeout=300) as antwort:
        daten = antwort.read()
    if ziel is not None:
        vorlaeufig = ziel.with_suffix(ziel.suffix + ".teil")
        vorlaeufig.write_bytes(daten)
        vorlaeufig.replace(ziel)
    return daten


def main() -> int:
    if len(sys.argv) != 2:
        print("Aufruf: plugins-spiegeln.py <zielordner>")
        return 2
    ziel = Path(sys.argv[1])
    ziel.mkdir(parents=True, exist_ok=True)

    print("Katalog holen …")
    katalog = json.loads(holen(KATALOG))

    ordner = []
    gefunden = set()
    for eintrag in katalog.get("folders", []):
        behalten = []
        for plugin in eintrag.get("wclaps", []):
            if plugin.get("uuid") not in GEWUENSCHT:
                continue
            gefunden.add(plugin["uuid"])
            # Die Datei kommt künftig von uns; alles andere bleibt, wie es ist.
            plugin = dict(plugin)
            plugin["url"] = f"{EIGENER_PFAD}/{plugin['uuid']}.wclap"
            behalten.append(plugin)
        if behalten:
            ordner.append({"name": eintrag.get("name", "Plugins"), "wclaps": behalten})

    fehlt = set(GEWUENSCHT) - gefunden
    if fehlt:
        print("Im Katalog nicht gefunden: " + ", ".join(sorted(fehlt)))
        return 1

    for eintrag in ordner:
        for plugin in eintrag["wclaps"]:
            datei = ziel / f"{plugin['uuid']}.wclap"
            if datei.exists() and datei.stat().st_size == plugin.get("size", -1):
                print(f"  schon da: {plugin['name']}")
                continue
            print(f"  lade {plugin['name']} ({plugin.get('size', 0) / 1048576:.1f} MB) …")
            holen(f"{DATEIEN}/{plugin['uuid']}.wclap", datei)
            tatsaechlich = datei.stat().st_size
            if plugin.get("size") and tatsaechlich != plugin["size"]:
                print(f"    Achtung: {tatsaechlich} Bytes statt {plugin['size']} laut Katalog.")
                plugin["size"] = tatsaechlich

    eigen = {
        "version": katalog.get("version", 1),
        "updatedAt": katalog.get("updatedAt"),
        "folders": ordner,
    }
    (ziel / "index.json").write_text(json.dumps(eigen, indent=2, ensure_ascii=False) + "\n",
                                     encoding="utf-8")
    anzahl = sum(len(o["wclaps"]) for o in ordner)
    print(f"{anzahl} Plugins in {len(ordner)} Ordnern gespiegelt nach {ziel}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
