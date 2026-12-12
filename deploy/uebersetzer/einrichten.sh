#!/bin/bash
# Richtet den Übersetzer (Knopf „Übersetzen“ bei Karten, Seite „Stapel übersetzen“) ein.
#
# Legt eine kleine Python-Umgebung mit CTranslate2 und SentencePiece an (keine Grafikkarte,
# kein PyTorch) und lädt die Sprachpakete von Argos Open Tech – das sind die OPUS-MT-Modelle
# von Helsinki, fertig für CTranslate2 gepackt. Alles unter ~/.local/share/blueprinthub/.
#
# Aufruf:  bash deploy/uebersetzer/einrichten.sh [--neu]
set -euo pipefail

BASIS="$HOME/.local/share/blueprinthub"
UMGEBUNG="$BASIS/uebersetzer-umgebung"
MODELLE="$BASIS/uebersetzer-modelle"
UV="${UV:-$HOME/.local/bin/uv}"
PYTHON_FASSUNG=3.12
EIGENER="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# Die Sprachpakete. Argos liefert nur Paare MIT Englisch – Deutsch→Französisch läuft deshalb
# über Englisch (uebersetzen.py macht das selbst).
#
# Bei Spanisch→Englisch steht bewusst 1_0 und nicht das neuere 1_9: Das 1.9er Paket bringt statt
# eines SentencePiece-Modells eine BPE-Datei von subword-nmt mit, die sich damit nicht lesen
# lässt. Das 1.0er Paket ist dasselbe OPUS-Modell mit SentencePiece.
PAKETE=(translate-de_en-1_3 translate-en_de-1_3 translate-en_es-1_0 translate-es_en-1_0
        translate-en_fr-1_9 translate-fr_en-1_9)

rot=$'\e[31m'; gruen=$'\e[32m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; normal=""; }
gut()  { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
weg()  { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

[ "${1:-}" = "--neu" ] && rm -rf "$MODELLE"

[ -x "$UV" ] || weg "uv nicht gefunden ($UV). Installieren: curl -LsSf https://astral.sh/uv/install.sh | sh"

if [ ! -x "$UMGEBUNG/bin/python" ]; then
    echo "Richte Python-Umgebung ein …"
    "$UV" venv --python "$PYTHON_FASSUNG" --clear "$UMGEBUNG"
fi
"$UV" pip install --quiet --python "$UMGEBUNG/bin/python" "ctranslate2<5,>=4.0" "sentencepiece<0.3,>=0.2.0"
"$UMGEBUNG/bin/python" -I -c "import ctranslate2, sentencepiece" \
    || weg "CTranslate2/SentencePiece wurden nicht installiert."
gut "CTranslate2 bereit: $UMGEBUNG/bin/python"

mkdir -p "$MODELLE"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
for PAKET in "${PAKETE[@]}"; do
    # Schon da? Die Pakete entpacken sich unterschiedlich (translate-de_en-1_3, aber en_es),
    # deshalb wird über die metadata.json geprüft, welche Richtungen vorhanden sind.
    VON="${PAKET#translate-}"; VON="${VON%%_*}"
    NACH="${PAKET#translate-*_}"; NACH="${NACH%%-*}"
    if "$UMGEBUNG/bin/python" -I "$EIGENER/uebersetzen.py" --von "$VON" --nach "$NACH" \
            --modelle "$MODELLE" <<< '[""]' > /dev/null 2>&1; then
        gut "$VON → $NACH liegt schon vor"
        continue
    fi
    echo "Lade $PAKET …"
    curl -fsSL --max-time 1800 -o "$TMP/$PAKET.argosmodel" \
        "https://argos-net.com/v1/$PAKET.argosmodel" || weg "$PAKET ließ sich nicht laden."
    # Kein unzip auf diesem Server – Python kann es auch.
    python3 -I -m zipfile -e "$TMP/$PAKET.argosmodel" "$MODELLE/"
    rm -f "$TMP/$PAKET.argosmodel"
done

# Probelauf: je Modell einmal, also alle sechs Richtungen mit Deutsch.
for PAAR in "de:en:der Bleistift" "en:de:the pencil" "de:es:der Bleistift" \
            "es:de:el lápiz" "de:fr:der Bleistift" "fr:de:le crayon"; do
    VON="${PAAR%%:*}"; REST="${PAAR#*:}"; NACH="${REST%%:*}"; TEXT="${REST#*:}"
    ERGEBNIS=$(printf '%s' "$TEXT" | "$UMGEBUNG/bin/python" -I -c "
import json,sys
json.dump([sys.stdin.read()], sys.stdout, ensure_ascii=False)" \
        | "$UMGEBUNG/bin/python" -I "$EIGENER/uebersetzen.py" \
            --von "$VON" --nach "$NACH" --modelle "$MODELLE" --faeden 4) \
        || weg "Übersetzung $VON → $NACH lief nicht durch."
    [ "$ERGEBNIS" != '[""]' ] || weg "Übersetzung $VON → $NACH lieferte nichts."
    gut "$VON → $NACH: „$TEXT“ wird zu $ERGEBNIS"
done

echo
gut "Fertig. Belegt: $(du -sh "$UMGEBUNG" | cut -f1) Umgebung, $(du -sh "$MODELLE" | cut -f1) Modelle."
echo "Die Website findet alles von selbst; Einstellungen in appsettings unter \"Uebersetzer\"."
echo "Hinweis: Deutsch↔Französisch und Deutsch↔Spanisch laufen über Englisch (zwei Durchgänge);"
echo "die Website sagt das auf der Seite auch dazu."
