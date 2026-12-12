#!/bin/bash
# Richtet die Rechtschreib- und Grammatikpruefung (LanguageTool) auf dem Server ein.
#
# Holt eine eigene Java-Laufzeit (Temurin 21, rund 50 MB) und LanguageTool 6.6 (rund 250 MB),
# legt die Einstellungen an und startet den Dienst als Benutzerdienst auf 127.0.0.1:8097.
# Alles liegt unter ~/.local/share/blueprinthub/ und gehoert dem Benutzer:
# kein Root noetig, keine Grafikkarte, kein apt-Paket.
#
# Aufruf:  bash deploy/sprachpruefung/einrichten.sh [--neu]
set -euo pipefail

BASIS="$HOME/.local/share/blueprinthub"
JAVA="$BASIS/java"
LT="$BASIS/languagetool"
FASSUNG="LanguageTool-6.6"
PORT=8097
EIGENER="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

rot=$'\e[31m'; gruen=$'\e[32m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; normal=""; }
gut()  { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
weg()  { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

NEU=""
[ "${1:-}" = "--neu" ] && NEU="ja"

# ---- Java -------------------------------------------------------------------------------
# Auf dem Server ist kein Java installiert, und es soll auch keines per apt dazukommen.
# Die Laufzeit liegt deshalb im eigenen Ordner, genau wie Node unter blueprinthub/node.
if [ -n "$NEU" ] || [ ! -x "$JAVA/bin/java" ]; then
    echo "Lade Java-Laufzeit (Temurin 21) …"
    mkdir -p "$JAVA"
    TMPJ="$(mktemp -d)"; trap 'rm -rf "$TMPJ"' EXIT
    curl -fsSL --max-time 600 -o "$TMPJ/jre.tar.gz" \
        "https://api.adoptium.net/v3/binary/latest/21/ga/linux/x64/jre/hotspot/normal/eclipse" \
        || weg "Die Java-Laufzeit liess sich nicht herunterladen."
    tar -xzf "$TMPJ/jre.tar.gz" -C "$JAVA" --strip-components=1
fi
[ -x "$JAVA/bin/java" ] || weg "Java fehlt: $JAVA/bin/java"
gut "Java bereit: $("$JAVA/bin/java" -version 2>&1 | head -1)"

# ---- LanguageTool -----------------------------------------------------------------------
if [ -n "$NEU" ] || [ ! -f "$LT/$FASSUNG/languagetool-server.jar" ]; then
    echo "Lade LanguageTool (rund 250 MB) …"
    mkdir -p "$LT"
    TMPL="$(mktemp -d)"
    curl -fsSL --max-time 1800 -o "$TMPL/languagetool.zip" \
        "https://languagetool.org/download/LanguageTool-stable.zip" \
        || weg "LanguageTool liess sich nicht herunterladen."
    # Kein unzip auf diesem Server – Python kann es auch.
    python3 -I -m zipfile -e "$TMPL/languagetool.zip" "$LT/"
    rm -rf "$TMPL"
fi
[ -f "$LT/$FASSUNG/languagetool-server.jar" ] || weg "LanguageTool fehlt: $LT/$FASSUNG"
ln -sfn "$FASSUNG" "$LT/aktuell"
gut "LanguageTool bereit: $LT/aktuell ($(du -sh "$LT/$FASSUNG" | cut -f1))"

# ---- Einstellungen des Servers ------------------------------------------------------------
# cacheSize: LanguageTool merkt sich geprueften Text. Beim Lernen und Schreiben kommt
# derselbe Satz oft mehrfach – der zweite Lauf ist dann sofort da.
cat > "$LT/server.properties" <<'EOP'
cacheSize=2000
cacheTTLSeconds=3600
maxTextLength=12000
maxCheckTimeMillis=20000
EOP
gut "Einstellungen geschrieben: $LT/server.properties"

# ---- Benutzerdienst -------------------------------------------------------------------------
mkdir -p "$HOME/.config/systemd/user"
install -m 0644 "$EIGENER/blueprinthub-sprachpruefung.service" \
    "$HOME/.config/systemd/user/blueprinthub-sprachpruefung.service"
systemctl --user daemon-reload
systemctl --user enable --now blueprinthub-sprachpruefung
gut "Dienst eingeschaltet (blueprinthub-sprachpruefung)"

# ---- Probelauf -----------------------------------------------------------------------------
# Der erste Aufruf je Sprache laedt deren Regeln; Deutsch braucht dafuer ein paar Sekunden.
echo "Warte auf den Dienst …"
for _ in $(seq 1 60); do
    if curl -fsS --max-time 5 "http://127.0.0.1:$PORT/v2/languages" > /dev/null 2>&1; then break; fi
    sleep 2
done
curl -fsS --max-time 10 "http://127.0.0.1:$PORT/v2/languages" > /dev/null \
    || weg "Der Dienst antwortet nicht auf Port $PORT. Sieh nach mit: journalctl --user -u blueprinthub-sprachpruefung -n 50"

for PAAR in "de-DE:Die Katze hat ein Mause gefangen.:1" "en-US:He go to school and dont likes it.:1" \
            "fr:Je suis aller au marché hier.:0" "es:Ola, como estas hoy.:0"; do
    SPRACHE="${PAAR%%:*}"; REST="${PAAR#*:}"; TEXT="${REST%:*}"
    ANZAHL=$(curl -fsS --max-time 60 -X POST "http://127.0.0.1:$PORT/v2/check" \
        -d "language=$SPRACHE" --data-urlencode "text=$TEXT" \
        | python3 -I -c "import sys,json; print(len(json.load(sys.stdin)['matches']))") \
        || weg "Pruefung fuer $SPRACHE lief nicht durch."
    gut "$SPRACHE antwortet ($ANZAHL Hinweise im Probesatz)"
done

echo
gut "Fertig. Belegt: $(du -sh "$JAVA" | cut -f1) Java, $(du -sh "$LT" | cut -f1) LanguageTool."
echo "Die Website findet den Dienst von selbst; Einstellungen in appsettings unter \"Sprachpruefung\"."
echo "Hinweis: Ohne die zusaetzlichen n-Gramm-Daten (mehrere GB) erkennt LanguageTool keine"
echo "Verwechslungen wie das/dass. Tippfehler und viele Grammatikregeln findet es trotzdem."
