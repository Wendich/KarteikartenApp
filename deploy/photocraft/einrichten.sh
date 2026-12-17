#!/usr/bin/env bash
# Richtet den Reiter „✏️ Bild bearbeiten“ ein: die Browser-Fassung von PhotoCraft.
#
# PhotoCraft liefert seine Web-Fassung als ZIP mit statischen Dateien aus („host it on any
# static server“). Die Dateien landen in ~/.local/share/blueprinthub/photocraft/app und
# werden von der Website nur ausgeliefert. Nichts davon liegt in Git.
#
# Lizenz: MIT oder Apache-2.0 nach Wahl. Beide verlangen, dass der Lizenztext mitgeliefert
# wird – deshalb holt das Skript ihn mit und legt ihn als lizenz.txt ab.
set -euo pipefail

ZIEL="${1:-$HOME/.local/share/blueprinthub/photocraft}"
APP="$ZIEL/app"
ARBEIT="$(mktemp -d)"
trap 'rm -rf "$ARBEIT"' EXIT

mkdir -p "$ZIEL"
echo "Ziel: $ZIEL"

# Neueste Fassung über die GitHub-Schnittstelle bestimmen – keine Versionsnummer raten.
echo "[1/3] Frage die neueste Fassung ab …"
ANTWORT="$(curl -fsSL https://api.github.com/repos/storytold/photocraft/releases/latest)"
LADEADRESSE="$(printf '%s' "$ANTWORT" | python3 -c '
import json, sys
d = json.load(sys.stdin)
for a in d.get("assets", []):
    name = a["name"]
    if name.startswith("photocraft-web-") and name.endswith(".zip"):
        print(a["browser_download_url"]); break
else:
    sys.exit(1)
')" || {
  echo "FEHLER: In der neuesten Veröffentlichung gibt es keine Datei photocraft-web-*.zip." >&2
  echo "Bitte unter https://github.com/storytold/photocraft/releases nachsehen." >&2
  exit 1
}
VERSION="$(printf '%s' "$ANTWORT" | python3 -c 'import json,sys; print(json.load(sys.stdin).get("tag_name","?"))')"
echo "      Fassung $VERSION: $LADEADRESSE"

echo "[2/3] Lade und entpacke …"
curl -fL --progress-bar -o "$ARBEIT/web.zip" "$LADEADRESSE"
mkdir -p "$ARBEIT/aus"
# unzip ist auf einem schlanken Server oft nicht installiert; Python kann es auch.
if command -v unzip >/dev/null 2>&1; then
  unzip -q "$ARBEIT/web.zip" -d "$ARBEIT/aus"
else
  python3 -I -c '
import sys, zipfile, os
quelle, ziel = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(quelle) as paket:
    for eintrag in paket.namelist():
        # Kein Ausbrechen aus dem Zielordner (praeparierte Archive mit ../ im Namen).
        pfad = os.path.realpath(os.path.join(ziel, eintrag))
        if not pfad.startswith(os.path.realpath(ziel) + os.sep):
            raise SystemExit(f"Archiv will ausserhalb schreiben: {eintrag}")
    paket.extractall(ziel)
' "$ARBEIT/web.zip" "$ARBEIT/aus"
fi

# Manche Pakete haben einen Ordner drumherum, manche nicht.
WURZEL="$ARBEIT/aus"
if [ ! -f "$WURZEL/index.html" ]; then
  GEFUNDEN="$(find "$ARBEIT/aus" -maxdepth 3 -name index.html -print -quit)"
  if [ -z "$GEFUNDEN" ]; then
    echo "FEHLER: Im Paket ist keine index.html – Aufbau unerwartet." >&2
    exit 1
  fi
  WURZEL="$(dirname "$GEFUNDEN")"
fi

rm -rf "$APP"
mkdir -p "$APP"
cp -a "$WURZEL"/. "$APP/"
echo "      $(find "$APP" -type f | wc -l) Dateien abgelegt."

echo "[3/3] Lege die Lizenznachweise ab …"
# Die Texte liegen im Paket selbst (LICENSE-MIT, LICENSE-APACHE, NOTICE, ATTRIBUTION.md) –
# also von dort nehmen, nicht aus dem Netz: so passen sie immer zur ausgelieferten Fassung.
{
  echo "PhotoCraft – Fassung $VERSION"
  echo "Quelle: https://github.com/storytold/photocraft"
  echo "Lizenz: MIT oder Apache-2.0, nach Wahl des Nutzers."
  echo
  echo "Die vollstaendigen Texte liegen neben der Anwendung und sind oeffentlich abrufbar:"
  echo "  /bildbearbeiten/app/LICENSE-MIT"
  echo "  /bildbearbeiten/app/LICENSE-APACHE"
  echo "  /bildbearbeiten/app/NOTICE"
  echo "  /bildbearbeiten/app/ATTRIBUTION.md   (Schriften, Symbole, Beispieldateien)"
  echo
  echo "---------------- MIT ----------------"
  cat "$APP/LICENSE-MIT" 2>/dev/null || echo "(nicht im Paket)"
  echo
  echo "---------------- Apache-2.0 (Kurzfassung, voller Text siehe oben) ----------------"
  head -20 "$APP/LICENSE-APACHE" 2>/dev/null || echo "(nicht im Paket)"
} > "$ZIEL/lizenz.txt"

echo
echo "Fertig. Der Reiter ist unter /bildbearbeiten erreichbar."
echo
echo "Zum Prüfen: Seite öffnen, ein Bild öffnen, speichern bzw. exportieren."
echo "Laut HOSTING.md des Projekts geht beides über den Dateiauswahl-Dialog des Browsers,"
echo "und ohne WebGPU weicht die Anwendung auf WebGL2 aus (?webgl erzwingt das)."
