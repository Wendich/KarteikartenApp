#!/bin/bash
# Baut openDAW für den Reiter „openDAW“ und legt das Ergebnis dort ab, wo die Website es
# ausliefert (Services/OpenDawDienst.cs).
#
#   bash deploy/opendaw/einrichten.sh [--neu]     --neu holt den Quelltext frisch
#
# Was passiert:
#   1. Quelltext holen (github.com/andremichelle/opendaw), Abhängigkeiten installieren
#   2. Kleine Änderungen am Quelltext (a–f, siehe unten), damit nichts von fremden Servern kommt
#   3. KI-Modelle (ONNX) herunterladen und mitliefern
#   4. Bauen und nach ~/.local/share/blueprinthub/opendaw/app kopieren
#   4b. Die Handbücher nach ~/.local/share/blueprinthub/opendaw/manuals kopieren (/manuals)
#   5. Quellpaket packen – openDAW steht unter AGPL-3.0, die Seite muss den Quelltext anbieten
#
# Voraussetzungen (alle ohne Root):
#   Node >= 23, npm, Rust über rustup inkl. wasm32-unknown-unknown und nightly + rust-src.
#   Ohne Rust läuft der Build durch, aber die Audio-Engine fehlt – das Skript prüft das am Ende.
set -euo pipefail

HIER="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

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
python3 - "$STUDIO/vite.config.ts" "$OPENDAW_BASE" <<'PYVITE'
import sys, pathlib, re
p = pathlib.Path(sys.argv[1]); basis = sys.argv[2]
t = p.read_text(encoding="utf-8")
alt = 'const base = (command === "build" && isCI) ? `/${envFolder}/releases/${uuid}/` : "/"'
# turbo reicht eigene Umgebungsvariablen nicht an die Aufgaben durch (strenger Umgebungsmodus,
# siehe globalEnv in turbo.json). Der Pfad muss deshalb fest im Quelltext stehen.
neu = ('// BlueprintHub: openDAW wird unter %s ausgeliefert, nicht unter /.\n'
       '    const base = process.env.OPENDAW_BASE ?? "%s"') % (basis, basis)
if alt in t:
    p.write_text(t.replace(alt, neu), encoding="utf-8"); print("vite.config.ts angepasst")
elif 'OPENDAW_BASE ?? "%s"' % basis in t:
    print("vite.config.ts schon angepasst")
else:
    t2 = re.sub(r'const base = process\.env\.OPENDAW_BASE[^\n]*\n(\s*\?\?[^\n]*\n)?',
                'const base = process.env.OPENDAW_BASE ?? "%s"\n' % basis, t, count=1)
    if t2 == t:
        raise SystemExit("ACHTUNG: base-Zeile nicht gefunden")
    p.write_text(t2, encoding="utf-8"); print("vite.config.ts neu gesetzt")
PYVITE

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
# c) WebCLAP-Katalog, Gemeinschaftskatalog und Besucherzähler auf den eigenen Server.
#    Unter COEP (require-corp) würde ein Aufruf an assets.opendaw.studio ohnehin blockiert.
python3 - "$QUELLE/packages/app/studio/src" <<'PYAPI'
import sys, pathlib
src = pathlib.Path(sys.argv[1])
for datei, alt, neu in [
    ("opendaw-api/OpenWclapAPI.ts",
     'static readonly FileRoot = "https://assets.opendaw.studio/wclaps"',
     'static readonly FileRoot = "/daw/app/wclaps"'),
    ("opendaw-api/CommunityAPI.ts",
     'static readonly FileRoot = "https://assets.opendaw.studio/community"',
     'static readonly FileRoot = "/daw/app/community"'),
    ("opendaw-api/OpenPresetAPI.ts",
     'static readonly FileRoot = "https://assets.opendaw.studio/community"',
     'static readonly FileRoot = "/daw/app/community"'),
    ("opendaw-api/OpenSoundfontAPI.ts",
     'static readonly ApiRoot = "https://api.opendaw.studio/soundfonts"',
     'static readonly ApiRoot = "/daw/app/soundfonts"'),
    ("opendaw-api/OpenSoundfontAPI.ts",
     'static readonly FileRoot = "https://assets.opendaw.studio/soundfonts"',
     'static readonly FileRoot = "/daw/app/soundfonts"'),
    ("opendaw-api/OpenSampleAPI.ts",
     'static readonly ApiRoot = "https://api.opendaw.studio/samples"',
     'static readonly ApiRoot = "/daw/app/samples"'),
    ("opendaw-api/OpenSampleAPI.ts",
     'static readonly FileRoot = "https://assets.opendaw.studio/samples"',
     'static readonly FileRoot = "/daw/app/samples"'),
]:
    p = src / datei
    t = p.read_text(encoding="utf-8")
    if alt in t:
        p.write_text(t.replace(alt, neu), encoding="utf-8"); print("angepasst:", datei)
    elif neu in t:
        print("schon angepasst:", datei)
    else:
        raise SystemExit("ACHTUNG: Stelle nicht gefunden in " + datei)

# build-info.json holt openDAW von der Wurzel ("/build-info.json"). Bei uns liegt die Datei
# unter /daw/app/, und ohne sie bricht der Start ab (boot.ts zeigt nur eine Fehlermeldung).
# import.meta.env.BASE_URL ist der Auslieferungspfad, den vite einsetzt.
for datei in ("boot.ts", "ui/pages/stats/data.ts"):
    p = src / datei
    t = p.read_text(encoding="utf-8")
    neu_t = t.replace("fetch(`/build-info.json?v=", "fetch(`${import.meta.env.BASE_URL}build-info.json?v=")
    neu_t = neu_t.replace("fetchJson<BuildInfo>(`/build-info.json?t=",
                          "fetchJson<BuildInfo>(`${import.meta.env.BASE_URL}build-info.json?t=")
    if neu_t != t:
        p.write_text(neu_t, encoding="utf-8"); print("angepasst:", datei)
    elif "BASE_URL}build-info.json" in t:
        print("schon angepasst:", datei)
    else:
        raise SystemExit("ACHTUNG: build-info-Stelle nicht gefunden in " + datei)

# Die Schriften holt openDAW ebenfalls von der Wurzel ("/fonts/..."). Ohne Anpassung
# antwortet dort unsere Anmeldeseite und der Browser meldet „Invalid font data“.
p = src / "ui/Fonts.ts"
t = p.read_text(encoding="utf-8")
if '"src": "/fonts/' in t:
    p.write_text(t.replace('"src": "/fonts/', '"src": `${import.meta.env.BASE_URL}fonts/')
                  .replace('.woff2"', '.woff2`').replace('.ttf"', '.ttf`'), encoding="utf-8")
    print("angepasst: ui/Fonts.ts")
elif "BASE_URL}fonts/" in t:
    print("schon angepasst: ui/Fonts.ts")
else:
    raise SystemExit("ACHTUNG: Schriftstellen nicht gefunden")

# Dasselbe in der Stilvorlage für Mobilgeräte (dort geht kein import.meta).
p = src / "mobile.sass"
t = p.read_text(encoding="utf-8")
basis = "/daw/app/"
if "url(/fonts/" in t:
    p.write_text(t.replace("url(/fonts/", "url(%sfonts/" % basis), encoding="utf-8")
    print("angepasst: mobile.sass")
else:
    print("schon angepasst: mobile.sass")

# Besucherzähler abschalten: er ruft api.opendaw.studio und wird von der Isolation geblockt.
p = src / "VisitorReporter.ts"
t = p.read_text(encoding="utf-8")
if "navigator.sendBeacon(API_URL)" in t:
    p.write_text(t.replace("navigator.sendBeacon(API_URL)",
                           "/* BlueprintHub: keine Aufrufe an fremde Server */ void API_URL"),
                 encoding="utf-8")
    print("angepasst: VisitorReporter.ts")
else:
    print("schon angepasst: VisitorReporter.ts")
PYAPI
# d) Der Router vergleicht seine Routen ("/", "/preferences", …) mit location.pathname.
#    Bei uns steht dort /daw/app/… – ohne diese Umrechnung zeigt openDAW nur seine 404-Seite.
#    Dieselbe Bibliothek benutzen die Handbücher (/manuals), die NICHT unter /daw/app liegen.
#    Die Basis darf deshalb nicht festgeschrieben werden, sie wird aus der Adresse bestimmt.
python3 - "$QUELLE/packages/lib/jsx/src" "$OPENDAW_BASE" <<'PYROUTE'
import sys, pathlib, re
src = pathlib.Path(sys.argv[1]); basis = sys.argv[2].rstrip("/")

block = ('// BlueprintHub: openDAW wird unter %s/ ausgeliefert, die Routen im Programm beginnen\n'
         '// aber bei "/". Hier ist die einzige Stelle, die beides ineinander umrechnet.\n'
         '// Die Handbücher aus demselben Quelltext liegen dagegen unter /manuals – dort darf\n'
         '// nichts vorangestellt werden. Die Basis kommt daher aus der Adresse der Seite.\n'
         'const RouteBasis = (): string => {\n'
         '    const basis = "%s"\n'
         '    return typeof location === "undefined" || !location.pathname.startsWith(basis) ? "" : basis\n'
         '}\n'
         'export const routeInnen = (pfad: string): string => {\n'
         '    const b = RouteBasis()\n'
         '    const rest = b.length > 0 && pfad.startsWith(b) ? pfad.slice(b.length) : pfad\n'
         '    return rest.startsWith("/") ? rest : "/" + rest\n'
         '}\n'
         'export const routeAussen = (pfad: string): string => RouteBasis() + pfad\n\n'
         'export class RouteLocation {') % (basis, basis)

p = src / "routes.ts"
t = p.read_text(encoding="utf-8")
if "// BlueprintHub: openDAW wird unter" in t:
    # Ältere Fassung (feste Basis) auf die neue bringen.
    t2 = re.sub(r'// BlueprintHub: openDAW wird unter.*?export class RouteLocation \{', block, t,
                count=1, flags=re.DOTALL)
    if block not in t2:
        raise SystemExit("ACHTUNG: der Routen-Block ließ sich nicht erneuern")
    print("schon angepasst: lib/jsx/src/routes.ts" if t2 == t
          else "angepasst: lib/jsx/src/routes.ts (Basis kommt jetzt aus der Adresse)")
    t = t2
else:
    t = t.replace("export class RouteLocation {", block, 1)
    print("angepasst: lib/jsx/src/routes.ts")
for alt, neu in [
    ('history.pushState(null, "", path)', 'history.pushState(null, "", routeAussen(path))'),
    ('history.replaceState(null, "", path)', 'history.replaceState(null, "", routeAussen(path))'),
    ("get path(): string {return location.pathname}", "get path(): string {return routeInnen(location.pathname)}"),
]:
    if alt in t:
        t = t.replace(alt, neu)
p.write_text(t, encoding="utf-8")
if "routeAussen(path)" not in t or "routeInnen(location.pathname)" not in t:
    raise SystemExit("ACHTUNG: die Aufrufstellen in routes.ts fehlen")

# Verweise im Seitenkopf müssen dieselbe Umrechnung benutzen, sonst führt ein Klick
# mit der mittleren Maustaste aus openDAW heraus.
p = src / "std/LocalLink.tsx"
t = p.read_text(encoding="utf-8")
if "routeAussen" not in t:
    t = t.replace('import {RouteLocation, RouteMatcher} from "../routes"',
                  'import {RouteLocation, RouteMatcher, routeAussen} from "../routes"')
    t = t.replace("<a href={href}", "<a href={routeAussen(href)}")
    p.write_text(t, encoding="utf-8")
    print("angepasst: lib/jsx/src/std/LocalLink.tsx")
else:
    print("schon angepasst: lib/jsx/src/std/LocalLink.tsx")
PYROUTE
# e) Die Handbücher liegen bei uns wie bei openDAW selbst unter /manuals. Die Gerätemenüs
#    geben ihren Pfad aber OHNE führenden Schrägstrich an ("manuals/devices/audio/delay");
#    bei openDAW liegt die Anwendung unter "/", da stimmt das. Bei uns läge er relativ zu
#    /daw/app/ – daraus wird hier ein absoluter Pfad.
python3 - "$QUELLE/packages/app/studio/src/ui/manuals.ts" <<'PYHAND'
import sys, pathlib
p = pathlib.Path(sys.argv[1])
t = p.read_text(encoding="utf-8")
alt = 'export const openManual = (path: string): void => {window.open(path, "manuals")}'
neu = ('// BlueprintHub: openDAW liegt hier unter /daw/app/, die Handbücher unter /manuals.\n'
       '// Ein relativer Pfad aus den Gerätemenüs ("manuals/devices/…") landete sonst bei\n'
       '// /daw/app/manuals/… und damit im Nichts.\n'
       'export const openManual = (path: string): void => {\n'
       '    window.open(path.startsWith("/") ? path : `/${path}`, "manuals")\n'
       '}')
if alt in t:
    p.write_text(t.replace(alt, neu, 1), encoding="utf-8"); print("angepasst: ui/manuals.ts")
elif "path.startsWith" in t:
    print("schon angepasst: ui/manuals.ts")
else:
    raise SystemExit("ACHTUNG: openManual nicht gefunden")
PYHAND
# f) Bilder und die Sponsorenliste holt openDAW ebenfalls von der Wurzel.
python3 - "$QUELLE/packages/app/studio/src" "$OPENDAW_BASE" <<'PYBILD'
import sys, pathlib
src = pathlib.Path(sys.argv[1]); basis = sys.argv[2].rstrip("/")
geaendert = 0
for datei in sorted(src.rglob("*.ts")) + sorted(src.rglob("*.tsx")):
    if datei.name.endswith(".test.ts"):
        continue
    t = datei.read_text(encoding="utf-8")
    neu = t.replace('"/images/', '"%s/images/' % basis).replace("`/sponsors.json", "`%s/sponsors.json" % basis)
    if neu != t:
        datei.write_text(neu, encoding="utf-8"); geaendert += 1
print("Bildadressen angepasst in", geaendert, "Dateien")
PYBILD
gut "Quelltext angepasst (Auslieferungspfad, Modelle, Plugin-Katalog, Router, Handbücher, Bilder)"

# ---------------------------------------------------------------- 3. Modelle ----
bash scripts/download-inference-models.sh || hinweis "Nicht alle Modelle konnten geholt werden."
MODELLE="$QUELLE/assets.opendaw.studio/models"
for M in htdemucs/v4 basic-pitch/v0.4.0; do
    [ -f "$MODELLE/$M/model.onnx" ] || weg "Pflichtmodell fehlt: $M/model.onnx"
done
[ -f "$MODELLE/tempo-cnn/v0/model.onnx" ] || hinweis "Tempoerkennung fehlt (TempoCNN braucht TensorFlow zum Umwandeln) – der Rest läuft."
gut "Modelle vorhanden ($(du -sh "$MODELLE" | cut -f1))"

# ------------------------------------------------- 3b. WebCLAP-Plugins spiegeln ----
# Der Katalog „Cloud“ im WebCLAP-Gerät zeigt danach genau diese Plugins, ausgeliefert vom
# eigenen Server. Die UUID darf sich nie ändern – daran erkennt openDAW ein Plugin wieder.
WCLAPS="$STUDIO/public/wclaps"
python3 "$HIER/plugins-spiegeln.py" "$WCLAPS" || weg "Plugin-Katalog ließ sich nicht spiegeln."
gut "WebCLAP-Plugins bereit ($(du -sh "$WCLAPS" | cut -f1))"

# Klangbibliothek: Soundfonts und Presets dürfen weitergegeben werden, Samples nicht
# (keine Lizenzangabe). Begründung steht im Skript selbst.
python3 "$HIER/bibliothek-spiegeln.py" "$STUDIO/public" || weg "Klangbibliothek ließ sich nicht spiegeln."
# Die Sponsorenliste entsteht sonst auf openDAWs eigenem Server; leer statt 404.
[ -f "$STUDIO/public/sponsors.json" ] || echo '{"sponsors":[],"total":0}' > "$STUDIO/public/sponsors.json"
gut "Klangbibliothek bereit (Soundfonts $(du -sh "$STUDIO/public/soundfonts" 2>/dev/null | cut -f1), Presets $(du -sh "$STUDIO/public/community/presets" 2>/dev/null | cut -f1))"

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

# Die Handbücher sind eine eigene kleine Anwendung im selben Quelltext (packages/app/manual).
# Sie liegen unter /manuals, weil openDAW in sich fest darauf verweist: Fragezeichen im
# Seitenkopf, „Visit … Manual“ in jedem Gerätemenü, die Hinweise in der Fußzeile.
HANDBUCH="$QUELLE/packages/app/manual/dist"
[ -f "$HANDBUCH/index.html" ] || weg "Die Handbücher wurden nicht gebaut ($HANDBUCH)."
rm -rf "$ZIEL/manuals.neu" "$ZIEL/manuals.alt"
cp -r "$HANDBUCH" "$ZIEL/manuals.neu"
if [ -d "$ZIEL/manuals" ]; then mv "$ZIEL/manuals" "$ZIEL/manuals.alt"; fi
mv "$ZIEL/manuals.neu" "$ZIEL/manuals"
rm -rf "$ZIEL/manuals.alt"
gut "Handbücher ausgeliefert nach $ZIEL/manuals ($(du -sh "$ZIEL/manuals" | cut -f1), $(ls "$ZIEL/manuals"/*.md "$ZIEL/manuals"/*/*/*.md 2>/dev/null | wc -l) Seiten)"

# ------------------------------------------------- 5. Quellpaket für die AGPL ----
# openDAW steht unter AGPL-3.0: Wer es über das Netz benutzt, muss den Quelltext bekommen,
# unsere Änderungen eingeschlossen. Deshalb liegt er zum Herunterladen daneben.
tar -czf "$ZIEL/quelltext.tar.gz.neu" \
    --exclude=node_modules --exclude=.git --exclude=dist --exclude='*.onnx' --exclude='*.wclap' \
    --exclude=.turbo --exclude=target --exclude='*.teil' \
    --exclude='public/soundfonts' --exclude='public/community' --exclude='public/wclaps' \
    -C "$(dirname "$QUELLE")" "$(basename "$QUELLE")"
mv "$ZIEL/quelltext.tar.gz.neu" "$ZIEL/quelltext.tar.gz"
gut "Quellpaket: $ZIEL/quelltext.tar.gz ($(du -sh "$ZIEL/quelltext.tar.gz" | cut -f1))"

echo
gut "Fertig. Die Website findet alles von selbst – nach einem Neustart steht der Reiter „openDAW“ bereit."
