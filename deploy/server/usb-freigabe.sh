#!/usr/bin/env bash
# Erlaubt dem Sicherungsbenutzer, genau den BlueprintHub-Sicherungsstick
# einzuhängen – auch aus einer SSH-Sitzung ohne lokalen Sitzplatz.
# Ohne diese Regel verweigert polkit auf einem Server ohne Desktop
# "udisksctl mount", das backup-usb.sh bei Bedarf aufruft.
#
# Aufruf im eigenen Terminal:  sudo bash ~/blueprinthub-usb-freigabe.sh
# Wiederholte Ausführung ist unschädlich.
set -Eeuo pipefail

LABEL="D-LIVE 13_7"
REGEL=/etc/polkit-1/rules.d/50-blueprinthub-sicherungsstick.rules

[ "$(id -u)" -eq 0 ] || { echo "Bitte mit sudo ausführen." >&2; exit 1; }
benutzer="${SUDO_USER:-}"
[ -n "$benutzer" ] && [ "$benutzer" != root ] \
    || { echo "Bitte als normaler Benutzer mit sudo ausführen." >&2; exit 1; }

install -d -m 0755 /etc/polkit-1/rules.d
umask 022
cat > "$REGEL" <<REGELINHALT
// BlueprintHub: nur der Sicherungsbenutzer, nur die Einhängeaktionen und
// nur der Datenträger mit genau diesem Namen. Alles andere bleibt unberührt.
polkit.addRule(function (action, subject) {
    var aktionen = [
        "org.freedesktop.udisks2.filesystem-mount",
        "org.freedesktop.udisks2.filesystem-mount-other-seat"
    ];
    if (subject.user !== "$benutzer") { return polkit.Result.NOT_HANDLED; }
    if (aktionen.indexOf(action.id) === -1) { return polkit.Result.NOT_HANDLED; }
    if (action.lookup("id.label") !== "$LABEL") { return polkit.Result.NOT_HANDLED; }
    return polkit.Result.YES;
});
REGELINHALT
chown root:root "$REGEL"
chmod 0644 "$REGEL"

systemctl try-restart polkit.service >/dev/null 2>&1 || true

echo "Regel geschrieben: $REGEL"
echo "Freigegeben: Einhängen des Datenträgers \"$LABEL\" durch $benutzer."
echo "Nicht freigegeben: andere Datenträger, andere Benutzer, andere Aktionen."
