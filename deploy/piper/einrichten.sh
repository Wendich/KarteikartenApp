#!/bin/bash
# Richtet die Sprachausgabe („Vorlesen“ in Lernmodus und Prüfung) auf dem Server ein.
#
# Legt eine eigene Python-Umgebung mit Piper an und lädt die vier Stimmen herunter,
# die zu den Sprachfeldern einer Karteikarte passen (de, en, es, fr). Alles liegt unter
# ~/.local/share/blueprinthub/ und gehört dem Benutzer – kein Root nötig, keine Grafikkarte.
#
# Aufruf:  bash deploy/piper/einrichten.sh [--stimmen-neu]
set -euo pipefail

BASIS="$HOME/.local/share/blueprinthub"
UMGEBUNG="$BASIS/piper-umgebung"
STIMMEN="$BASIS/piper-stimmen"
UV="${UV:-$HOME/.local/bin/uv}"

# Python 3.12: onnxruntime liefert fertige Pakete bis einschließlich 3.13; auf dem Server
# gibt es keinen C-Compiler, mit dem sich etwas Neueres selbst bauen ließe.
PYTHON_FASSUNG=3.12

# Die Stimmen. Reihenfolge und Namen müssen zu Services/Sprachausgabe/Stimmen.cs passen.
ALLE_STIMMEN=(de_DE-thorsten-high en_US-lessac-high es_ES-davefx-medium fr_FR-siwis-medium)

rot=$'\e[31m'; gruen=$'\e[32m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; normal=""; }
gut()  { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
weg()  { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

NEU=""
[ "${1:-}" = "--stimmen-neu" ] && NEU="--force-redownload"

[ -x "$UV" ] || weg "uv nicht gefunden ($UV). Installieren: curl -LsSf https://astral.sh/uv/install.sh | sh"

if [ ! -x "$UMGEBUNG/bin/python" ]; then
    echo "Richte Python-Umgebung ein …"
    "$UV" venv --python "$PYTHON_FASSUNG" --clear "$UMGEBUNG"
fi
"$UV" pip install --quiet --python "$UMGEBUNG/bin/python" piper-tts
"$UMGEBUNG/bin/python" -I -c "import piper_tts" || weg "piper-tts wurde nicht installiert."
gut "Piper bereit: $UMGEBUNG/bin/python"

mkdir -p "$STIMMEN"
echo "Lade Stimmen (rund 350 MB) …"
"$UMGEBUNG/bin/python" -I -m piper_tts.download_voices \
    --download-dir "$STIMMEN" $NEU "${ALLE_STIMMEN[@]}" \
    || weg "Die Stimmen ließen sich nicht herunterladen."

# Probelauf je Stimme: lieber hier merken, dass etwas fehlt, als später beim ersten Besucher.
SKRIPT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/sprechen.py"
PROBE="$(mktemp -d)"
trap 'rm -rf "$PROBE"' EXIT
for S in "${ALLE_STIMMEN[@]}"; do
    [ -f "$STIMMEN/$S.onnx" ] || weg "Stimme fehlt: $STIMMEN/$S.onnx"
    echo "Hallo, eins, zwei, drei." | nice -n 5 taskset -c 32-47,128-143 \
        "$UMGEBUNG/bin/python" -I "$SKRIPT" \
        --stimme "$STIMMEN/$S.onnx" --ziel "$PROBE/$S.wav" --faeden 8 \
        || weg "Stimme $S lief nicht durch."
    [ -s "$PROBE/$S.wav" ] || weg "Stimme $S hat keine Tondatei geschrieben."
    gut "$S einsatzbereit ($(du -h "$PROBE/$S.wav" | cut -f1) Probe)"
done

echo
gut "Fertig. Belegt: $(du -sh "$UMGEBUNG" | cut -f1) Umgebung, $(du -sh "$STIMMEN" | cut -f1) Stimmen."
echo "Die Website findet alles von selbst; Einstellungen ließen sich in appsettings unter \"Sprachausgabe\" ändern."
