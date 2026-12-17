#!/usr/bin/env bash
# Richtet den Reiter „🖼️ Foto retten“ ein: Rechenbibliothek und Modelle.
#
# Alles landet in ~/.local/share/blueprinthub/fotoretten und wird von der Website nur
# ausgeliefert – gerechnet wird im Browser des Besuchers. Nichts davon liegt in Git.
#
# Das Skript ist wiederholbar: Was schon da ist, wird nicht noch einmal geladen.
set -euo pipefail

ZIEL="${1:-$HOME/.local/share/blueprinthub/fotoretten}"
LAUFZEIT="$ZIEL/laufzeit"
MODELLE="$ZIEL/modelle"
NODE_BIN="$HOME/.local/share/blueprinthub/node/bin"
ARBEIT="$(mktemp -d)"
trap 'rm -rf "$ARBEIT"' EXIT

mkdir -p "$LAUFZEIT" "$MODELLE"
echo "Ziel: $ZIEL"

# ---------------------------------------------------------------- 1. Rechenbibliothek
# onnxruntime-web bringt ort.min.js und die .wasm-Dateien mit. Wir nehmen sie aus dem
# npm-Paket statt von einem CDN – auf der Seite darf nichts von fremden Servern kommen.
if [ -f "$LAUFZEIT/ort.min.js" ]; then
  echo "[1/3] Rechenbibliothek liegt schon da."
else
  echo "[1/3] Hole onnxruntime-web …"
  if [ ! -x "$NODE_BIN/npm" ]; then
    echo "FEHLER: npm nicht gefunden unter $NODE_BIN" >&2
    exit 1
  fi
  ( cd "$ARBEIT" && PATH="$NODE_BIN:$PATH" npm pack onnxruntime-web >/dev/null )
  PAKET="$(ls "$ARBEIT"/onnxruntime-web-*.tgz | head -1)"
  tar -xzf "$PAKET" -C "$ARBEIT"
  # Im Paket liegt alles unter package/dist.
  cp "$ARBEIT"/package/dist/ort.min.js "$LAUFZEIT/"
  cp "$ARBEIT"/package/dist/*.wasm "$LAUFZEIT/" 2>/dev/null || true
  cp "$ARBEIT"/package/dist/*.mjs "$LAUFZEIT/" 2>/dev/null || true
  cp "$ARBEIT"/package/LICENSE "$LAUFZEIT/LIZENZ-onnxruntime.txt" 2>/dev/null || true
  echo "      $(ls "$LAUFZEIT" | wc -l) Dateien abgelegt."
fi

# ---------------------------------------------------------------- 2. Modelle
# Je Schritt ein Hugging-Face-Verzeichnis. Die Dateinamen holen wir über die Schnittstelle,
# statt sie zu raten – so bricht nichts, wenn ein Anbieter umbenennt.
hole_modell() {
  local schritt="$1" repo="$2"
  if ls "$MODELLE"/"$schritt"-*.onnx >/dev/null 2>&1; then
    echo "      $schritt: liegt schon da."
    return 0
  fi
  echo "      $schritt: frage $repo ab …"
  local liste
  liste="$(curl -fsSL "https://huggingface.co/api/models/$repo" 2>/dev/null)" || {
    echo "      $schritt: Verzeichnis nicht erreichbar – übersprungen." >&2
    return 1
  }
  local datei
  datei="$(printf '%s' "$liste" | python3 -c '
import json, sys
d = json.load(sys.stdin)
onnx = [s["rfilename"] for s in d.get("siblings", []) if s["rfilename"].endswith(".onnx")]
if not onnx:
    sys.exit(1)
# Kleinste Fassung bevorzugen: int8 vor fp16 vor fp32 – im Browser zaehlt die Ladezeit.
for merkmal in ("int8", "quant", "fp16", "q8"):
    treffer = [f for f in onnx if merkmal in f.lower()]
    if treffer:
        print(sorted(treffer, key=len)[0]); sys.exit(0)
print(sorted(onnx, key=len)[0])
')" || {
    echo "      $schritt: keine .onnx-Datei gefunden – übersprungen." >&2
    return 1
  }
  curl -fL --progress-bar -o "$MODELLE/$schritt-$(basename "$datei")" \
    "https://huggingface.co/$repo/resolve/main/$datei" || {
    echo "      $schritt: Herunterladen fehlgeschlagen." >&2
    rm -f "$MODELLE/$schritt-$(basename "$datei")"
    return 1
  }
  return 0
}

echo "[2/3] Hole die Modelle …"
# Diese drei Verzeichnisse sind geprüft. Die beiden übrigen Schritte (Kratzer, Einfärben)
# brauchen Dateien, deren Herkunft nicht eindeutig belegt war – siehe Hinweis am Ende.
hole_modell vergroessern Saimon8420/realesr-general-x4v3-web || true
hole_modell gesichter    Saimon8420/restoreformer-pp-web   || true
hole_modell kratzer      Saimon8420/old-photo-scratch-detection-web || true

# ---------------------------------------------------------------- 3. Modellliste schreiben
# Die Website liest diese Datei und zeigt nur Knöpfe für Schritte, deren Dateien wirklich
# daliegen. Hier stehen auch die Rechenvorgaben – so lässt sich nachjustieren, ohne
# JavaScript anzufassen (siehe wwwroot/js/fotoretten.js).
echo "[3/3] Schreibe modelle.json …"
MODELLE="$MODELLE" python3 - "$ZIEL/modelle.json" <<'PY'
import json, os, sys
ordner = os.environ["MODELLE"]
ziel = sys.argv[1]

vorgaben = {
    "vergroessern": {"eingang": {"bereich": "0..1", "teiler": 8, "hoechstkante": 1024},
                     "ausgang": {"art": "bild", "bereich": "0..1"}},
    "gesichter":    {"eingang": {"bereich": "-1..1", "breite": 512, "hoehe": 512},
                     "ausgang": {"art": "bild", "bereich": "-1..1"}},
    "kratzer":      {"eingang": {"bereich": "0..1", "teiler": 16, "hoechstkante": 1024},
                     "ausgang": {"art": "maske", "bereich": "0..1"}},
    "rauschen":     {"eingang": {"bereich": "0..1", "teiler": 8, "hoechstkante": 1024},
                     "ausgang": {"art": "bild", "bereich": "0..1"}},
    "einfaerben":   {"eingang": {"bereich": "0..1", "farbe": "grau", "breite": 512, "hoehe": 512},
                     "ausgang": {"art": "farbe-ab", "bereich": "-1..1"}},
}

schritte = {}
for schritt, plan in vorgaben.items():
    dateien = sorted(d for d in os.listdir(ordner)
                     if d.startswith(schritt + "-") and d.endswith(".onnx"))
    if not dateien:
        continue
    eintrag = {"dateien": dateien}
    eintrag.update(plan)
    schritte[schritt] = eintrag

with open(ziel, "w", encoding="utf-8") as datei:
    json.dump({"schritte": schritte}, datei, indent=2, ensure_ascii=False)
print(f"      {len(schritte)} Schritt(e) eingetragen: {', '.join(schritte) or 'keiner'}")
PY

echo
echo "Fertig. Die Seite ist unter /fotoretten erreichbar."
echo
echo "Noch offen – von Hand nachzulegen, wenn gewünscht:"
echo "  • Kratzer FÜLLEN braucht neben der Erkennung ein zweites Modell (MI-GAN oder LaMa)."
echo "    Datei als modelle/kratzer-<name>.onnx ablegen, dann in modelle.json bei \"kratzer\""
echo "    in \"dateien\" an zweiter Stelle eintragen."
echo "  • Rauschen (SCUNet) und Einfärben (DDColor): ONNX-Datei als modelle/rauschen-*.onnx"
echo "    bzw. modelle/einfaerben-*.onnx ablegen und das Skript erneut laufen lassen."
echo
echo "Hinweis: Die Rechenvorgaben in modelle.json (Bildgröße, Wertebereich) sind Startwerte."
echo "Sieht ein Ergebnis falsch aus (zu dunkel, Farben vertauscht), dort nachstellen."
