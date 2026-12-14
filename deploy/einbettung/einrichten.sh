#!/bin/bash
# Richtet die semantische Suche ein (Seite „Suche“, /suche).
#
# Legt eine kleine Python-Umgebung mit ONNX Runtime an (keine Grafikkarte, kein PyTorch), lädt
# das Modell multilingual-e5-small als ONNX-Datei und startet den Einbettungsdienst als
# Benutzerdienst auf 127.0.0.1:8099 – genau wie die Rechtschreibprüfung.
#
# Aufruf:  bash deploy/einbettung/einrichten.sh [--neu] [--gross]
#          --neu    Modell noch einmal laden
#          --gross  die ungekürzte Modelldatei nehmen (470 MB statt 118 MB)
#
# Zur Modellwahl: Die gekürzte Fassung wurde gegen die ungekürzte gemessen. Die Ähnlichkeiten
# unterscheiden sich erst in der dritten Stelle (0,769 gegen 0,762 beim selben Paar), die
# gekürzte rechnet dabei knapp doppelt so schnell (3 statt 5 ms je Text). Deshalb ist sie die
# Voreinstellung; --gross ist nur da, falls jemand es selbst nachmessen will.
set -euo pipefail

BASIS="$HOME/.local/share/blueprinthub"
UMGEBUNG="$BASIS/einbettung-umgebung"
MODELL="$BASIS/einbettung-modell"
SKRIPTE="$BASIS/einbettung"
UV="${UV:-$HOME/.local/bin/uv}"
PYTHON_FASSUNG=3.12
EIGENER="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
QUELLE="https://huggingface.co/Xenova/multilingual-e5-small/resolve/main"

rot=$'\e[31m'; gruen=$'\e[32m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; normal=""; }
gut()  { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
weg()  { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

gross=0
for wunsch in "$@"; do
    [ "$wunsch" = "--neu" ] && rm -rf "$MODELL"
    [ "$wunsch" = "--gross" ] && gross=1
done

[ -x "$UV" ] || weg "uv nicht gefunden ($UV). Installieren: curl -LsSf https://astral.sh/uv/install.sh | sh"

# ---------------------------------------------------------------- Python-Umgebung ---
if [ ! -x "$UMGEBUNG/bin/python" ]; then
    echo "Richte Python-Umgebung ein …"
    "$UV" venv --python "$PYTHON_FASSUNG" --clear "$UMGEBUNG"
fi
"$UV" pip install --quiet --python "$UMGEBUNG/bin/python" \
    "onnxruntime<2,>=1.19" "tokenizers<1,>=0.20" "numpy<3,>=1.26"
"$UMGEBUNG/bin/python" -I -c "import onnxruntime, tokenizers, numpy" \
    || weg "ONNX Runtime/Tokenizers wurden nicht installiert."
gut "ONNX Runtime bereit: $UMGEBUNG/bin/python"

# ------------------------------------------------------------------------- Modell ---
mkdir -p "$MODELL"
if [ "$gross" -eq 1 ]; then
    MODELLDATEI="onnx/model.onnx"; GROESSE="470 MB"
else
    # Die gekürzte Fassung rechnet mit ganzen Zahlen statt Kommazahlen: viermal kleiner,
    # schneller und nachgemessen praktisch gleich gut (siehe Kopf dieser Datei).
    MODELLDATEI="onnx/model_quantized.onnx"; GROESSE="118 MB"
fi

laden() {
    local name="$1" ziel="$2"
    [ -s "$ziel" ] && { gut "$(basename "$ziel") liegt schon vor"; return 0; }
    echo "Lade $name ($GROESSE beim Modell) …"
    curl -fsSL --max-time 1800 -o "$ziel.teil" "$QUELLE/$name" \
        || weg "$name ließ sich nicht laden."
    mv "$ziel.teil" "$ziel"
}

laden "$MODELLDATEI" "$MODELL/model.onnx"
laden "tokenizer.json" "$MODELL/tokenizer.json"
gut "Modell liegt in $MODELL ($(du -sh "$MODELL" | cut -f1))"

# -------------------------------------------------------------------- Selbsttest ---
echo "Rechne zur Probe (Bedeutungsnähe):"
"$UMGEBUNG/bin/python" -I "$EIGENER/einbettung.py" --modelle "$MODELL" --selbsttest \
    || weg "Der Selbsttest ist fehlgeschlagen."

# ----------------------------------------------------------------------- Dienst ---
# Das Skript wird kopiert, damit der Dienst nicht vom Entwicklungsordner abhängt.
install -d "$SKRIPTE"
install -m 0644 "$EIGENER/einbettung.py" "$SKRIPTE/einbettung.py"

install -d "$HOME/.config/systemd/user"
install -m 0644 "$EIGENER/blueprinthub-einbettung.service" \
    "$HOME/.config/systemd/user/blueprinthub-einbettung.service"
systemctl --user daemon-reload
systemctl --user enable --now blueprinthub-einbettung

# Kurz warten und nachsehen, ob er wirklich antwortet.
for versuch in 1 2 3 4 5 6 7 8 9 10; do
    if curl -fsS --max-time 3 http://127.0.0.1:8099/gesund > /dev/null 2>&1; then
        gut "Dienst antwortet: $(curl -fsS http://127.0.0.1:8099/gesund)"
        break
    fi
    [ "$versuch" = "10" ] && weg "Der Dienst antwortet nicht. Nachsehen: systemctl --user status blueprinthub-einbettung"
    sleep 2
done

echo
gut "Fertig. Belegt: $(du -sh "$UMGEBUNG" | cut -f1) Umgebung, $(du -sh "$MODELL" | cut -f1) Modell."
echo "Die Website füllt den Suchindex danach von selbst im Hintergrund (ein paar Minuten)."
echo "Einstellungen in appsettings unter \"Semantik\"."
