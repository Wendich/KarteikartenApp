#!/bin/bash
# Baut openDAW für den Reiter „openDAW“ und legt das Ergebnis dort ab, wo die Website es
# ausliefert (Services/OpenDawDienst.cs).
#
#   bash deploy/opendaw/einrichten.sh [--neu]     --neu holt den Quelltext frisch
#
# Was passiert:
#   1. Quelltext holen (github.com/andremichelle/opendaw), Abhängigkeiten installieren
#   2. Drei kleine Änderungen am Quelltext (siehe unten), damit nichts von fremden Servern kommt
#   3. KI-Modelle (ONNX) herunterladen und mitliefern
#   4. Bauen und nach ~/.local/share/blueprinthub/opendaw/app kopieren
#   5. Quellpaket packen – openDAW steht unter AGPL-3.0, die Seite muss den Quelltext anbieten
#
# Voraussetzungen (alle ohne Root):
#   Node >= 23, npm, Rust über rustup inkl. wasm32-unknown-unknown und nightly + rust-src.
#   Ohne Rust läuft der Build durch, aber die Audio-Engine fehlt – das Skript prüft das am Ende.
set -euo pipefail

BASIS="$HOME/.local/share/blueprinthub"
QUELLE="$BASIS/opendaw-quelle/opendaw"
ZIEL="$BASIS/opendaw"
STUDIO="$QUELLE/packages/app/studio"
# Unter diesem Pfad liefert die Website openDAW aus (muss zu OpenDawDienst.AppPfad passen).
export OPENDAW_BASE="/daw/app/"

rot=$'\e[31m'; gruen=$'\e[32m'; gelb=$'\e[33m'; normal=$'\e[0m'
[ -t 1 ] || { rot=""; gruen=""; gelb=""; normal=""; }
gut()     { printf '%s✓%s %s\n' "$gruen" "$normal" "$*"; }
hinweis() { printf '%s!%s %s\n' "$gelb" "$normal" "$*"; }
weg()     { printf '%s✗%s %s\n' "$rot" "$normal" "$*"; exit 1; }

export PATH="$BASIS/node/bin:$HOME/.cargo/bin:$PATH"
# CI=true würde Vite einen Auslieferungspfad wie /main/releases/<uuid>/ setzen; dann findet
# die Seite ihre eigenen Dateien nicht mehr.
unset CI

command -v node >/dev/null || weg "Node.js fehlt (gebraucht: 23 oder neuer)."
command -v cargo >/dev/null || weg "Rust fehlt. Einrichten: curl --proto '=https' --tlsv1.2 -sSf https://sh.rustup.rs | sh"
[ "$(node -e 'console.log(process.versions.node.split(".")[0])')" -ge 23 ] || weg "Node.js ist zu alt."

# ---------------------------------------------------------------- 1. Quelltext ----
if [ "${1:-}" = "--neu" ]; then rm -rf "$QUELLE"; fi
if [ ! -d "$QUELLE/.git" ]; then
    mkdir -p "$(dirname "$QUELLE")"
    git clone --depth 1 https://github.com/andremichelle/opendaw.git "$QUELLE"
fi
cd "$QUELLE"
[ -d node_modules ] || npm install
gut "Quelltext und Abhängigkeiten da"

# ------------------------------------------- 2. Änderungen am Quelltext (idempotent) ----
# a) Auslieferungspfad frei wählbar machen: openDAW liegt bei uns unter /daw/app/, nicht unter /.
python3 - "$STUDIO/vite.config.ts" <<'PY'
import sys, pathlib
p = pathlib.Path(sys.argv[1]); t = p.read_text(encoding="utf-8")
alt = 'const base = (command === "build" && isCI) ? `/${envFolder}/releases/${uuid}/` : "/"'
neu = ('// BlueprintHub: Auslieferungspfad über OPENDAW_BASE wählbar (wir liefern unter /daw/app/ aus).\n'
       '    const base = process.env.OPENDAW_BASE\n'
       '        ?? ((command === "build" && isCI) ? `/${envFolder}/releases/${uuid}/` : "/")')
if alt in t:
    p.write_text(t.replace(alt, neu), encoding="utf-8")
    print("vite.config.ts angepasst")
else:
    print("vite.config.ts schon angepasst" if "OPENDAW_BASE" in t else "ACHTUNG: base-Zeile nicht gefunden")
PY

# b) KI-Modelle vom eigenen Server holen statt von assets.opendaw.studio.
#    Die SHA-256-Prüfung bleibt unverändert – es ist dieselbe Datei, nur von hier.
python3 - "$QUELLE/packages/lib/inference/src" <<'PY'
import sys, pathlib, re
ordner = pathlib.Path(sys.argv[1])
muster = re.compile(r'"https://assets\.opendaw\.studio/models/([^"]+)"')
geaendert = 0
for datei in (ordner / "tasks").glob("*.ts"):
    t = datei.read_text(encoding="utf-8")
    neu = muster.sub(lambda m: f'"/daw/app/models/{m.group(1)}"', t)
    if neu != t:
        datei.write_text(neu, encoding="utf-8"); geaendert += 1
# Der Test dazu prüft die alte Adresse – auf die eigene umstellen.
pruefung = ordner / "registry.test.ts"
if pruefung.exists():
    t = pruefung.read_text(encoding="utf-8")
    neu = t.replace(r'expect(url).toMatch(/^https:\/\/assets\.opendaw\.studio\/models\//)',
                    r'expect(url).toMatch(/^\/daw\/app\/models\//)')
    if neu != t:
        pruefung.write_text(neu, encoding="utf-8"); geaendert += 1
print(f"Modelladressen: {geaendert} Dateien angepasst")
PY
grep -rq '"/daw/app/models/' "$QUELLE/packages/lib/inference/src/tasks/" \
    || weg "Die Modelladressen wurden nicht umgeschrieben."
gut "Quelltext angepasst (Auslieferungspfad und Modelladressen)"

# ---------------------------------------------------------------- 3. Modelle ----
bash scripts/download-inference-models.sh || hinweis "Nicht alle Modelle konnten geholt werden."
MODELLE="$QUELLE/assets.opendaw.studio/models"
for M in htdemucs/v4 basic-pitch/v0.4.0; do
    [ -f "$MODELLE/$M/model.onnx" ] || weg "Pflichtmodell fehlt: $M/model.onnx"
done
[ -f "$MODELLE/tempo-cnn/v0/model.onnx" ] || hinweis "Tempoerkennung fehlt (TempoCNN braucht TensorFlow zum Umwandeln) – der Rest läuft."
gut "Modelle vorhanden ($(du -sh "$MODELLE" | cut -f1))"

# ---------------------------------------------------------------- 4. Bauen ----
npm run build
DIST="$STUDIO/dist"
[ -f "$DIST/index.html" ] || weg "Der Build hat keine index.html erzeugt."
if [ -d "$DIST/wasm-engine" ] && [ -n "$(ls -A "$DIST/wasm-engine" 2>/dev/null)" ]; then
    gut "WASM-Audio-Engine ist im Build"
else
    hinweis "dist/wasm-engine/ ist leer – die Audio-Engine fehlt (Rust-Werkzeugkette prüfen)."
fi

# Modelle mit ausliefern, unter genau dem Pfad, der oben eingetragen wurde.
mkdir -p "$DIST/models"
cp -r "$MODELLE/." "$DIST/models/"

rm -rf "$ZIEL/app.neu"
mkdir -p "$ZIEL"
cp -r "$DIST" "$ZIEL/app.neu"
rm -rf "$ZIEL/app.alt"
[ -d "$ZIEL/app" ] && mv "$ZIEL/app" "$ZIEL/app.alt"
mv "$ZIEL/app.neu" "$ZIEL/app"
rm -rf "$ZIEL/app.alt"
gut "Ausgeliefert nach $ZIEL/app ($(du -sh "$ZIEL/app" | cut -f1))"

# ------------------------------------------------- 5. Quellpaket für die AGPL ----
# openDAW steht unter AGPL-3.0: Wer es über das Netz benutzt, muss den Quelltext bekommen,
# unsere Änderungen eingeschlossen. Deshalb liegt er zum Herunterladen daneben.
tar -czf "$ZIEL/quelltext.tar.gz.neu" \
    --exclude=node_modules --exclude=.git --exclude=dist --exclude='*.onnx' \
    -C "$(dirname "$QUELLE")" "$(basename "$QUELLE")"
mv "$ZIEL/quelltext.tar.gz.neu" "$ZIEL/quelltext.tar.gz"
gut "Quellpaket: $ZIEL/quelltext.tar.gz ($(du -sh "$ZIEL/quelltext.tar.gz" | cut -f1))"

echo
gut "Fertig. Die Website findet alles von selbst – nach einem Neustart steht der Reiter „openDAW“ bereit."
