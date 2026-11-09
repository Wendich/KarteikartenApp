#!/usr/bin/env bash
# Richtet eine schlanke Oberfläche (XFCE), Firefox und die Konsolenmaus ein.
#
# Aufruf im eigenen Terminal:
#   sudo bash ~/KI-Ordner/Karteikarten\ App/deploy/server/desktop.sh
#
# Zwei Dinge sind hier besonders zu beachten:
#
# 1. Die Maschine hat zwei Grafikkarten. Der Monitor hängt an der ASPEED-
#    Servergrafik (card0, Treiber "ast"); an der Radeon VII (card1) ist nichts
#    angeschlossen. Die Radeon gehört dem Sprachmodell und belegt rund 14 der
#    16 GiB VRAM. Würde X sie zusätzlich als Ausgabegerät einbinden, ginge
#    VRAM verloren und das Modell könnte beim Laden scheitern. Deshalb wird X
#    fest auf die ASPEED gebunden und das automatische Hinzufügen weiterer
#    Grafikkarten abgeschaltet.
#
# 2. Die Oberfläche läuft auf Knoten 0 (CPUs 0-47,96-143), genau wie
#    BlueprintHub. Knoten 1 bleibt dem Sprachmodell vorbehalten. Durchgesetzt
#    wird das über CPUAffinity am Anmeldedienst; alles, was aus der Sitzung
#    gestartet wird – auch Firefox –, erbt die Bindung.
#
# gpm gibt es obendrauf: Damit lässt sich schon in der reinen Textkonsole mit
# der Maus markieren (linke Taste) und mit der mittleren Taste einfügen –
# ganz ohne Oberfläche.
#
# Wiederholte Ausführung ist unschädlich.
set -Eeuo pipefail

# Knoten 0; Knoten 1 (48-95,144-191) gehört dem Sprachmodell.
CPUS="0-47,96-143"
# Busadresse der ASPEED-Servergrafik: 62:00.0 hexadezimal = 98 dezimal.
ASPEED_BUSID="PCI:98:0:0"
PAKETE="xfce4 xfce4-terminal lightdm lightdm-gtk-greeter gpm firefox xclip dbus-x11"

[ "$(id -u)" -eq 0 ] || { echo "Bitte mit sudo ausführen." >&2; exit 1; }
benutzer="${SUDO_USER:-}"
[ -n "$benutzer" ] && [ "$benutzer" != root ] \
    || { echo "Bitte als normaler Benutzer mit sudo ausführen." >&2; exit 1; }

meldung() { printf '\n=== %s ===\n' "$1"; }

meldung "Sicherheitsprüfung: hängt wirklich nichts an der Radeon?"
for ausgang in /sys/class/drm/card1-*/status; do
    [ -e "$ausgang" ] || continue
    if [ "$(cat "$ausgang")" = connected ]; then
        echo "An $(basename "$(dirname "$ausgang")") hängt ein Monitor." >&2
        echo "Dieses Skript geht davon aus, dass die Radeon VII allein dem" >&2
        echo "Sprachmodell gehört. Bitte den Monitor an die Servergrafik stecken." >&2
        exit 1
    fi
done
echo "In Ordnung – an der Radeon VII hängt kein Monitor."

meldung "Pakete"
export DEBIAN_FRONTEND=noninteractive
apt-get update
# shellcheck disable=SC2086
apt-get install -y $PAKETE

meldung "X fest auf die Servergrafik binden"
mkdir -p /etc/X11/xorg.conf.d
cat >/etc/X11/xorg.conf.d/10-servergrafik.conf <<EOF
# Erzeugt von deploy/server/desktop.sh – nicht von Hand ändern.
#
# X darf ausschliesslich die ASPEED-Servergrafik benutzen. Die Radeon VII
# gehoert dem Sprachmodell; jedes von X dort belegte Megabyte VRAM fehlt dem
# Modell beim Laden.
Section "ServerFlags"
    Option "AutoAddGPU" "off"
EndSection

Section "Device"
    Identifier "Servergrafik"
    Driver     "modesetting"
    BusID      "$ASPEED_BUSID"
EndSection

Section "Screen"
    Identifier "Bildschirm"
    Device     "Servergrafik"
EndSection
EOF
echo "Geschrieben: /etc/X11/xorg.conf.d/10-servergrafik.conf"

meldung "Konsolenmaus (gpm)"
cat >/etc/gpm.conf <<'EOF'
# Erzeugt von deploy/server/desktop.sh.
# Markieren mit der linken Taste, Einfuegen mit der mittleren.
device=/dev/input/mice
responsiveness=
repeat_type=none
type=exps2
append=""
EOF

meldung "CPU-Grenze auf Knoten 0"
for dienst in lightdm gpm; do
    mkdir -p "/etc/systemd/system/$dienst.service.d"
    cat >"/etc/systemd/system/$dienst.service.d/cpu-knoten0.conf" <<EOF
# Erzeugt von deploy/server/desktop.sh.
# Knoten 1 bleibt dem Sprachmodell vorbehalten.
[Service]
CPUAffinity=$CPUS
EOF
    echo "  $dienst -> CPUs $CPUS"
done
systemctl daemon-reload

meldung "Dienste starten"
systemctl enable --now gpm
systemctl set-default graphical.target >/dev/null
systemctl enable lightdm
systemctl restart lightdm

meldung "Prüfung"
sleep 5
printf '  %-22s %s\n' "gpm" "$(systemctl is-active gpm)"
printf '  %-22s %s\n' "lightdm" "$(systemctl is-active lightdm)"
printf '  %-22s %s\n' "Standardziel" "$(systemctl get-default)"
if pgrep -x Xorg >/dev/null 2>&1; then
    xpid="$(pgrep -x Xorg | head -1)"
    echo "  Xorg läuft (PID $xpid)"
    echo "  Xorg-CPUs: $(taskset -cp "$xpid" 2>/dev/null | sed 's/.*list: //')"
    benutzte_karte="$(grep -m1 -oE 'using drv|Output VGA-1|ast' /var/log/Xorg.0.log 2>/dev/null || true)"
    [ -n "$benutzte_karte" ] && echo "  X benutzt die Servergrafik."
else
    echo "  ACHTUNG: Xorg läuft nicht. Die Textkonsolen (Strg+Alt+F1 bis F6)"
    echo "  funktionieren weiterhin. Letzte Zeilen des X-Protokolls:"
    for log in /var/log/Xorg.0.log "/home/$benutzer/.local/share/xorg/Xorg.0.log"; do
        [ -r "$log" ] && { echo "  --- $log ---"; tail -15 "$log" | sed 's/^/    /'; break; }
    done
    echo "  Rückweg, falls die Grafikbindung schuld ist:"
    echo "    sudo rm /etc/X11/xorg.conf.d/10-servergrafik.conf && sudo systemctl restart lightdm"
fi
vram="$(awk '{printf "%.2f GiB", $1/1073741824}' /sys/class/drm/card1/device/mem_info_vram_used 2>/dev/null)"
echo "  VRAM der Radeon VII: ${vram:-unbekannt} (sollte unverändert beim Sprachmodell liegen)"
echo
echo "Auf dem Monitor erscheint jetzt die Anmeldung. Nach dem Anmelden:"
echo "  - Terminal: Markieren kopiert sofort, Einfügen mit der mittleren Maustaste"
echo "  - Firefox liegt im Startmenü"
