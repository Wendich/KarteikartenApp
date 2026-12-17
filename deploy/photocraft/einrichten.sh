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
unzip -q "$ARBEIT/web.zip" -d "$ARBEIT/aus"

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

echo "[3/3] Hole die Lizenztexte …"
{
  echo "PhotoCraft – Fassung $VERSION"
  echo "Quelle: https://github.com/storytold/photocraft"
  echo "Lizenz: MIT oder Apache-2.0, nach Wahl des Nutzers."
  echo
  echo "Hinweis: Die MITGELIEFERTEN Bilddateien, Texturen und Symbole stehen NICHT unter"
  echo "dieser Lizenz. Siehe ASSETS.md im Projekt – dort ist für viele Teile keine Lizenz"
  echo "hinterlegt. Sie dürfen daher nicht weitergegeben werden."
  echo
  echo "---------------- MIT ----------------"
  curl -fsSL https://raw.githubusercontent.com/storytold/photocraft/main/LICENSE-MIT 2>/dev/null \
    || echo "(nicht abrufbar – bitte im Projekt nachsehen)"
  echo
  echo "---------------- Apache-2.0 ----------------"
  curl -fsSL https://raw.githubusercontent.com/storytold/photocraft/main/LICENSE-APACHE 2>/dev/null \
    || echo "(nicht abrufbar – bitte im Projekt nachsehen)"
} > "$ZIEL/lizenz.txt"

echo
echo "Fertig. Der Reiter ist unter /bildbearbeiten erreichbar."
echo
echo "Zwei Dinge gleich beim ersten Aufruf prüfen:"
echo "  1. Lässt sich ein Bild vom Rechner öffnen und wieder speichern?"
echo "  2. Startet es in Firefox (der hat kein WebGPU unter Linux)?"
echo "Antwortet eines mit Nein, ist PhotoCraft als öffentlicher Reiter noch nicht brauchbar."
