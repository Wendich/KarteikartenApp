#!/usr/bin/env bash
# Richtet den Autostart von BlueprintHub auf dem Ubuntu-Server ein.
#
# Aufruf im eigenen Terminal:
#   sudo bash ~/KI-Ordner/Karteikarten\ App/deploy/server/autostart.sh
#
# Danach starten WebApp und Cloudflare-Tunnel beim Hochfahren von selbst,
# auch ohne Anmeldung. Beides läuft als Benutzerdienst, damit der Start aus
# dem Terminal und der Start durch systemd dieselbe Einzelinstanz-Sperre in
# $XDG_RUNTIME_DIR benutzen; sonst liefen zwei Instanzen gleichzeitig.
#
# Die Domain wird über den Cloudflare-Tunnel bedient, nicht über eine
# Portweiterleitung des Routers. Caddy wird deshalb abgeschaltet: es käme
# ohne Weiterleitung ohnehin an kein Zertifikat und würde nur erfolglose
# ACME-Anfragen erzeugen.
#
# Wiederholte Ausführung ist unschädlich.
set -Eeuo pipefail

# Knoten 1 (CPUs 48-95,144-191) bleibt dem Sprachmodell vorbehalten.
CPUS="0-47,96-143"
TUNNEL_DEB="https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-linux-amd64.deb"

[ "$(id -u)" -eq 0 ] || { echo "Bitte mit sudo ausführen." >&2; exit 1; }
benutzer="${SUDO_USER:-}"
[ -n "$benutzer" ] && [ "$benutzer" != root ] \
    || { echo "Bitte als normaler Benutzer mit sudo ausführen." >&2; exit 1; }
uid="$(id -u "$benutzer")"
heim="$(getent passwd "$benutzer" | cut -d: -f6)"
projekt="$heim/KI-Ordner/Karteikarten App"
start="$projekt/start-server.sh"
[ -x "$start" ] || { echo "Startskript fehlt oder ist nicht ausführbar: $start" >&2; exit 1; }

meldung() { printf '\n=== %s ===\n' "$1"; }
als_benutzer() {
    sudo -u "$benutzer" XDG_RUNTIME_DIR="/run/user/$uid" "$@"
}

meldung "cloudflared"
if command -v cloudflared >/dev/null 2>&1; then
    echo "Bereits vorhanden: $(cloudflared --version 2>&1 | head -1)"
else
    # cloudflared liegt nicht in den Ubuntu-Quellen; offizielles Paket von Cloudflare.
    paket="$(mktemp --suffix=.deb)"
    trap 'rm -f "$paket"' EXIT
    curl --fail --silent --show-error --location --proto '=https' --tlsv1.2 \
        --output "$paket" "$TUNNEL_DEB"
    apt-get install -y -qq "$paket"
    rm -f "$paket"
    trap - EXIT
    echo "Installiert: $(cloudflared --version 2>&1 | head -1)"
fi

meldung "Tunnel-Zugangsdaten"
tunnelordner="$heim/.cloudflared"
konfig="$tunnelordner/config.yml"
[ -f "$konfig" ] || {
    echo "Die Tunnel-Konfiguration fehlt: $konfig" >&2
    echo "Sie muss vom alten Rechner übernommen werden (Ordner ~/.cloudflared)." >&2
    exit 1
}
chown -R "$benutzer:$benutzer" "$tunnelordner"
chmod 700 "$tunnelordner"

tunnelname="$(awk -F: '$1=="tunnel"{gsub(/[ \t"'"'"']/,"",$2); print $2}' "$konfig" | tail -1)"
[ -n "$tunnelname" ] || { echo "In $konfig fehlt der Eintrag 'tunnel'." >&2; exit 1; }
zugangsdatei="$(awk -F: '$1=="credentials-file"{sub(/^[^:]*:[ \t]*/,""); gsub(/^[ \t"'"'"']+|[ \t"'"'"']+$/,""); print}' "$konfig" | tail -1)"
if [ ! -f "$zugangsdatei" ] && [ -f "$tunnelordner/$tunnelname.json" ]; then
    # Nach dem Umzug zeigt der Pfad noch auf das Heimverzeichnis des alten Rechners.
    echo "Pfad der Zugangsdatei wird auf diesen Rechner angepasst."
    sed -i "s|^credentials-file:.*|credentials-file: $tunnelordner/$tunnelname.json|" "$konfig"
    zugangsdatei="$tunnelordner/$tunnelname.json"
fi
[ -f "$zugangsdatei" ] || { echo "Zugangsdatei des Tunnels fehlt: $zugangsdatei" >&2; exit 1; }
chmod 600 "$zugangsdatei"
echo "Tunnel: $tunnelname"
echo "Zugangsdatei: $zugangsdatei"

meldung "Benutzerdienste"
dienste="$heim/.config/systemd/user"
install -d -o "$benutzer" -g "$benutzer" -m 0755 "$heim/.config" "$heim/.config/systemd" "$dienste"

cat > "$dienste/blueprinthub-tunnel.service" <<DIENST
[Unit]
Description=Cloudflare Tunnel für blueprinthub.org
Documentation=file://$projekt/BACKUP.md
After=network-online.target

[Service]
Type=exec
ExecStart=/usr/bin/taskset --cpu-list $CPUS /usr/bin/cloudflared tunnel --config $konfig run $tunnelname
Restart=always
RestartSec=5

[Install]
WantedBy=default.target
DIENST

cat > "$dienste/blueprinthub.service" <<DIENST
[Unit]
Description=BlueprintHub WebApp (Produktion, blueprinthub.org)
Documentation=file://$projekt/BACKUP.md
After=network-online.target blueprinthub-tunnel.service
Wants=blueprinthub-tunnel.service

[Service]
Type=exec
WorkingDirectory=$projekt
ExecStart=/bin/bash "$start"
Restart=on-failure
RestartSec=10
# Das Startskript beendet App und Sicherungsschleife selbst geordnet;
# erst nach Ablauf der Frist greift systemd durch.
KillMode=mixed
TimeoutStopSec=60

[Install]
WantedBy=default.target
DIENST

chown "$benutzer:$benutzer" "$dienste/blueprinthub.service" "$dienste/blueprinthub-tunnel.service"
chmod 0644 "$dienste/blueprinthub.service" "$dienste/blueprinthub-tunnel.service"
echo "Angelegt: blueprinthub.service, blueprinthub-tunnel.service"

meldung "Start ohne Anmeldung"
loginctl enable-linger "$benutzer"
for _ in $(seq 1 50); do
    [ -d "/run/user/$uid" ] && break
    sleep 0.2
done
[ -d "/run/user/$uid" ] || { echo "Laufzeitverzeichnis /run/user/$uid fehlt weiterhin." >&2; exit 1; }
echo "Linger aktiv: Dienste starten beim Hochfahren."

meldung "Caddy abschalten"
# Die Domain läuft über den Tunnel. Ein paralleler Caddy würde nur
# erfolglose Zertifikatsanfragen stellen und Sperrgrenzen bei Let's Encrypt erreichen.
systemctl disable --now caddy.service 2>/dev/null || true
echo "Caddy ist gestoppt und aus dem Autostart genommen."

meldung "Dienste einschalten"
als_benutzer systemctl --user daemon-reload
als_benutzer systemctl --user enable blueprinthub-tunnel.service blueprinthub.service
als_benutzer systemctl --user restart blueprinthub-tunnel.service

if curl --noproxy '*' --silent --max-time 3 --output /dev/null http://127.0.0.1:5000/; then
    # Die Einzelinstanz-Sperre würde den Dienst sonst in eine Neustartschleife schicken.
    echo "Die App läuft bereits in einem Terminal; der Dienst wird nicht zusätzlich gestartet."
    echo "Dort Strg+C drücken, danach:  systemctl --user start blueprinthub"
else
    als_benutzer systemctl --user start blueprinthub.service
    echo "WebApp als Dienst gestartet."
fi

meldung "Fertig"
echo "Steuerung künftig ohne sudo, als $benutzer:"
echo "  systemctl --user status  blueprinthub"
echo "  systemctl --user restart blueprinthub"
echo "  systemctl --user stop    blueprinthub"
echo "  journalctl --user -u blueprinthub -f"
echo
echo "Wichtig: Der Tunnel darf nur auf EINEM Rechner laufen."
echo "Auf dem alten PC deshalb abschalten:"
echo "  sudo systemctl disable --now blueprinthub-tunnel"
