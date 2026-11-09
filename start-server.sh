#!/usr/bin/env bash
# Startet BlueprintHub auf dem Ubuntu-Server fest auf NUMA-Knoten 0.
# Knoten 1 (CPUs 48-95,144-191) bleibt dem Sprachmodell vorbehalten.
#
# Aufruf im Server-Terminal:
#   cd ~/KI-Ordner/Karteikarten\ App && ./start-server.sh
#
# Strg+C beendet App und Sicherungsschleife wie beim Terminalstart am PC.
set -eu

projekt="$(cd "$(dirname "$0")" && pwd)"
cpus="${BLUEPRINTHUB_CPUS:-0-47,96-143}"

# Einmalig auf die erlaubten Kerne wechseln; alle Kindprozesse erben die Bindung.
if [ "${BLUEPRINTHUB_GEPINNT:-0}" != 1 ]; then
    command -v taskset >/dev/null 2>&1 \
        || { printf 'taskset fehlt; bitte util-linux installieren.\n' >&2; exit 1; }
    export BLUEPRINTHUB_GEPINNT=1
    exec taskset --cpu-list "$cpus" /bin/bash "$0" "$@"
fi

for befehl in dotnet curl flock; do
    command -v "$befehl" >/dev/null 2>&1 \
        || { printf 'Benötigter Befehl fehlt: %s\n' "$befehl" >&2; exit 1; }
done

# Ohne Laufzeitverzeichnis greift die Sperre in start-produktion.sh nicht.
runtime="${XDG_RUNTIME_DIR:-/run/user/$(id -u)}"
if [ ! -d "$runtime" ]; then
    runtime="$HOME/.cache/blueprinthub-laufzeit"
    mkdir -p -m 700 "$runtime"
fi
export XDG_RUNTIME_DIR="$runtime"

if command -v systemctl >/dev/null 2>&1; then
    if systemctl --user is-active --quiet blueprinthub-tunnel.service 2>/dev/null; then
        printf 'Cloudflare-Tunnel läuft; blueprinthub.org wird bedient.\n'
    else
        printf 'Hinweis: Der Cloudflare-Tunnel ist nicht aktiv. Die App ist dann nur unter 127.0.0.1:5000 erreichbar.\n'
        printf 'Bei Bedarf: systemctl --user start blueprinthub-tunnel\n'
    fi
fi

printf 'BlueprintHub startet auf den CPUs %s. Zum Beenden Strg+C drücken.\n' "$cpus"
exec /bin/bash "$projekt/start-produktion.sh"
