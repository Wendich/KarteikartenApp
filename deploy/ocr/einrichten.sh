#!/bin/bash
# Richtet die Texterkennung ein (Seite „Foto einlesen“, /karten/foto).
#
# Anders als Übersetzer, Vorlesen und Rechtschreibprüfung läuft das hier NICHT in einer eigenen
# Python-Umgebung im Heimatverzeichnis: Tesseract ist ein Systemprogramm und kommt aus der
# Paketverwaltung. Deshalb braucht dieser eine Schritt Root-Rechte – und deshalb macht das
# Skript ihn nicht heimlich, sondern zeigt ihn an und fragt.
#
# Aufruf:
#   bash deploy/ocr/einrichten.sh                # nur nachsehen, was fehlt
#   bash deploy/ocr/einrichten.sh --installieren # fehlende Pakete mit sudo nachinstallieren
set -euo pipefail

PAKETE=(tesseract-ocr tesseract-ocr-deu tesseract-ocr-eng tesseract-ocr-spa tesseract-ocr-fra)
PROGRAMM=/usr/bin/tesseract

rot=$'\e[31m'; gelb=$'\e[33m'; gruen=$'\e[32m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gelb=""; gruen=""; normal=""; }
gut()  { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
hin()  { printf '%s!%s %s\n' "$gelb" "$normal" "$*"; }
weg()  { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

installieren=0
[ "${1:-}" = "--installieren" ] && installieren=1

if [ ! -x "$PROGRAMM" ]; then
    hin "Tesseract ist nicht installiert ($PROGRAMM fehlt)."
    if [ "$installieren" -eq 0 ]; then
        echo
        echo "So wird es installiert (fragt nach deinem Passwort):"
        echo "  sudo apt install -y ${PAKETE[*]}"
        echo
        echo "Oder lass es dieses Skript tun:"
        echo "  bash deploy/ocr/einrichten.sh --installieren"
        echo
        echo "Belegt rund 50 MB. Die Website merkt die Installation beim nächsten Neustart"
        echo "(bash entwicklung.sh deploy) und zeigt die Seite dann ohne Hinweis an."
        exit 1
    fi
    echo "Installiere: ${PAKETE[*]}"
    sudo apt-get install -y "${PAKETE[@]}" || weg "Die Installation ist fehlgeschlagen."
fi

[ -x "$PROGRAMM" ] || weg "Tesseract ist immer noch nicht da ($PROGRAMM)."
gut "Tesseract ist da: $("$PROGRAMM" --version 2>&1 | head -1)"

# Welche Sprachdateien liegen vor? Ohne „deu“ ist die Seite für deutsche Hefte nutzlos.
SPRACHEN="$("$PROGRAMM" --list-langs 2>&1 | tail -n +2 | tr '\n' ' ')"
gut "Sprachdateien: $SPRACHEN"

fehlt=0
for sprache in deu eng; do
    case " $SPRACHEN " in
        *" $sprache "*) gut "Sprache $sprache vorhanden" ;;
        *) hin "Sprache $sprache fehlt (Paket tesseract-ocr-$sprache)"; fehlt=1 ;;
    esac
done
[ "$fehlt" -eq 0 ] || weg "Mindestens eine Sprachdatei fehlt – siehe oben."

echo
gut "Fertig. Die Seite „📷 Foto einlesen“ steht auf jeder Stapelseite unter"
echo "  „Importieren & Exportieren“ bereit."
echo "Einstellungen (Kerne, Seitenaufteilung, Zeitgrenze) in appsettings unter \"Texterkennung\"."
