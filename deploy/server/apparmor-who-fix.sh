#!/usr/bin/env bash
# Repariert das AppArmor-Profil von "who" auf dem Ubuntu-Server.
#
# Problem: Ubuntu liefert "who" seit Kurzem aus dem Paket coreutils-from-uutils
# (Rust-Neufassung). Das mitgelieferte Profil /etc/apparmor.d/who erlaubt kein
# Lesen von /etc/passwd und /etc/nsswitch.conf. Folgen:
#   * "who" und "w" zeigen die Benutzernummer (1000) statt des Namens
#   * bei jeder Anmeldung landen mehrere "apparmor=DENIED"-Zeilen im Protokoll
#   * ausserdem fehlt die Leseerlaubnis fuer Greeter-Sitzungen (/run/systemd/sessions/cN)
#
# Die Reparatur haengt sich an die vom Profil vorgesehene Stelle
# "include if exists <local/who>" an - die Originaldatei bleibt unberuehrt und
# wird von Paketaktualisierungen weiterhin gepflegt.
#
# Aufruf:  sudo bash deploy/server/apparmor-who-fix.sh

set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
    echo "Bitte mit sudo starten:  sudo bash $0" >&2
    exit 1
fi

ZIEL=/etc/apparmor.d/local/who

if [ ! -f /etc/apparmor.d/who ]; then
    echo "Kein Profil /etc/apparmor.d/who vorhanden - nichts zu tun."
    exit 0
fi

echo "==> Schreibe $ZIEL"
mkdir -p /etc/apparmor.d/local
cat > "$ZIEL" <<'PROFIL'
# Zusatz zum Profil "who" (siehe deploy/server/apparmor-who-fix.sh).
#
# nameservice-strict erlaubt das Aufloesen von Benutzernummern zu Namen
# (/etc/passwd, /etc/group, /etc/nsswitch.conf). Bewusst die "strict"-Fassung:
# sie gewaehrt - anders als <abstractions/nameservice> - keinen Netzwerkzugriff.
include <abstractions/nameservice-strict>

# Sitzungen des Anmeldebildschirms heissen c1, c2, ... Das Originalprofil
# erlaubt nur rein numerische Namen (@{int}).
/run/systemd/sessions/c@{int} r,
PROFIL
chmod 644 "$ZIEL"

echo "==> Profil neu laden"
apparmor_parser -r /etc/apparmor.d/who

echo "==> Gegenprobe"
ERWARTET=$(getent passwd 1000 | cut -d: -f1)
AUSGABE=$(who 2>/dev/null || true)
echo "$AUSGABE" | sed 's/^/    /'

if [ -n "$ERWARTET" ] && echo "$AUSGABE" | grep -q "$ERWARTET"; then
    echo "==> OK: who zeigt den Benutzernamen '$ERWARTET'."
elif [ -z "$AUSGABE" ]; then
    echo "==> Hinweis: niemand angemeldet, Anzeige nicht pruefbar."
else
    echo "==> WARNUNG: who zeigt weiterhin keinen Namen. Bitte melden." >&2
    exit 1
fi

echo
echo "Fertig. Neue Ablehnungen pruefen mit:"
echo "    journalctl -k --since '1 minute ago' | grep apparmor"
