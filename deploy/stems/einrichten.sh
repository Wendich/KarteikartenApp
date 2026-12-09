#!/bin/bash
# Richtet die Spurtrennung (Reiter „Rhythmus-Separierung“) auf dem Server ein.
#
# Legt eine eigene Python-Umgebung mit audio-separator an und lädt die fünf Modelle vor,
# damit später kein Auftrag auf einen Download warten muss. Alles liegt unter
# ~/.local/share/blueprinthub/ und gehört dem Benutzer – kein Root nötig.
#
# Einzige Ausnahme: ffmpeg muss einmal mit Root installiert werden:
#     sudo apt install -y ffmpeg
#
# Aufruf:  bash deploy/stems/einrichten.sh [--modelle-neu]
set -euo pipefail

BASIS="$HOME/.local/share/blueprinthub"
UMGEBUNG="$BASIS/stems-umgebung"
MODELLE="$BASIS/stems-modelle"
ARBEIT="$BASIS/stems-arbeit"
UV="${UV:-$HOME/.local/bin/uv}"

# Python 3.10: das Paket diffq (über demucs) hat nur bis 3.10 fertige Pakete, und auf dem
# Server gibt es keinen C-Compiler. Mit 3.11+ bricht die Installation ab.
PYTHON_FASSUNG=3.10

rot=$'\e[31m'; gruen=$'\e[32m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; normal=""; }
gut()  { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
weg()  { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

[ -x "$UV" ] || weg "uv nicht gefunden ($UV). Installieren: curl -LsSf https://astral.sh/uv/install.sh | sh"

if [ ! -x /usr/bin/ffmpeg ] || [ ! -x /usr/bin/ffprobe ]; then
    weg "ffmpeg fehlt. Einmalig mit Root installieren:  sudo apt install -y ffmpeg"
fi
gut "ffmpeg und ffprobe vorhanden"

mkdir -p "$MODELLE" "$ARBEIT"

if [ ! -x "$UMGEBUNG/bin/audio-separator" ]; then
    echo "Richte Python-Umgebung ein (das lädt einige Gigabyte) …"
    "$UV" venv --python "$PYTHON_FASSUNG" --clear "$UMGEBUNG"
    "$UV" pip install --python "$UMGEBUNG/bin/python" "audio-separator[cpu]" audioread
fi
[ -x "$UMGEBUNG/bin/audio-separator" ] || weg "audio-separator wurde nicht installiert."
gut "audio-separator bereit: $UMGEBUNG/bin/audio-separator"

# Modelle vorladen: ein kurzer Probelauf je Modell holt die Dateien einmalig herunter.
PROBE="$ARBEIT/einrichten-probe"
rm -rf "$PROBE"; mkdir -p "$PROBE"
"$UMGEBUNG/bin/python" -I -c "
import numpy as np, soundfile as sf
sr = 44100
t = np.linspace(0, 6, sr * 6, endpoint=False)
x = 0.3*np.sin(2*np.pi*80*t) + 0.2*np.sin(2*np.pi*440*t) + 0.1*np.sin(2*np.pi*660*t)
sf.write('$PROBE/probe.wav', np.stack([x, x], 1).astype('float32'), sr)
"

for MODELL in model_bs_roformer_ep_317_sdr_12.9755.ckpt htdemucs_ft.yaml htdemucs.yaml htdemucs_6s.yaml hdemucs_mmi.yaml; do
    echo "— $MODELL"
    CUDA_VISIBLE_DEVICES="" OMP_NUM_THREADS=16 \
    nice -n 10 taskset -c 32-47,128-143 \
        "$UMGEBUNG/bin/audio-separator" "$PROBE/probe.wav" \
        --model_filename "$MODELL" --model_file_dir "$MODELLE" \
        --output_dir "$PROBE/raus" --output_format FLAC --log_level error \
        || weg "Modell $MODELL lief nicht durch."
    gut "$MODELL einsatzbereit"
done
rm -rf "$PROBE"

echo
gut "Fertig. Belegt: $(du -sh "$UMGEBUNG" | cut -f1) Umgebung, $(du -sh "$MODELLE" | cut -f1) Modelle."
echo "Die Website findet alles von selbst; Einstellungen ließen sich in appsettings unter \"Stems\" ändern."
