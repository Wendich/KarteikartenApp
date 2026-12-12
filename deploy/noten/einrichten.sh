#!/bin/bash
# Richtet die Notenerkennung (Reiter „Noten erkennen“) auf dem Server ein.
#
# Legt eine eigene Python-Umgebung mit Basic Pitch an – bewusst OHNE TensorFlow: Das Paket
# verlangt laut seinen Angaben tensorflow<2.15.1, und dafuer gibt es nur Pakete bis Python 3.11.
# Gebraucht wird es nicht, denn Basic Pitch bringt sein Modell auch als ONNX mit (0,22 MB), und
# onnxruntime laeuft auf jeder Fassung. Deshalb erst --no-deps, dann die wirklich noetigen Pakete.
#
# Kein Root, keine Grafikkarte. Vorausgesetzt wird nur ffmpeg, das fuer die Spurtrennung
# ohnehin schon installiert ist (sudo apt install -y ffmpeg).
#
# Aufruf:  bash deploy/noten/einrichten.sh [--neu]
set -euo pipefail

BASIS="$HOME/.local/share/blueprinthub"
UMGEBUNG="$BASIS/noten-umgebung"
ARBEIT="$BASIS/noten-arbeit"
UV="${UV:-$HOME/.local/bin/uv}"
PYTHON_FASSUNG=3.12
EIGENER="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

rot=$'\e[31m'; gruen=$'\e[32m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; normal=""; }
gut()  { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
weg()  { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

[ -x "$UV" ] || weg "uv nicht gefunden ($UV). Installieren: curl -LsSf https://astral.sh/uv/install.sh | sh"
[ -x /usr/bin/ffmpeg ] && [ -x /usr/bin/ffprobe ] || weg "ffmpeg fehlt. Einmalig mit Root installieren:  sudo apt install -y ffmpeg"
gut "ffmpeg und ffprobe vorhanden"

if [ "${1:-}" = "--neu" ] || [ ! -x "$UMGEBUNG/bin/python" ]; then
    echo "Richte Python-Umgebung ein …"
    "$UV" venv --python "$PYTHON_FASSUNG" --clear "$UMGEBUNG"
fi

# Basic Pitch ohne seine Abhaengigkeiten, danach die, die es wirklich braucht.
# mir_eval gehoert dazu: basic_pitch.note_creation importiert es beim Laden.
"$UV" pip install --quiet --python "$UMGEBUNG/bin/python" --no-deps basic-pitch
"$UV" pip install --quiet --python "$UMGEBUNG/bin/python" \
    numpy scipy librosa pretty_midi onnxruntime resampy typing-extensions soundfile mir_eval

mkdir -p "$ARBEIT"

# Probelauf: fuenf erzeugte Toene C4 bis G4. Kommen genau die wieder heraus, stimmt die Kette
# aus ONNX-Modell, librosa und MIDI-Ausgabe.
PROBE="$(mktemp -d)"
trap 'rm -rf "$PROBE"' EXIT
"$UMGEBUNG/bin/python" -I -c "
import numpy as np, soundfile as sf
sr = 22050
teile = []
for f in (261.63, 293.66, 329.63, 349.23, 392.00):
    t = np.linspace(0, 0.6, int(sr*0.6), endpoint=False)
    h = np.sin(2*np.pi*f*t) + 0.5*np.sin(4*np.pi*f*t) + 0.25*np.sin(6*np.pi*f*t)
    teile.append((h*np.exp(-3*t)*0.4).astype('float32'))
sf.write('$PROBE/melodie.wav', np.concatenate(teile), sr)
" || weg "Die Testdatei liess sich nicht erzeugen (numpy/soundfile fehlen?)."

ERGEBNIS=$(OMP_NUM_THREADS=8 OPENBLAS_NUM_THREADS=8 MKL_NUM_THREADS=8 NUMEXPR_NUM_THREADS=8 \
    nice -n 10 taskset -c 32-47,128-143 \
    "$UMGEBUNG/bin/python" -I "$EIGENER/noten.py" \
    --eingabe "$PROBE/melodie.wav" --ziel "$PROBE/melodie.mid" --faeden 8 \
    2>/dev/null | grep '^@ERGEBNIS ' || true)
[ -n "$ERGEBNIS" ] || weg "Der Probelauf hat kein Ergebnis gemeldet. Einzeln aufrufen und die Meldungen lesen:
    $UMGEBUNG/bin/python -I $EIGENER/noten.py --eingabe <datei.wav> --ziel /tmp/test.mid"
echo "$ERGEBNIS" | python3 -I -c "
import json, sys
d = json.loads(sys.stdin.read().removeprefix('@ERGEBNIS '))
if d['noten'] != 5 or d['tiefste'] != 'C4' or d['hoechste'] != 'G4':
    print('Unerwartetes Ergebnis:', d); raise SystemExit(1)
print('Probelauf: %d Noten, %s bis %s' % (d['noten'], d['tiefste'], d['hoechste']))
" || weg "Der Probelauf hat nicht die fuenf erwarteten Toene gefunden."
gut "Basic Pitch einsatzbereit (ONNX, ohne TensorFlow)"

echo
gut "Fertig. Belegt: $(du -sh "$UMGEBUNG" | cut -f1) Umgebung."
echo "Die Website findet alles von selbst; Einstellungen in appsettings unter \"Noten\"."
