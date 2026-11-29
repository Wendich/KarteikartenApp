#!/usr/bin/env bash
# Startet die WebApp im Produktionsmodus (nur auf 127.0.0.1:5000).
# Solange die App läuft, wird alle 3 Stunden ein komplettes Backup auf den USB-Stick
# (Ordner "Karteikarten") geschrieben. Ohne Stick wird der Durchlauf übersprungen.
set -eu
projekt="$(cd "$(dirname "$0")" && pwd)"
browser=0
case "${1:-}" in
    "") ;;
    --browser) browser=1 ;;
    *) printf 'Unbekanntes Argument: %s\n' "$1" >&2; exit 1 ;;
esac
runtime="${XDG_RUNTIME_DIR:-/run/user/$(id -u)}"
[ -d "$runtime" ] || { printf 'Benutzer-Laufzeitverzeichnis fehlt: %s\n' "$runtime" >&2; exit 1; }
exec 9>"$runtime/blueprinthub-start.lock"
flock -n 9 || { printf 'BlueprintHub läuft bereits in einem anderen Terminal. Dort zuerst Strg+C drücken.\n' >&2; exit 1; }
if curl --noproxy '*' --silent --max-time 2 --output /dev/null http://127.0.0.1:5000/; then
    printf 'Port 5000 ist bereits belegt. Beende die bestehende App, bevor du sie hier startest.\n' >&2
    exit 1
fi

app_pid=""
backup_pid=""
browser_pid=""
aufraeumen() {
    trap - EXIT INT TERM HUP
    for pid in "$app_pid" "$backup_pid" "$browser_pid"; do
        if [ -n "$pid" ]; then kill "$pid" 2>/dev/null || true; fi
    done
    for pid in "$app_pid" "$backup_pid" "$browser_pid"; do
        if [ -n "$pid" ]; then wait "$pid" 2>/dev/null || true; fi
    done
}
trap aufraeumen EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
trap 'exit 129' HUP

cd "$projekt/Karteikarten WebApp"
export ASPNETCORE_ENVIRONMENT=Production
printf 'BlueprintHub startet in diesem Terminal. Zum Beenden Strg+C drücken.\n'
# Ausgelieferte Version (entwicklung.sh deploy) hat Vorrang: sie wird ohne Neubau gestartet,
# damit ein automatisches Zurück nicht beim nächsten Start wieder überbaut wird.
versionen="${BLUEPRINTHUB_VERSIONEN:-$HOME/.local/share/blueprinthub/deploy}"
if [ -f "$versionen/aktuell/Karteikarten WebApp.dll" ]; then
    app_dll="$(readlink -f "$versionen/aktuell")/Karteikarten WebApp.dll"
    printf 'Starte ausgelieferte Version %s.\n' "$(basename "$(dirname "$app_dll")")"
else
    dotnet build --configuration Release --no-restore
    app_dll="bin/Release/net10.0/Karteikarten WebApp.dll"
fi

(
    exec 9>&-
    kind_pid=""
    backup_aufraeumen() {
        trap - EXIT INT TERM HUP
        if [ -n "$kind_pid" ]; then
            kill "$kind_pid" 2>/dev/null || true
            wait "$kind_pid" 2>/dev/null || true
        fi
    }
    trap backup_aufraeumen EXIT
    trap 'exit 0' INT TERM HUP
    # Hintergrundkinder ignorieren Strg+C und würden ein Zeitfenster überleben,
    # in dem das Signal zwischen "&" und der PID-Zuweisung eintrifft. Der
    # Kernel beendet sie über --pdeathsig unabhängig davon mit.
    while true; do
        setpriv --pdeathsig TERM bash "$projekt/backup-usb.sh" --voll &
        kind_pid=$!
        wait "$kind_pid" || printf 'USB-Sicherung fehlgeschlagen (%s). Details stehen oben; nächster Versuch in 3 Stunden.\n' "$(date +%F_%H:%M)" >&2
        kind_pid=""
        setpriv --pdeathsig TERM sleep 3h &
        kind_pid=$!
        wait "$kind_pid"
        kind_pid=""
    done
) &
backup_pid=$!

dotnet "$app_dll" &
app_pid=$!

if [ "$browser" -eq 1 ]; then
    (
        exec 9>&-
        url="https://blueprinthub.org/"
        bereit=0
        for ((versuch = 0; versuch < 90; versuch++)); do
            if curl --noproxy '*' --silent --fail --max-time 2 --output /dev/null http://127.0.0.1:5000/; then
                bereit=1
                break
            fi
            kill -0 "$app_pid" 2>/dev/null || exit 1
            sleep 1
        done
        if [ "$bereit" -ne 1 ]; then
            printf 'Die App wurde nicht rechtzeitig bereit. Bitte die Startausgabe in diesem Terminal prüfen.\n' >&2
            exit 1
        fi
        if ! curl --silent --show-error --fail --location --max-time 20 --output /dev/null "$url"; then
            printf 'Die App läuft lokal, aber %s ist noch nicht erreichbar. Caddy und Internetverbindung prüfen.\n' "$url" >&2
            exit 1
        fi
        firefox_status=0
        pgrep -u "$(id -u)" -x 'firefox|firefox-bin' >/dev/null || firefox_status=$?
        if [ "$firefox_status" -eq 0 ]; then
            printf 'BlueprintHub ist unter %s bereit. Firefox bleibt unverändert; benutze deinen vorhandenen Tab.\n' "$url"
        elif [ "$firefox_status" -eq 1 ]; then
            firefox "$url"
        else
            printf 'Firefox-Prozessprüfung fehlgeschlagen (Status %s). Es wird kein Browser geöffnet.\n' "$firefox_status" >&2
            exit 1
        fi
    ) &
    browser_pid=$!
fi

wait "$app_pid"
