#!/usr/bin/env bash
# Sichert die komplette App einschließlich Umami und Zugangsdaten verschlüsselt.
# Aufruf: ./backup-usb.sh [--voll] [Zielordner]   (Standard: USB-Stick D-LIVE)
#   --voll  bleibt kompatibel; ab jetzt ist jeder Aufruf eine Vollsicherung.
set -Eeuo pipefail
umask 077

if [ "${1:-}" = "--voll" ]; then shift; fi
[ "$#" -le 1 ] || { echo "Aufruf: $0 [--voll] [Zielordner]" >&2; exit 1; }

projekt="$(cd "$(dirname "$0")" && pwd)"
app="$projekt/Karteikarten WebApp"
basis="$(basename "$projekt")"
geraet="$(readlink -e '/dev/disk/by-label/D-LIVE\x2013_7')" \
    || { echo "USB-Gerät D-LIVE 13_7 nicht gefunden." >&2; exit 1; }
[ -b "$geraet" ] || { echo "USB-Ziel ist kein Blockgerät." >&2; exit 1; }

# Lokale Sperre: exFAT unterstützt keine verlässlichen Unix-Dateisperren.
sperrordner="${XDG_RUNTIME_DIR:-$HOME/.cache}/blueprinthub"
mkdir -p "$sperrordner"
exec 9>"$sperrordner/backup-usb.lock"
flock -n 9 || { echo "Eine USB-Sicherung läuft bereits." >&2; exit 1; }

schluessel="$HOME/.local/share/blueprinthub-backup-schluessel"
empfaenger_datei="$HOME/.config/blueprinthub/backup-empfaenger.txt"
if [ ! -s "$empfaenger_datei" ] || [ ! -d "$schluessel" ]; then
    echo "Vollbackup noch nicht eingerichtet. Einmal als normaler Benutzer ausführen:" >&2
    echo "python3 deploy/backup/einrichten.py" >&2
    exit 1
fi
empfaenger="$(<"$empfaenger_datei")"
[[ "$empfaenger" =~ ^[A-F0-9]{40,64}$ ]] \
    || { echo "Ungültiger Sicherungsempfänger; Schlüsselkonfiguration prüfen." >&2; exit 1; }
gpg_befehl=(gpg --homedir "$schluessel" --batch --no-tty --pinentry-mode loopback --passphrase "")
if [ ! -x /usr/local/sbin/blueprinthub-umami-export ]; then
    echo "Umami-Vollbackup benötigt einmalige Administratorfreigabe. Im eigenen Terminal ausführen:" >&2
    echo "sudo python3 deploy/backup/umami-installieren.py" >&2
    exit 1
fi

if ! findmnt -rn -S "$geraet" -o SOURCE >/dev/null; then
    udisksctl mount -b "$geraet"
fi
stick="${1:-$(findmnt -n -S "$geraet" -o TARGET)}"
stick="$(realpath -e "$stick")"
pruefe_mount() {
    local quelle
    quelle="$(findmnt -rn -T "$stick" -o SOURCE)" \
        || { echo "USB-Mount fehlt: $stick" >&2; return 1; }
    [ "$(readlink -e "$quelle")" = "$geraet" ] \
        || { echo "Ziel liegt nicht auf dem USB-Gerät D-LIVE 13_7: $stick" >&2; return 1; }
}
pruefe_mount

tmp=""
teil=""
aufraeumen() {
    local status=$?
    trap - EXIT
    if [ -n "$teil" ] && [ -e "$teil" ]; then
        rm -- "$teil" || status=1
    fi
    if [ -n "$tmp" ]; then
        # Nur das exakt für diesen Lauf angelegte private Verzeichnis aufräumen.
        python3 - "$tmp" "$sperrordner" <<'PY' || status=1
from pathlib import Path
import shutil
import sys
path, parent = map(Path, sys.argv[1:])
if path.parent.resolve() != parent.resolve() or not path.name.startswith("vollbackup."):
    raise SystemExit("Unerwarteter temporärer Sicherungspfad; kein Löschen.")
shutil.rmtree(path)
PY
    fi
    exit "$status"
}
trap aufraeumen EXIT
trap 'echo "USB-Sicherung fehlgeschlagen (Zeile $LINENO)." >&2' ERR
trap 'exit 130' INT
trap 'exit 143' TERM

# Datenbank konsistent sichern (auch bei laufender App).
test -s "$app/karteikarten.db" \
    || { echo "Quelldatenbank fehlt oder ist leer." >&2; exit 1; }
tmp="$(mktemp -d "$sperrordner/vollbackup.XXXXXXXX")"
mkdir -p "$tmp/blueprinthub"
sqlite3 -readonly "$app/karteikarten.db" ".timeout 10000" ".backup '$tmp/blueprinthub/karteikarten.db'"
# Nur den eigenen Snapshot auf Einzeldatei-Modus umstellen, niemals die Live-DB.
[ "$(sqlite3 "$tmp/blueprinthub/karteikarten.db" 'PRAGMA journal_mode=DELETE;')" = delete ]
[ "$(sqlite3 -readonly "$tmp/blueprinthub/karteikarten.db" 'PRAGMA integrity_check;')" = ok ] \
    || { echo "Datenbank-Prüfung fehlgeschlagen." >&2; exit 1; }
python3 "$projekt/deploy/backup/konfiguration.py" "$tmp/blueprinthub/konfiguration"
if [ -f "$HOME/.config/blueprinthub/librechat.json" ]; then
    python3 "$projekt/deploy/librechat/sichern.py" "$tmp/blueprinthub/librechat"
fi
if ! timeout 300 sudo -n /usr/local/sbin/blueprinthub-umami-export > "$tmp/blueprinthub/umami.dump"; then
    echo "Umami-Export/Wiederherstellungsprüfung fehlgeschlagen. Kein vollständiges Archiv erstellt." >&2
    echo "Bei fehlender Freigabe einmal sudo python3 deploy/backup/umami-installieren.py ausführen." >&2
    exit 1
fi
[ "$(head -c 5 "$tmp/blueprinthub/umami.dump")" = PGDMP ] \
    || { echo "Umami-Export ist kein PostgreSQL-Custom-Dump." >&2; exit 1; }
printf '%s\n' \
    "Sicherung erstellt: $(date --iso-8601=seconds)" \
    "Enthalten: vollständiger Projektcode, Uploads/PDFs, Build-Ordner, Spiele und Assets." \
    "Konsistenter SQLite-Snapshot und Umami-PostgreSQL-Custom-Dump mit Testwiederherstellung." \
    "Private App-/Umami-Konfiguration, .env-Dateien im Projekt, ASP.NET-DataProtection-Schlüssel." \
    "Falls eingerichtet: LibreChat-MongoDB-Export, OIDC-Snapshot, Dateien und private Verschluesselungsschluessel." \
    "Caddy-Konfiguration und Desktop-/optionale Dienstdatei." \
    "GPG-Empfänger: $empfaenger; Archiv vollständig verschlüsselt." \
    "Wiederherstellungsschlüssel absichtlich separat aufbewahren, niemals nur in diesem Archiv." \
    "Keine Vollsicherung des Betriebssystems. Temporäre Spielräume und rein browserlokale Daten sind nicht dauerhaft servergespeichert." \
    > "$tmp/blueprinthub/SICHERUNGSUMFANG.txt"

name="blueprinthub-voll"

ziel="$stick/Karteikarten"
mkdir -p "$ziel"
# Auch einen umgebogenen Unterordner (z.B. Symlink auf die lokale Platte) ablehnen.
[ "$(readlink -e "$(findmnt -rn -T "$ziel" -o SOURCE)")" = "$geraet" ] \
    || { echo "Backup-Unterordner liegt nicht auf dem USB-Gerät." >&2; exit 1; }
cd "$ziel"
# Das Arbeitsverzeichnis hält das echte Dateisystem fest, auch bei einem Unmount.
teil="$(mktemp ".$name-$(date +%F_%H-%M-%S)-XXXXXX.tar.gz.gpg.partial")"
archiv="${teil#.}"
archiv="${archiv%.partial}"
# Code 1 heißt bei tar nur „eine Datei hat sich beim Lesen geändert“. Das ist nach einer Auslieferung normal und warf am 27.12.2026 sieben
# Sicherungen weg. Echte Fehler haben Code 2. Die Datenbank ist eine eigene, in sich stimmige Kopie, und das Archiv wird unten geprüft.
{ tar -czf - \
    "--exclude=$basis/Karteikarten WebApp/karteikarten.db*" \
    -C "$tmp" blueprinthub \
    -C "$projekt/.." "$basis" || [ $? -eq 1 ]; } \
    | "${gpg_befehl[@]}" --trust-model always --recipient "$empfaenger" \
        --compress-algo none --output "$teil" --yes --encrypt

"${gpg_befehl[@]}" --decrypt "$teil" | tar -tzf - > "$tmp/archivinhalt"
grep -Fxq 'blueprinthub/karteikarten.db' "$tmp/archivinhalt"
grep -Fxq 'blueprinthub/umami.dump' "$tmp/archivinhalt"
grep -Fxq "$basis/Karteikarten WebApp/Program.cs" "$tmp/archivinhalt"
if grep -Fq "$basis/Karteikarten WebApp/karteikarten.db" "$tmp/archivinhalt"; then
    echo "Ungeprüfte Live-Datenbank im Archiv entdeckt." >&2
    exit 1
fi
mkdir "$tmp/wiederhergestellt"
"${gpg_befehl[@]}" --decrypt "$teil" \
    | tar -xzf - -C "$tmp/wiederhergestellt" blueprinthub
diff -qr "$tmp/blueprinthub" "$tmp/wiederhergestellt/blueprinthub"
[ "$(sqlite3 -readonly "$tmp/wiederhergestellt/blueprinthub/karteikarten.db" 'PRAGMA integrity_check;')" = ok ] \
    || { echo "Wiederherstellungsprüfung fehlgeschlagen." >&2; exit 1; }
pruefe_mount
sync -f "$teil"
# Gleicher Datenträger: atomare Umbenennung; niemals bestehende Archive überschreiben.
mv -T -n -- "$teil" "$archiv"
[ ! -e "$teil" ] || { echo "Archivname existiert bereits; nichts überschrieben." >&2; exit 1; }
teil=""
sync -f .

# Nur nach erfolgreicher Prüfung aufräumen. Sobald AUFRAEUMEN_AB Archive beisammen
# sind, bleiben die BEHALTEN neuesten übrig. Der Bestand wächst also von 10 auf 20 und
# fällt dann wieder auf 10 zurück, statt unbegrenzt zu wachsen: jedes Archiv ist eine
# eigenständige Vollsicherung, keines baut auf einem anderen auf.
# Ausschließlich eigene Archivnamen berücksichtigen; andere USB-Daten bleiben unberührt.
AUFRAEUMEN_AB=20
BEHALTEN=10
pruefe_mount
archive_suchen() {
    find . -maxdepth 1 -regextype posix-extended -type f \
        -regex "./$name-[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}-[[:alnum:]]{6}\.tar\.gz\.gpg" \
        "$@"
}
vorhanden="$(archive_suchen -printf 'x' | wc -c)"
if [ "$vorhanden" -ge "$AUFRAEUMEN_AB" ]; then
    archive_suchen -printf '%T@ %f\0' \
        | sort -z -nr | tail -z -n +$((BEHALTEN + 1)) \
        | while IFS= read -r -d '' alt; do rm -- "${alt#* }"; done
    echo "Aufgeräumt: $vorhanden Archive vorgefunden, die $BEHALTEN neuesten behalten."
fi
sync -f .

echo "Verschlüsseltes App-Vollbackup OK: $ziel/$archiv ($(stat -c %s "$archiv") Bytes)"
echo "Enthalten: kompletter Projektbestand, SQLite, Umami/PostgreSQL, private Konfiguration und Zugangsdaten."
echo "Geprüft: Entschlüsselung, Archivinhalt, bytegleiche Wiederherstellung, SQLite-Integrität und Umami-Testwiederherstellung."

# Danach: Entwicklungsordner und GitHub auf den gesicherten Stand bringen (deploy/git-abgleich.sh).
# Ein Fehler hier macht die fertige USB-Sicherung nicht ungültig.
if [ -f "$projekt/deploy/git-abgleich.sh" ]; then
    echo
    echo "Git-Abgleich (Entwicklungsordner und GitHub):"
    bash "$projekt/deploy/git-abgleich.sh" || echo "Git-Abgleich unvollständig – die USB-Sicherung selbst ist trotzdem OK."
fi
