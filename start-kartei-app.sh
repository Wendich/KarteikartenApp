#!/usr/bin/env bash
# Beide Desktop-Verknüpfungen starten die App im sichtbaren Terminal.
set -eu

url="https://blueprinthub.org/"
for befehl in systemctl curl; do
    command -v "$befehl" >/dev/null 2>&1 || {
        printf 'Benötigter Befehl fehlt: %s\n' "$befehl" >&2
        exit 1
    }
done

if ! systemctl is-active --quiet caddy.service; then
    printf 'Caddy ist beendet und wird für %s benötigt.\n' "$url"
    if [ ! -t 0 ]; then
        printf 'Bitte einmal im Terminal ausführen: sudo systemctl start caddy\n' >&2
        exit 1
    fi
    printf 'Zum Starten von Caddy werden jetzt Administratorrechte angefordert.\n'
    sudo systemctl start caddy.service
fi

projekt="$(cd "$(dirname "$0")" && pwd)"
exec /bin/bash "$projekt/start-produktion.sh" --browser
