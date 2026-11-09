#!/usr/bin/env bash
# Einmalige Server-Einrichtung für BlueprintHub auf Ubuntu 26.04.
# Aufruf im eigenen Terminal:  sudo bash ~/blueprinthub-server-setup.sh
#
# Installiert .NET 10, Caddy (>= 2.7 wegen "default_bind") und den geprüften
# Umami-Exporter, begrenzt die Dienste auf NUMA-Knoten 0 und legt eine an den
# Server angepasste Caddy-Konfiguration ab. Caddy bleibt bewusst GESTOPPT,
# solange die Portweiterleitung des Routers noch auf den alten PC zeigt.
# Wiederholte Ausführung ist unschädlich.
set -Eeuo pipefail

# Der gesamte Lauf bleibt auf NUMA-Knoten 0; Knoten 1 gehört dem Sprachmodell.
CPUS="0-47,96-143"
LAN_IP="192.168.0.31"

if [ "${BLUEPRINTHUB_GEPINNT:-0}" != 1 ]; then
    export BLUEPRINTHUB_GEPINNT=1
    exec taskset --cpu-list "$CPUS" /bin/bash "$0" "$@"
fi

[ "$(id -u)" -eq 0 ] || { echo "Bitte mit sudo ausführen." >&2; exit 1; }
benutzer="${SUDO_USER:-}"
[ -n "$benutzer" ] && [ "$benutzer" != root ] \
    || { echo "Bitte als normaler Benutzer mit sudo ausführen." >&2; exit 1; }
heim="$(getent passwd "$benutzer" | cut -d: -f6)"
projekt="$heim/KI-Ordner/Karteikarten App"
[ -d "$projekt" ] || { echo "Projektordner fehlt: $projekt" >&2; exit 1; }

export DEBIAN_FRONTEND=noninteractive
meldung() { printf '\n=== %s ===\n' "$1"; }

meldung "Paketlisten aktualisieren"
apt-get update -qq

meldung ".NET 10 SDK"
if command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
    echo "Bereits vorhanden: $(dotnet --version)"
else
    apt-get install -y -qq dotnet-sdk-10.0
    echo "Installiert: $(dotnet --version)"
fi

meldung "Hilfsprogramme"
apt-get install -y -qq sqlite3 rsync gnupg tar util-linux curl ca-certificates >/dev/null
echo "sqlite3, rsync, gnupg, tar, util-linux, curl vorhanden."

meldung "Caddy (offizielles Repository, mindestens 2.7 wegen default_bind)"
caddy_ok=0
if command -v caddy >/dev/null 2>&1; then
    roh="$(caddy version | head -1 | sed -E 's/^v?([0-9]+)\.([0-9]+).*/\1 \2/')"
    haupt="${roh%% *}"; neben="${roh##* }"
    if [ "$haupt" -gt 2 ] 2>/dev/null || { [ "$haupt" -eq 2 ] && [ "$neben" -ge 7 ]; } 2>/dev/null; then
        caddy_ok=1
    fi
fi
if [ "$caddy_ok" -eq 1 ]; then
    echo "Bereits vorhanden: $(caddy version | head -1)"
else
    apt-get install -y -qq debian-keyring debian-archive-keyring apt-transport-https >/dev/null
    schluessel=/usr/share/keyrings/caddy-stable-archive-keyring.gpg
    curl --fail --silent --show-error --location --proto '=https' --tlsv1.2 \
        'https://dl.cloudsmith.io/public/caddy/stable/gpg.key' \
        | gpg --dearmor --yes --output "$schluessel"
    chmod 0644 "$schluessel"
    printf 'deb [signed-by=%s] https://dl.cloudsmith.io/public/caddy/stable/deb/debian any-version main\n' \
        "$schluessel" > /etc/apt/sources.list.d/caddy-stable.list
    apt-get update -qq
    apt-get install -y -qq caddy
    echo "Installiert: $(caddy version | head -1)"
fi
# Kein ACME-Versuch, solange der Router die Domain noch auf den alten PC leitet.
systemctl stop caddy.service 2>/dev/null || true
systemctl disable caddy.service 2>/dev/null || true
echo "Caddy ist installiert, aber gestoppt und nicht im Autostart."

meldung "Caddy-Konfiguration für diesen Server"
install -d -m 0755 /etc/caddy
if [ -f /etc/caddy/Caddyfile ] && ! grep -q 'BlueprintHub-Server' /etc/caddy/Caddyfile; then
    sicherung="/etc/caddy/Caddyfile.vorher-$(date +%F_%H-%M-%S)"
    cp -a /etc/caddy/Caddyfile "$sicherung"
    echo "Vorhandene Konfiguration gesichert: $sicherung"
fi
cat > /etc/caddy/Caddyfile <<CONF
# BlueprintHub-Server: fest an die LAN-Adresse gebunden.
{
	default_bind $LAN_IP
}

blueprinthub.org {
	encode zstd gzip
	reverse_proxy 127.0.0.1:5000
}

www.blueprinthub.org {
	redir https://blueprinthub.org{uri} permanent
}
CONF
chown root:root /etc/caddy/Caddyfile
chmod 0644 /etc/caddy/Caddyfile
caddy validate --config /etc/caddy/Caddyfile >/dev/null \
    && echo "Caddyfile geprüft: default_bind $LAN_IP, Weiterleitung auf 127.0.0.1:5000."

meldung "Dienste auf NUMA-Knoten 0 begrenzen"
for dienst in caddy docker containerd; do
    install -d -m 0755 "/etc/systemd/system/$dienst.service.d"
    cat > "/etc/systemd/system/$dienst.service.d/cpu-knoten0.conf" <<CONF
[Service]
# Knoten 1 (CPUs 48-95,144-191) bleibt dem Sprachmodell vorbehalten.
CPUAffinity=$CPUS
CONF
done
systemctl daemon-reload
systemctl try-restart containerd docker >/dev/null 2>&1 || true
echo "caddy, docker und containerd laufen künftig nur auf $CPUS."

meldung "Geprüfter Umami-Exporter"
python3 "$projekt/deploy/backup/umami-installieren.py"

meldung "Fertig"
echo "Nächster Schritt läuft automatisch über die SSH-Gegenstelle:"
echo "  Projekt bauen und Start auf $CPUS testen."
echo
echo "Caddy bleibt absichtlich aus. Erst wenn die Portweiterleitung 80/443"
echo "im Router auf $LAN_IP zeigt, hier einschalten:"
echo "  sudo systemctl enable --now caddy"
