#!/usr/bin/env bash
# Werkzeugkiste für Entwicklung, Test und Auslieferung von BlueprintHub.
#
# Fasst die immer gleichen Handgriffe in je einem Aufruf zusammen und gibt
# absichtlich wenig aus: pro Schritt eine Zeile, Einzelheiten nur bei Fehlern.
# Vollständige Protokolle liegen danach unter $LAUF (siehe "status").
#
#   bash entwicklung.sh pruefen      # bauen + Testserver + Tests + aufräumen
#   bash entwicklung.sh hilfe        # alle Befehle
set -uo pipefail

# Ohne angemeldete Desktop-Sitzung - etwa in einer SSH-Sitzung oder einem Dienst -
# fehlen diese beiden Angaben. Dann findet "systemctl --user" den Benutzerdienst
# blueprinthub nicht, der Deploy haelt die laufende Produktion faelschlich fuer tot
# und geht in den Desktop-Zweig, der im schlechtesten Fall Prozesse abschiesst.
# Deshalb hier nachtragen, sobald der Benutzerdienst-Bus erreichbar ist.
if [ -z "${XDG_RUNTIME_DIR:-}" ] && [ -d "/run/user/$(id -u)" ]; then
    export XDG_RUNTIME_DIR="/run/user/$(id -u)"
fi
if [ -z "${DBUS_SESSION_BUS_ADDRESS:-}" ] && [ -S "${XDG_RUNTIME_DIR:-}/bus" ]; then
    export DBUS_SESSION_BUS_ADDRESS="unix:path=$XDG_RUNTIME_DIR/bus"
fi

PROJEKT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP="$PROJEKT/Karteikarten WebApp"
DLL="bin/Debug/net10.0/Karteikarten WebApp.dll"
LAUF="${BLUEPRINTHUB_LAUF:-/tmp/blueprinthub-dev}"
# Gehört der Ordner einem anderen Benutzer – etwa weil das Skript schon einmal als root lief
# (Tailscale-SSH meldet gern als root an) –, können wir dort nichts schreiben. Dann weichen wir auf
# einen eigenen Ordner aus, statt an jeder Protokolldatei zu scheitern.
if ! mkdir -p "$LAUF" 2>/dev/null || [ ! -w "$LAUF" ]; then
    LAUF="$LAUF-$(id -un)"
    mkdir -p "$LAUF" 2>/dev/null || true
fi
PORT="${BLUEPRINTHUB_TESTPORT:-5311}"
PROD_PORT=5000
PROD_URL="https://blueprinthub.org/"
# Ausgelieferte Versionen für das automatische Zurück (start-produktion.sh startet "aktuell").
VERSIONEN="${BLUEPRINTHUB_VERSIONEN:-$HOME/.local/share/blueprinthub/deploy}"
VERSIONEN_BEHALTEN=6
TEST_DB="$LAUF/test.db"
# Lokale Werkzeuge ohne Root: Node.js, Playwright und dessen Chromium (siehe "werkzeuge").
WERKZEUGE="$HOME/.local/share/blueprinthub"
[ -x "$WERKZEUGE/node/bin/node" ] && PATH="$WERKZEUGE/node/bin:$PATH"
SERVER_LOG="$LAUF/testserver.log"

# Testgruppen. "standard" läuft bei "pruefen" ohne weitere Angabe.
GRUPPE_STANDARD=(navigation gastkarten notizen rechner gluecksrad kartenki werkzeuge wetter farben stems musik liedumbau opendaw)
GRUPPE_SPIELE=(spiele-regression boerse)
GRUPPE_PYTHON=(py:startskripte_test py:backup_usb_test py:rechner_csp_hashes py:deploy_zurueck_test py:git_abgleich_test)

rot=$'\e[31m'; gruen=$'\e[32m'; gelb=$'\e[33m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; gelb=""; normal=""; }

melde()  { printf '%s\n' "$*"; }
gut()    { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
schlecht() { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; }
hinweis(){ printf '%s!%s %s\n' "$gelb" "$normal" "$*"; }
abbruch(){ schlecht "$*"; exit 1; }

# Zeigt höchstens die letzten Zeilen einer Protokolldatei, damit die Ausgabe knapp bleibt.
auszug() {
    local datei="$1" zeilen="${2:-20}"
    [ -f "$datei" ] || return 0
    printf '  ---- %s (letzte %s Zeilen) ----\n' "$(basename "$datei")" "$zeilen"
    tail -n "$zeilen" "$datei" | sed 's/^/  /'
    printf '  ---- vollständig: %s ----\n' "$datei"
}

# ---------------------------------------------------------------- Umgebung ---

# Findet die node_modules mit Playwright (Session-Ordner wechseln je Sitzung).
node_pfad() {
    local k
    if [ -n "${NODE_PATH:-}" ] && [ -d "$NODE_PATH/playwright-core" ]; then
        printf '%s' "$NODE_PATH"; return 0
    fi
    for k in "$WERKZEUGE/browser-tools/node_modules" \
             $(ls -dt "$HOME"/.copilot/session-state/*/files/browser-tools/node_modules 2>/dev/null) \
             "$PROJEKT/Tests/node_modules" "$HOME/node_modules"; do
        [ -d "$k/playwright-core" ] && { printf '%s' "$k"; return 0; }
    done
    return 1
}

# Firefox von Playwright liegt neben den node_modules.
browser_pfad() {
    local np="$1"
    printf '%s' "$(dirname "$(dirname "$np")")/browsers"
}

chromium_pfad() {
    local k bp="${1:-}"
    for k in "${CHROMIUM_PATH:-}" /usr/bin/chromium /usr/bin/chromium-browser /usr/bin/google-chrome-stable \
             $( [ -n "$bp" ] && ls -d "$bp"/chromium-*/chrome-linux*/chrome 2>/dev/null | sort -V | tail -1 ); do
        [ -n "$k" ] && [ -x "$k" ] && { printf '%s' "$k"; return 0; }
    done
    return 1
}

# ------------------------------------------------------------------- Bauen ---

# Syntaxprüfung der eigenen Skripte: ein Fehler legt sonst die ganze Seite lahm.
js_pruefen() {
    # Nicht nur fragen, ob es node gibt, sondern ob es wirklich läuft: Ein Platzhalter im PATH oder
    # eine geerbte Shell-Funktion hat sonst jede Datei als "Syntaxfehler" gemeldet.
    if ! command -v node >/dev/null 2>&1 || ! node --version >/dev/null 2>&1; then
        hinweis "Node.js fehlt oder läuft nicht – JavaScript-Syntax NICHT geprüft (sudo apt install nodejs)"
        return 0
    fi
    local datei ausgabe fehler=0
    for datei in "$APP"/wwwroot/js/*.js "$APP"/wwwroot/boerse/spiel/*.js; do
        [ -e "$datei" ] || continue   # Ordner ohne .js-Dateien
        # Die Meldung bleibt im Arbeitsspeicher: Eine nicht beschreibbare Protokolldatei hat hier
        # früher für JEDE Datei einen Syntaxfehler gemeldet, obwohl node gar nicht erst lief.
        ausgabe="$(node --check "$datei" 2>&1)" && continue
        case "$ausgabe" in
            *"not found"*|*"Permission denied"*|*"cannot execute"*)
                hinweis "Node.js nicht benutzbar ($ausgabe) – JavaScript-Syntax NICHT geprüft"
                return 0 ;;
        esac
        schlecht "JavaScript-Syntaxfehler in ${datei#"$PROJEKT"/}"
        printf '%s\n' "$ausgabe" | head -6 | sed 's/^/  /'
        fehler=1
    done
    return "$fehler"
}

bauen() {
    local konfig="${1:-Debug}"
    local protokoll="$LAUF/build-$konfig.log"
    mkdir -p "$LAUF"
    js_pruefen || return 1
    if dotnet build "$APP/Karteikarten WebApp.csproj" --configuration "$konfig" \
         --nologo >"$protokoll" 2>&1; then
        gut "Build ($konfig) ohne Fehler"
        return 0
    fi
    schlecht "Build ($konfig) fehlgeschlagen"
    grep -E "error|Fehler" "$protokoll" | head -20 | sed 's/^/  /'
    auszug "$protokoll" 10
    return 1
}

# -------------------------------------------------------------- Testserver ---

# PID des Prozesses, der den Testport hält – nur wenn es wirklich unsere App ist.
server_pid() {
    local pid
    for pid in $(ss -lptnH "sport = :$PORT" 2>/dev/null \
                 | grep -o 'pid=[0-9]*' | cut -d= -f2 | sort -u); do
        if tr '\0' ' ' <"/proc/$pid/cmdline" 2>/dev/null \
           | grep -q "Karteikarten WebApp.dll"; then
            printf '%s' "$pid"; return 0
        fi
    done
    return 1
}

server_bereit() {
    curl --noproxy '*' --silent --max-time 2 --output /dev/null \
         --write-out '%{http_code}' "http://127.0.0.1:$PORT/" 2>/dev/null \
         | grep -qE '^(200|429)$'
}

server_start() {
    local frisch=1
    [ "${1:-}" = "--behalten" ] && frisch=0

    if server_pid >/dev/null; then
        gut "Testserver läuft bereits auf Port $PORT (PID $(server_pid))"
        return 0
    fi
    [ -f "$APP/$DLL" ] || abbruch "Es gibt noch keinen Build: erst 'bauen' aufrufen."
    mkdir -p "$LAUF"
    # Mit der Datenbank gehen auch die Sicherungen von openDAW: ihre Ordner sind nach der
    # Kontonummer benannt, und die Nummern beginnen in einer frischen Datenbank wieder bei 1.
    [ "$frisch" -eq 1 ] && rm -f "$TEST_DB" "$TEST_DB"-shm "$TEST_DB"-wal \
        && rm -rf "$LAUF/daw-wolke"

    # Wichtig: Port per Kommandozeile (schlägt appsettings), contentRoot aufs
    # Projekt (sonst fehlt wwwroot), Ausgabe in Datei (eine Pipe killt den Server).
    #
    # Die Arbeitsordner des Testservers stehen in appsettings.Development.json
    # ("Stems:Arbeit", "Musik:Arbeit", "DawWolke:Ordner" – alle unter /tmp/blueprinthub-dev).
    # Das muss so bleiben: MusikAufraeumer leert seinen Arbeitsordner beim Start restlos,
    # mit dem Vorgabepfad würde jeder Teststart der laufenden Website die Dateien
    # wegräumen. (StemAufraeumer löscht nur Altes und wäre harmlos.)
    (
        cd "$APP" || exit 1
        ASPNETCORE_ENVIRONMENT=Development \
        Logging__LogLevel__Default=Warning \
        ConnectionStrings__DefaultConnection="Data Source=$TEST_DB" \
        exec setsid dotnet "$DLL" --urls "http://127.0.0.1:$PORT" \
             --contentRoot "$APP" >"$SERVER_LOG" 2>&1
    ) &
    disown 2>/dev/null || true

    local i
    for ((i = 0; i < 60; i++)); do
        server_bereit && { gut "Testserver bereit auf http://127.0.0.1:$PORT"; return 0; }
        sleep 1
    done
    schlecht "Testserver wurde nicht bereit"
    auszug "$SERVER_LOG" 20
    return 1
}

server_stop() {
    local pid
    if ! pid="$(server_pid)"; then
        melde "Kein Testserver auf Port $PORT."
        return 0
    fi
    kill -TERM "$pid" 2>/dev/null
    local i
    for ((i = 0; i < 20; i++)); do
        kill -0 "$pid" 2>/dev/null || { gut "Testserver beendet (PID $pid)"; return 0; }
        sleep 0.5
    done
    kill -KILL "$pid" 2>/dev/null
    gut "Testserver hart beendet (PID $pid)"
}

# Wartet, bis das Ratenlimit abgeklungen ist (die App antwortet sonst mit 429).
ratenlimit_abwarten() {
    local i code
    for ((i = 0; i < 40; i++)); do
        code="$(curl --noproxy '*' --silent --max-time 3 --output /dev/null \
                --write-out '%{http_code}' "http://127.0.0.1:$PORT/" 2>/dev/null)"
        [ "$code" = "429" ] || return 0
        sleep 5
    done
    hinweis "Ratenlimit bleibt bestehen – Test läuft trotzdem an."
}

# -------------------------------------------------------------------- Tests ---

# Übersetzt einen Kurznamen in eine ausführbare Datei.
test_datei() {
    local name="$1"
    case "$name" in
        py:*) printf '%s' "$PROJEKT/Tests/${name#py:}.py" ;;
        spiele-regression) printf '%s' "$PROJEKT/Tests/Spiele.Regression/Spiele.Regression.csproj" ;;
        *) printf '%s' "$PROJEKT/Tests/$name.browser.cjs" ;;
    esac
}

test_einzeln() {
    local name="$1" datei protokoll start dauer
    datei="$(test_datei "$name")"
    protokoll="$LAUF/test-${name//[:\/]/_}.log"
    [ -e "$datei" ] || { hinweis "übersprungen: $name (nicht gefunden)"; return 0; }

    start=$SECONDS
    case "$name" in
        py:*)
            python3 "$datei" >"$protokoll" 2>&1
            ;;
        spiele-regression)
            dotnet run --project "$datei" >"$protokoll" 2>&1
            ;;
        *)
            ratenlimit_abwarten
            NODE_PATH="$NP" \
            PLAYWRIGHT_BROWSERS_PATH="$BP" \
            CHROMIUM_PATH="$CP" \
            TEST_BROWSER="${TEST_BROWSER:-chromium}" \
            TEST_URL="http://127.0.0.1:$PORT" \
            TEST_ARTIFACTS="$LAUF/artefakte" \
            node "$datei" >"$protokoll" 2>&1
            ;;
    esac
    local status=$?
    dauer=$((SECONDS - start))

    if [ "$status" -eq 0 ]; then
        gut "$name (${dauer}s)"
        return 0
    fi
    schlecht "$name (${dauer}s, Status $status)"
    auszug "$protokoll" 15
    return 1
}

tests_laufen() {
    local namen=("$@") name fehler=0
    NP="$(node_pfad)" || abbruch "Playwright nicht gefunden. NODE_PATH setzen oder browser-tools installieren."
    BP="$(browser_pfad "$NP")"
    command -v node >/dev/null 2>&1 || abbruch "Node.js nicht gefunden. Einrichten: siehe Kopf von entwicklung.sh (Werkzeuge)."
    CP="$(chromium_pfad "$BP")" || abbruch "Chromium nicht gefunden. CHROMIUM_PATH setzen."
    mkdir -p "$LAUF/artefakte"

    for name in "${namen[@]}"; do
        test_einzeln "$name" || fehler=$((fehler + 1))
    done
    return "$fehler"
}

# Löst Gruppennamen in die einzelnen Tests auf.
namen_aufloesen() {
    local eingabe=("$@") name ergebnis=()
    [ "${#eingabe[@]}" -eq 0 ] && eingabe=(standard)
    for name in "${eingabe[@]}"; do
        case "$name" in
            standard) ergebnis+=("${GRUPPE_STANDARD[@]}") ;;
            spiele)   ergebnis+=("${GRUPPE_SPIELE[@]}") ;;
            python)   ergebnis+=("${GRUPPE_PYTHON[@]}") ;;
            alle)     ergebnis+=("${GRUPPE_STANDARD[@]}" "${GRUPPE_SPIELE[@]}" "${GRUPPE_PYTHON[@]}") ;;
            *)        ergebnis+=("$name") ;;
        esac
    done
    printf '%s\n' "${ergebnis[@]}"
}

# ---------------------------------------------------------------- Abläufe ----

befehl_pruefen() {
    local namen lief_schon=0 fehler=0
    mapfile -t namen < <(namen_aufloesen "$@")
    melde "Prüflauf: ${namen[*]}"
    bauen Debug || return 1
    server_pid >/dev/null && lief_schon=1
    server_start || return 1
    tests_laufen "${namen[@]}"
    fehler=$?
    [ "$lief_schon" -eq 1 ] || server_stop
    if [ "$fehler" -eq 0 ]; then
        gut "Prüflauf vollständig bestanden (${#namen[@]} Tests)"
        return 0
    fi
    schlecht "Prüflauf: $fehler von ${#namen[@]} Tests fehlgeschlagen"
    return 1
}

# Läuft die Produktion gerade? Gibt die PID aus.
prod_pid() {
    local pid
    for pid in $(ss -lptnH "sport = :$PROD_PORT" 2>/dev/null \
                 | grep -o 'pid=[0-9]*' | cut -d= -f2 | sort -u); do
        if tr '\0' ' ' <"/proc/$pid/cmdline" 2>/dev/null \
           | grep -q "Release/net10.0/Karteikarten WebApp.dll"; then
            printf '%s' "$pid"; return 0
        fi
    done
    return 1
}

# Startet die Produktion neu (Benutzerdienst oder Desktop-Verknüpfung).
produktion_neustarten() {
    local pid
    # Auch ein eingerichteter, aber gerade gestoppter Dienst gehoert hierher:
    # sonst endet der Deploy im Desktop-Zweig und meldet faelschlich "laeuft nicht".
    if systemctl --user is-active --quiet blueprinthub 2>/dev/null \
       || systemctl --user is-failed --quiet blueprinthub 2>/dev/null \
       || systemctl --user is-enabled --quiet blueprinthub 2>/dev/null; then
        # Dauerbetrieb über den Benutzerdienst (deploy/server/autostart.sh).
        systemctl --user restart blueprinthub \
            || { schlecht "Neustart von blueprinthub.service fehlgeschlagen."; return 1; }
        gut "Produktion über blueprinthub.service neu gestartet"
        return 0
    fi
    if pid="$(prod_pid)"; then
        # Kette: konsole -> start-kartei-app.sh -> start-produktion.sh -> dotnet.
        # Das Startskript hält einen flock; der Neustart klappt erst, wenn es
        # wirklich beendet ist und Port 5000 wieder frei ist.
        local eltern i
        eltern="$(ps -o ppid= -p "$pid" 2>/dev/null | tr -d ' ')"
        kill -TERM "$pid" 2>/dev/null
        if [ -n "$eltern" ] && [ "$eltern" != "1" ]; then
            kill -TERM "$eltern" 2>/dev/null
        fi
        for ((i = 0; i < 40; i++)); do
            kill -0 "$pid" 2>/dev/null && { sleep 1; continue; }
            [ -n "$eltern" ] && kill -0 "$eltern" 2>/dev/null && { sleep 1; continue; }
            curl --noproxy '*' --silent --max-time 1 --output /dev/null \
                 "http://127.0.0.1:$PROD_PORT/" && { sleep 1; continue; }
            break
        done
        if curl --noproxy '*' --silent --max-time 2 --output /dev/null \
             "http://127.0.0.1:$PROD_PORT/"; then
            schlecht "Port $PROD_PORT ist noch belegt – Neustart abgebrochen."
            return 1
        fi
        gut "Produktion beendet (PID $pid)"
    else
        melde "Produktion lief nicht."
    fi

    local verknuepfung="$HOME/Schreibtisch/Karteikarten-WebApp.desktop"
    if [ -f "$verknuepfung" ] && command -v kioclient >/dev/null 2>&1; then
        kioclient exec "file://$verknuepfung" >/dev/null 2>&1 &
        disown 2>/dev/null || true
        return 0
    fi
    hinweis "Desktop-Verknüpfung fehlt – bitte im Terminal starten: bash start-kartei-app.sh"
    return 1
}

# Prüft, ob die Produktion wirklich läuft: Startseite, OpenID für LibreChat und
# nach einer Wartezeit noch einmal (fängt Abstürze kurz nach dem Start ab).
produktion_pruefen() {
    local i ok=0
    for ((i = 0; i < 90; i++)); do
        if curl --noproxy '*' --silent --fail --max-time 2 --output /dev/null \
             "http://127.0.0.1:$PROD_PORT/"; then
            ok=1; break
        fi
        sleep 1
    done
    [ "$ok" -eq 1 ] || { schlecht "Produktion antwortet nicht auf Port $PROD_PORT."; return 1; }
    if ! curl --noproxy '*' --silent --fail --max-time 5 --output /dev/null \
         -H "Host: blueprinthub.org" -H "X-Forwarded-Proto: https" \
         "http://127.0.0.1:$PROD_PORT/.well-known/openid-configuration"; then
        schlecht "OpenID-Anmeldung (für LibreChat) antwortet nicht."
        return 1
    fi
    sleep 15
    if ! curl --noproxy '*' --silent --fail --max-time 5 --output /dev/null \
         "http://127.0.0.1:$PROD_PORT/"; then
        schlecht "Produktion ist kurz nach dem Start wieder ausgefallen."
        return 1
    fi
    gut "Produktion antwortet (Startseite, OpenID, nach 15 s stabil)"
    if curl --silent --fail --location --max-time 15 --output /dev/null "$PROD_URL"; then
        gut "Öffentlich erreichbar: $PROD_URL"
    else
        hinweis "$PROD_URL von außen nicht erreichbar (Cloudflare-Tunnel prüfen); die App selbst läuft."
    fi
    return 0
}

version_aktuell() { [ -L "$VERSIONEN/aktuell" ] && readlink -f "$VERSIONEN/aktuell"; }

# Alle abgelegten Versionen, nach Name (= Zeit) sortiert, ins Array ALLE_VERSIONEN.
versionen_lesen() {
    local k
    ALLE_VERSIONEN=()
    for k in "$VERSIONEN"/versionen/*/; do
        [ -d "$k" ] && ALLE_VERSIONEN+=("${k%/}")
    done
}

versionen_aufraeumen() {
    local aktuell i anzahl
    aktuell="$(version_aktuell)"
    versionen_lesen
    anzahl=${#ALLE_VERSIONEN[@]}
    for ((i = 0; i < anzahl - VERSIONEN_BEHALTEN; i++)); do
        [ "${ALLE_VERSIONEN[i]}" = "$aktuell" ] && continue
        rm -rf -- "${ALLE_VERSIONEN[i]}"
    done
}

# Schaltet auf eine Version um und startet neu; 0 nur wenn sie danach läuft.
version_starten() {
    ln -sfn "$1" "$VERSIONEN/aktuell.neu" && mv -T "$VERSIONEN/aktuell.neu" "$VERSIONEN/aktuell" || return 1
    produktion_neustarten && produktion_pruefen
}

befehl_deploy() {
    mkdir -p "$VERSIONEN/versionen"
    local vorher neu stand
    vorher="$(version_aktuell)"
    if [ -z "$vorher" ] && [ -f "$APP/bin/Release/net10.0/Karteikarten WebApp.dll" ]; then
        # Erste Auslieferung mit Versionen: den bisher laufenden Stand als Rückfall sichern.
        vorher="$VERSIONEN/versionen/$(date +%Y%m%d-%H%M%S)-vor-umstellung"
        cp -a "$APP/bin/Release/net10.0" "$vorher" || { schlecht "Rückfallstand konnte nicht gesichert werden."; return 1; }
        gut "Bisherigen Stand als Rückfall gesichert"
    fi

    bauen Release || { hinweis "Nichts ausgeliefert, die laufende Version bleibt."; return 1; }
    # Hält die .NET-Laufzeit der Rechenprogramme auf dem Stand des Systems. Klappt es nicht, rechnet die bisherige weiter.
    bash "$PROJEKT/deploy/boerse/dotnet_holen.sh" || hinweis "Die .NET-Laufzeit für die Rechnungen konnte nicht aktualisiert werden, die bisherige bleibt."

    stand="$(git -C "$PROJEKT" rev-parse --short HEAD 2>/dev/null || echo ohne-git)"
    if [ -n "$(git -C "$PROJEKT" status --porcelain --untracked-files=no 2>/dev/null)" ]; then
        stand="$stand-geaendert"
        hinweis "Nicht committete Änderungen werden ausgeliefert (Zurück ist trotzdem möglich)."
    fi
    neu="$VERSIONEN/versionen/$(date +%Y%m%d-%H%M%S)-$stand"
    local nr=2 basis="$neu"
    while [ -e "$neu" ] || [ -e "$neu-fehlgeschlagen" ]; do neu="$basis-$nr"; nr=$((nr + 1)); done
    rm -rf -- "$neu.teil"
    cp -a "$APP/bin/Release/net10.0" "$neu.teil" && mv -T "$neu.teil" "$neu" \
        || { schlecht "Version konnte nicht abgelegt werden."; return 1; }

    if version_starten "$neu"; then
        gut "Ausgeliefert: $(basename "$neu")"
        versionen_aufraeumen
        return 0
    fi

    schlecht "Die neue Version $(basename "$neu") läuft nicht."
    mv -T "$neu" "$neu-fehlgeschlagen" 2>/dev/null && neu="$neu-fehlgeschlagen"
    if [ -z "$vorher" ] || [ ! -d "$vorher" ]; then
        schlecht "Kein Rückfallstand vorhanden. Protokoll: journalctl --user -u blueprinthub -n 80"
        return 1
    fi
    hinweis "Automatisches Zurück auf $(basename "$vorher") …"
    if version_starten "$vorher"; then
        gut "Zurück erfolgreich: $(basename "$vorher") läuft wieder."
        schlecht "Deploy fehlgeschlagen. Fehlerhafte Version zur Analyse: $neu"
        melde "  Protokoll: journalctl --user -u blueprinthub -n 80"
        return 1
    fi
    schlecht "Auch die vorherige Version startet nicht. Protokoll: journalctl --user -u blueprinthub -n 80"
    return 1
}

# Nimmt die laufende Version von Hand zurück (z. B. wenn sie startet, aber Fehler hat).
befehl_zurueck() {
    local aktuell ziel k
    aktuell="$(version_aktuell)"
    [ -n "$aktuell" ] || abbruch "Noch keine ausgelieferten Versionen (erst einmal deployen)."
    local i
    versionen_lesen
    for ((i = ${#ALLE_VERSIONEN[@]} - 1; i >= 0; i--)); do
        k="${ALLE_VERSIONEN[i]}"
        [[ "$k" < "$aktuell" ]] || continue
        [[ "$k" == *-fehlgeschlagen ]] && continue
        ziel="$k"; break
    done
    [ -n "${ziel:-}" ] || abbruch "Keine ältere Version vorhanden."
    hinweis "Zurück von $(basename "$aktuell") auf $(basename "$ziel") …"
    if version_starten "$ziel"; then
        gut "$(basename "$ziel") läuft."
        return 0
    fi
    schlecht "$(basename "$ziel") startet nicht; zurück auf $(basename "$aktuell") …"
    version_starten "$aktuell"
    return 1
}

befehl_versionen() {
    local aktuell k
    aktuell="$(version_aktuell)"
    [ -d "$VERSIONEN/versionen" ] || { melde "Noch keine ausgelieferten Versionen."; return 0; }
    versionen_lesen
    for k in "${ALLE_VERSIONEN[@]}"; do
        if [ "$k" = "$aktuell" ]; then gut "$(basename "$k")  ← läuft"; else melde "  $(basename "$k")"; fi
    done
}

befehl_status() {
    local pid
    if pid="$(server_pid)"; then
        gut "Testserver: PID $pid auf http://127.0.0.1:$PORT"
    else
        melde "Testserver: aus"
    fi
    if pid="$(prod_pid)"; then
        gut "Produktion:  PID $pid auf http://127.0.0.1:$PROD_PORT ($PROD_URL)"
    else
        melde "Produktion:  aus"
    fi
    melde "Protokolle:  $LAUF"
    if [ -d "$LAUF" ]; then
        ls -1t "$LAUF" 2>/dev/null | head -8 | sed 's/^/  /'
    fi
    return 0
}

befehl_hilfe() {
    cat <<'ENDE'
BlueprintHub – Werkzeugkiste

  bauen [Debug|Release]   Übersetzen; nur Fehler werden ausgegeben
  start [--behalten]      Testserver auf Port 5311 (frische Datenbank)
  stop                    Testserver beenden
  status                  Was läuft gerade, wo liegen die Protokolle
  test [Namen...]         Tests ausführen (Server muss laufen)
  pruefen [Namen...]      bauen + start + test + stop in einem Durchlauf
  deploy                  Release bauen, Produktion neu starten, prüfen;
                          startet die neue Version nicht, automatisch zurück
  zurueck                 laufende Version von Hand auf die vorherige zurücknehmen
  versionen               ausgelieferte Versionen anzeigen
  backup                  Vollsicherung auf den USB-Stick
  hashes                  CSP-Hashes des Taschenrechners neu setzen
                          (nötig nach jeder Änderung an dessen Inline-Skripten)

Namen und Gruppen für test/pruefen:
  standard   navigation gastkarten notizen rechner gluecksrad   (Vorgabe)
  spiele     spiele-regression boerse
  python     py:startskripte_test py:backup_usb_test py:rechner_csp_hashes py:deploy_zurueck_test py:git_abgleich_test
  alle       alle oben genannten
  Einzeln geht auch, z. B.:  bash entwicklung.sh pruefen notizen rechner

Umgebung (optional):
  BLUEPRINTHUB_LAUF       Ablage für Protokolle und Test-Datenbank
  BLUEPRINTHUB_TESTPORT   Port des Testservers (Vorgabe 5311)
  TEST_BROWSER            chromium (Vorgabe) oder firefox
ENDE
}

# ----------------------------------------------------------------- Einstieg ---

case "${1:-hilfe}" in
    bauen)   shift; bauen "${1:-Debug}" ;;
    start)   shift; server_start "$@" ;;
    stop)    server_stop ;;
    status)  befehl_status ;;
    test)    shift; mapfile -t n < <(namen_aufloesen "$@"); tests_laufen "${n[@]}" ;;
    pruefen) shift; befehl_pruefen "$@" ;;
    deploy)  befehl_deploy ;;
    zurueck) befehl_zurueck ;;
    versionen) befehl_versionen ;;
    backup)  bash "$PROJEKT/backup-usb.sh" --voll ;;
    hashes)  python3 "$PROJEKT/Tests/rechner_csp_hashes.py" --setzen ;;
    hilfe|--help|-h) befehl_hilfe ;;
    *) schlecht "Unbekannter Befehl: $1"; echo; befehl_hilfe; exit 1 ;;
esac
