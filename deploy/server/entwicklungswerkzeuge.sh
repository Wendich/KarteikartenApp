#!/usr/bin/env bash
# Visual Studio Code auf dem Ubuntu-Server einrichten.
#
# Warum ein Skript und nicht einfach "apt install code": VS Code liegt nicht in
# den Ubuntu-Quellen. Es braucht Microsofts Paketquelle samt Signaturschluessel.
# Der Umweg lohnt sich, weil das Paket dann ueber "apt upgrade" automatisch
# Sicherheitsaktualisierungen bekommt - anders als ein entpacktes Archiv.
#
# Die Erweiterung "Continue" und ihre Anbindung an das eigene Sprachmodell
# richtet NICHT dieses Skript ein, sondern der normale Benutzer danach
# (Erweiterungen gehoeren nicht root).
#
# Aufruf:  sudo bash deploy/server/entwicklungswerkzeuge.sh
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
    echo "Bitte mit sudo starten:  sudo bash $0" >&2
    exit 1
fi

# Knoten 0: Auf Knoten 1 rechnet das Sprachmodell, das wollen wir nicht stoeren.
KNOTEN0="0-47,96-143"
if ! taskset -c "$KNOTEN0" true 2>/dev/null; then
    echo "WARNUNG: CPU-Liste $KNOTEN0 passt nicht zu dieser Maschine, binde nicht." >&2
    KNOTEN0=""
fi
lauf() {
    if [ -n "$KNOTEN0" ]; then taskset -c "$KNOTEN0" "$@"; else "$@"; fi
}

echo "==> Voraussetzungen"
lauf apt-get update -qq
lauf apt-get install -y -qq wget gpg apt-transport-https

echo "==> Signaturschluessel von Microsoft hinterlegen"
# Der Schluessel kommt entpanzert (dearmor) in den eigenen Keyring-Ordner und
# wird unten ausdruecklich nur fuer diese eine Quelle zugelassen.
install -d -m 755 /usr/share/keyrings
wget -qO- https://packages.microsoft.com/keys/microsoft.asc \
    | gpg --dearmor --yes -o /usr/share/keyrings/microsoft.gpg
chmod 644 /usr/share/keyrings/microsoft.gpg

echo "==> Paketquelle eintragen"
cat > /etc/apt/sources.list.d/vscode.sources <<'ENDE'
Types: deb
URIs: https://packages.microsoft.com/repos/code
Suites: stable
Components: main
Architectures: amd64
Signed-By: /usr/share/keyrings/microsoft.gpg
ENDE

echo "==> VS Code installieren"
lauf apt-get update -qq
lauf apt-get install -y -qq code

echo
echo "==> Ergebnis"
code --version --no-sandbox --user-data-dir /tmp/vscode-pruefung 2>/dev/null | head -1 \
    || /usr/bin/code --version 2>/dev/null | head -1 \
    || echo "(Version liess sich als root nicht abfragen - als normaler Benutzer pruefen)"
rm -rf /tmp/vscode-pruefung

cat <<'ENDE'

Fertig. VS Code steht im XFCE-Menue unter "Entwicklung".

Naechster Schritt als NORMALER Benutzer (nicht root):
    code --install-extension Continue.continue

Die Anbindung an das eigene Sprachmodell liegt in ~/.continue/config.yaml.
ENDE
