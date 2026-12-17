#!/usr/bin/env bash
# Richtet den Reiter „📐 Plaene“ ein: die Planbibliothek aus dem Historic American Buildings
# Survey (HABS), geholt ueber Wikimedia Commons.
#
# Die Bilder liegen ausserhalb des Projekts in ~/.local/share/blueprinthub/plaene und sind
# NICHT in Git - genau wie bei „Foto retten“ und PhotoCraft. Die Website liefert sie nur aus.
#
# Rechtslage: HABS-Blaetter und -Aufnahmen sind Werke der US-Bundesregierung und gemeinfrei.
# Trotzdem steht unter jedem Blatt, woher es stammt, und ein Verweis auf die Datei bei
# Wikimedia Commons - das ist guter Brauch und macht die Herkunft nachpruefbar.
#
# Aufruf:  bash deploy/plaene/einrichten.sh [weitere Argumente fuer holen.py]
# Beispiele:
#   bash deploy/plaene/einrichten.sh                       # 36 Bauwerke, rund 450 MB
#   bash deploy/plaene/einrichten.sh --anzahl 80           # groessere Bibliothek
#   bash deploy/plaene/einrichten.sh --staaten "Texas,Ohio"
#
# Ein erneuter Aufruf laedt nur, was noch fehlt.
set -euo pipefail

HIER="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ZIEL="${PLAENE_ORDNER:-$HOME/.local/share/blueprinthub/plaene}"

command -v python3 >/dev/null 2>&1 || { echo "python3 fehlt." >&2; exit 1; }

mkdir -p "$ZIEL"
echo "Planbibliothek nach $ZIEL"
echo

# -I: Python nimmt nichts aus dem aktuellen Ordner und keine Umgebungsvariablen an.
python3 -I "$HIER/holen.py" --ziel "$ZIEL" "$@"

echo
echo "Fertig. Der Reiter ist unter /plaene erreichbar."
echo "Platzbedarf: $(du -sh "$ZIEL" 2>/dev/null | cut -f1)"
