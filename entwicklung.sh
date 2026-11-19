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

PROJEKT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP="$PROJEKT/Karteikarten WebApp"
DLL="bin/Debug/net10.0/Karteikarten WebApp.dll"
LAUF="${BLUEPRINTHUB_LAUF:-/tmp/blueprinthub-dev}"
PORT="${BLUEPRINTHUB_TESTPORT:-5311}"
PROD_PORT=5000
PROD_URL="https://blueprinthub.org/"
TEST_DB="$LAUF/test.db"
SERVER_LOG="$LAUF/testserver.log"

# Testgruppen. "standard" läuft bei "pruefen" ohne weitere Angabe.
GRUPPE_STANDARD=(navigation gastkarten notizen rechner)
GRUPPE_SPIELE=(spiele-regression openttd openttd.lobby openttd.multiplayer)
GRUPPE_PYTHON=(py:startskripte_test py:backup_usb_test py:rechner_csp_hashes)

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
    for k in $(ls -dt "$HOME"/.copilot/session-state/*/files/browser-tools/node_modules 2>/dev/null) \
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
    local k
    for k in "${CHROMIUM_PATH:-}" /usr/bin/chromium /usr/bin/chromium-browser /usr/bin/google-chrome-stable; do
        [ -n "$k" ] && [ -x "$k" ] && { printf '%s' "$k"; return 0; }
    done
    return 1
}

# ------------------------------------------------------------------- Bauen ---

bauen() {
    local konfig="${1:-Debug}"
    local protokoll="$LAUF/build-$konfig.log"
    mkdir -p "$LAUF"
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
    [ "$frisch" -eq 1 ] && rm -f "$TEST_DB" "$TEST_DB"-shm "$TEST_DB"-wal

    # Wichtig: Port per Kommandozeile (schlägt appsettings), contentRoot aufs
    # Projekt (sonst fehlt wwwroot), Ausgabe in Datei (eine Pipe killt den Server).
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
    CP="$(chromium_pfad)" || abbruch "Chromium nicht gefunden. CHROMIUM_PATH setzen."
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

befehl_deploy() {
    bauen Release || return 1

    # Laufende OpenTTD-Mehrspielerräume gehen beim Neustart verloren.
    local raeume
    raeume="$(curl --noproxy '*' --silent --max-time 3 \
              "http://127.0.0.1:$PROD_PORT/spiele/openttd/raeume" 2>/dev/null \
              | grep -o '"id"' | wc -l)"
    [ "${raeume:-0}" -gt 0 ] && hinweis "$raeume offene OpenTTD-Räume gehen beim Neustart verloren."

    local pid
    if systemctl --user is-active --quiet blueprinthub 2>/dev/null; then
        # Dauerbetrieb über den Benutzerdienst (deploy/server/autostart.sh).
        systemctl --user restart blueprinthub \
            || { schlecht "Neustart von blueprinthub.service fehlgeschlagen."; return 1; }
        gut "Produktion über blueprinthub.service neu gestartet"
    elif pid="$(prod_pid)"; then
        # Kette: konsole -> start-kartei-app.sh -> start-produktion.sh -> dotnet.
        # Das Startskript hält einen flock; der Neustart klappt erst, wenn es
        # wirklich beendet ist und Port 5000 wieder frei ist.
        local eltern
        eltern="$(ps -o ppid= -p "$pid" 2>/dev/null | tr -d ' ')"
        kill -TERM "$pid" 2>/dev/null
        if [ -n "$eltern" ] && [ "$eltern" != "1" ]; then
            kill -TERM "$eltern" 2>/dev/null
        fi
        local i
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
    if systemctl --user is-active --quiet blueprinthub 2>/dev/null; then
        :
    elif [ -f "$verknuepfung" ] && command -v kioclient >/dev/null 2>&1; then
        kioclient exec "file://$verknuepfung" >/dev/null 2>&1 &
        disown 2>/dev/null || true
    else
        hinweis "Desktop-Verknüpfung fehlt – bitte im Terminal starten: bash start-kartei-app.sh"
        return 1
    fi

    local i
    for ((i = 0; i < 90; i++)); do
        if curl --noproxy '*' --silent --fail --max-time 2 --output /dev/null \
             "http://127.0.0.1:$PROD_PORT/"; then
            if curl --silent --fail --location --max-time 15 --output /dev/null "$PROD_URL"; then
                gut "Produktion läuft wieder: $PROD_URL"
                return 0
            fi
        fi
        sleep 1
    done
    schlecht "Produktion wurde nicht rechtzeitig erreichbar."
    return 1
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
  deploy                  Release bauen, Produktion neu starten, Smoke-Test
  backup                  Vollsicherung auf den USB-Stick
  hashes                  CSP-Hashes des Taschenrechners neu setzen
                          (nötig nach jeder Änderung an dessen Inline-Skripten)

Namen und Gruppen für test/pruefen:
  standard   navigation gastkarten notizen rechner      (Vorgabe)
  spiele     spiele-regression openttd openttd.lobby openttd.multiplayer
  python     py:startskripte_test py:backup_usb_test py:rechner_csp_hashes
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
    backup)  bash "$PROJEKT/backup-usb.sh" --voll ;;
    hashes)  python3 "$PROJEKT/Tests/rechner_csp_hashes.py" --setzen ;;
    hilfe|--help|-h) befehl_hilfe ;;
    *) schlecht "Unbekannter Befehl: $1"; echo; befehl_hilfe; exit 1 ;;
esac
