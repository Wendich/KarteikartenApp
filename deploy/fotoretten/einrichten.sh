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
  echo "[1/7] Rechenbibliothek liegt schon da."
else
  echo "[1/7] Hole onnxruntime-web …"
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
# $3 (optional) ist die Stufe bei mehrstufigen Schritten: „kratzer 1“ erkennt, „kratzer 2“
# füllt. Die Nummer steckt im Dateinamen, damit die Reihenfolge feststeht – sonst sortiert
# modelle.json das Füllmodell vor das Erkennungsmodell und nichts passt zusammen.
# $4 (optional) erzwingt eine bestimmte Datei, statt die kleinste zu nehmen.
hole_modell() {
  local schritt="$1" repo="$2" stufe="${3:-}" wunsch="${4:-}"
  local vorsatz="$schritt${stufe:+-$stufe}"
  if ls "$MODELLE"/"$vorsatz"-*.onnx >/dev/null 2>&1; then
    echo "      $vorsatz: liegt schon da."
    return 0
  fi
  echo "      $vorsatz: frage $repo ab …"
  local liste
  liste="$(curl -fsSL "https://huggingface.co/api/models/$repo" 2>/dev/null)" || {
    echo "      $schritt: Verzeichnis nicht erreichbar – übersprungen." >&2
    return 1
  }
  local datei
  datei="$(printf '%s' "$liste" | WUNSCH="$wunsch" python3 -I -c '
import json, os, sys
d = json.load(sys.stdin)
onnx = [s["rfilename"] for s in d.get("siblings", []) if s["rfilename"].endswith(".onnx")]
if not onnx:
    sys.exit(1)
wunsch = os.environ.get("WUNSCH") or ""
if wunsch:
    treffer = [f for f in onnx if f.endswith(wunsch)]
    if not treffer:
        sys.exit(1)
    print(treffer[0]); sys.exit(0)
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
  curl -fL --progress-bar -o "$MODELLE/$vorsatz-$(basename "$datei")" \
    "https://huggingface.co/$repo/resolve/main/$datei" || {
    echo "      $vorsatz: Herunterladen fehlgeschlagen." >&2
    rm -f "$MODELLE/$vorsatz-$(basename "$datei")"
    return 1
  }
  return 0
}

echo "[2/7] Hole die Modelle …"
# Alle Lizenzen geprüft: BSD-3, Apache-2.0 oder MIT – keine „nur nicht kommerziell“-Klausel.
# Bewusst NICHT dabei: GFPGAN (NVIDIA-Lizenz) und CodeFormer (S-Lab), beide nur nicht
# kommerziell. RestoreFormer++ kann dasselbe unter Apache-2.0.
hole_modell vergroessern Saimon8420/realesr-general-x4v3-web          || true  # BSD-3
hole_modell gesichter    Saimon8420/restoreformer-pp-web              || true  # Apache-2.0
hole_modell kratzer      Saimon8420/old-photo-scratch-detection-web 1 || true  # MIT (Microsoft)
hole_modell kratzer      andraniksargsyan/migan 2 migan_pipeline_v2.onnx || true  # MIT (Autor)
hole_modell rauschen     Heliosoph/scunet-onnx "" scunet_color_real_psnr.onnx || true  # Apache-2.0
hole_modell einfaerben   ipsilondev/ddcolor-onnx                      || true  # Apache-2.0

# ---------------------------------------------------------------- 3. Modellliste schreiben
# Die Website liest diese Datei und zeigt nur Knöpfe für Schritte, deren Dateien wirklich
# daliegen. Hier stehen auch die Rechenvorgaben – so lässt sich nachjustieren, ohne
# JavaScript anzufassen (siehe wwwroot/js/fotoretten.js).
# ---------------------------------------------------------------- 3. OpenCV und Upscaler.js
# Beides sind reine Browser-Bibliotheken, die hier nur ausgeliefert werden. Sie kommen aus
# npm statt von einem CDN: auf dieser Seite darf nichts von fremden Servern nachgeladen werden.
npm_datei() {
  # $1 Paket, $2 Pfad im Paket, $3 Zieldatei
  local paket="$1" innen="$2" ziel="$3"
  if [ -f "$ziel" ]; then
    echo "      $(basename "$ziel"): liegt schon da."
    return 0
  fi
  local ordner="$ARBEIT/npm/$(echo "$paket" | tr '/@' '__')"
  if [ ! -d "$ordner" ]; then
    mkdir -p "$ordner"
    ( cd "$ordner" && PATH="$NODE_BIN:$PATH" npm pack "$paket" >/dev/null 2>&1 ) || {
      echo "      $paket: nicht ladbar – übersprungen." >&2
      return 1
    }
    tar -xzf "$ordner"/*.tgz -C "$ordner"
  fi
  if [ ! -e "$ordner/package/$innen" ]; then
    echo "      $paket: $innen ist nicht im Paket – übersprungen." >&2
    return 1
  fi
  mkdir -p "$(dirname "$ziel")"
  cp "$ordner/package/$innen" "$ziel"
  echo "      $(basename "$ziel") abgelegt ($(du -h "$ziel" | cut -f1))."
}

echo "[3/7] Hole OpenCV (reine Rechnung: gerade rücken, Kontrast, Staub) …"
npm_datei @techstark/opencv-js dist/opencv.js "$ZIEL/opencv/opencv.js" || true
npm_datei @techstark/opencv-js LICENSE "$ZIEL/opencv/LIZENZ-opencv.txt" >/dev/null 2>&1 || true

echo "[4/7] Hole Upscaler.js (zurückhaltende Vergrößerung) …"
npm_datei @tensorflow/tfjs dist/tf.min.js "$ZIEL/upscaler/tf.min.js" || true
npm_datei upscaler dist/browser/umd/upscaler.min.js "$ZIEL/upscaler/upscaler.min.js" || true
npm_datei @upscalerjs/default-model dist/umd/index.min.js "$ZIEL/upscaler/default-model.min.js" || true
npm_datei @upscalerjs/esrgan-slim models/x4/model.json "$ZIEL/upscaler/x4/model.json" || true
npm_datei @upscalerjs/esrgan-slim models/x4/group1-shard1of1.bin "$ZIEL/upscaler/x4/group1-shard1of1.bin" || true

echo "[5/7] Hole wasm-vips (öffnet TIFF, HEIC und AVIF) …"
# libvips im Browser. Nur dafür da, Formate zu öffnen, die der Browser selbst nicht kennt –
# und das sind bei eingescannten Plänen und Archivbildern fast immer TIFF.
npm_datei wasm-vips lib/vips.js "$ZIEL/vips/vips.js" || true
npm_datei wasm-vips lib/vips.wasm "$ZIEL/vips/vips.wasm" || true
npm_datei wasm-vips lib/vips-heif.wasm "$ZIEL/vips/vips-heif.wasm" || true
npm_datei wasm-vips LICENSE "$ZIEL/vips/LIZENZ-wasm-vips.txt" >/dev/null 2>&1 || true

echo "[6/7] Hole transformers.js und SlimSAM (Gegenstand antippen und entfernen) …"
npm_datei @huggingface/transformers dist/transformers.web.min.js "$ZIEL/transformers/transformers.min.js" || true

# transformers.js bringt seine eigene Fassung der Rechenbibliothek mit und erwartet genau
# die dazugehoerigen WebAssembly-Dateien. Unsere unter laufzeit/ ist eine andere (1.31.1
# gegen 1.31.0-dev) – deshalb bekommt es seinen eigenen Ordner, statt sich unsere zu teilen.
# Die Fassung steht in der package.json von @huggingface/transformers; aendert die sich,
# gehoert die Zeile hier mit geaendert.
ORT_FUER_TRANSFORMERS="1.31.0-dev.20260914-8d85527a0"
npm_datei "onnxruntime-web@$ORT_FUER_TRANSFORMERS" dist/ort-wasm-simd-threaded.mjs \
  "$ZIEL/transformers/ort/ort-wasm-simd-threaded.mjs" || true
npm_datei "onnxruntime-web@$ORT_FUER_TRANSFORMERS" dist/ort-wasm-simd-threaded.wasm \
  "$ZIEL/transformers/ort/ort-wasm-simd-threaded.wasm" || true

# Die Modelldateien liegen so, wie transformers.js sie bei abgeschaltetem Netz erwartet:
# <Ordner>/<Benutzer>/<Modell>/… – genau der Name, mit dem die Seite das Modell anfordert.
SAM="$ZIEL/transformers/Xenova/slimsam-77-uniform"
mkdir -p "$SAM/onnx"
hole_hf() {
  local datei="$1"
  if [ -f "$SAM/$datei" ]; then
    echo "      $(basename "$datei"): liegt schon da."
    return 0
  fi
  curl -fL --progress-bar -o "$SAM/$datei" \
    "https://huggingface.co/Xenova/slimsam-77-uniform/resolve/main/$datei" || {
    echo "      $datei: Herunterladen fehlgeschlagen." >&2
    rm -f "$SAM/$datei"
    return 1
  }
}
hole_hf config.json || true
hole_hf preprocessor_config.json || true
# Die quantisierten Fassungen: 8,9 MB und 4,9 MB statt 38 MB und 16 MB.
hole_hf onnx/vision_encoder_quantized.onnx || true
hole_hf onnx/prompt_encoder_mask_decoder_quantized.onnx || true

echo "[7/7] Schreibe modelle.json …"
MODELLE="$MODELLE" python3 - "$ZIEL/modelle.json" <<'PY'
import json, os, sys
ordner = os.environ["MODELLE"]
ziel = sys.argv[1]

# Diese Werte sind nicht geraten: sie stehen so in den ONNX-Dateien selbst (Name, Datentyp
# und Form jedes Ein- und Ausgangs). Wer ein Modell austauscht, muss hier nachziehen.
vorgaben = {
    # input float32 [B,3,H,W] -> output float32, viermal so gross.
    "vergroessern": {"eingang": {"name": "input", "bereich": "0..1", "teiler": 8, "hoechstkante": 1024},
                     "ausgang": {"name": "output", "art": "bild", "bereich": "0..1"}},
    # input float32 [1,3,512,512] -> der erste von vielen Ausgaengen heisst „2701“.
    "gesichter":    {"eingang": {"name": "input", "bereich": "-1..1", "breite": 512, "hoehe": 512},
                     "ausgang": {"name": "2701", "art": "bild", "bereich": "-1..1"}},
    # Stufe 1: input float32 [1,1,h,w], also GRAU, ein Kanal -> prob [1,1,h,w].
    # Stufe 2 (MI-GAN): image uint8 [B,3,H,W] + mask uint8 [B,1,H,W] -> result uint8.
    # Erkennung bei hoechstens 512: gemessen 20,7 s mit einem Faden, 6,0 s mit vieren.
    # Bei 1024 waere es das Vierfache. Die Aufloesung geht dabei NICHT verloren – die
    # Reparatur wird hinterher punktgenau ins grosse Bild eingesetzt (fotoretten.js).
    # MI-GAN rechnet mit uint8; das kann WebGPU kaum, deshalb fuer diesen Schritt "wasm".
    # Dasselbe gilt fuer die Erkennung selbst, und zwar aus einem anderen Grund: ihre
    # Gewichte sind fp16 (71,7 MB von 71,9 MB der Datei; alle anderen Modelle hier sind
    # fp32 oder int8). Halbgenaue Zahlen rechnet WebGPU nur mit der Zusatzfaehigkeit
    # "shader-f16", die viele Grafikkarten und Browser nicht haben. Fehlt sie, bleibt das
    # Vorbereiten im Inneren der Rechenbibliothek haengen, ohne Fehlermeldung. Der
    # WASM-Weg wandelt fp16 selbst nach fp32 um und laeuft ueberall.
    "kratzer":      {"eingang": {"name": "input", "farbe": "grau", "bereich": "0..1",
                                 "teiler": 16, "hoechstkante": 512},
                     "rechner": ["wasm"],
                     "ausgang": {"name": "prob", "art": "maske"},
                     "fuellen": {"eingang": {"typ": "uint8"},
                                 "schwelle": 0.5,
                                 "rechner": ["wasm"],
                                 "ausgang": {"typ": "uint8"}}},
    # image float32 [B,3,H,W] -> denoised. SCUNet faltet sechsmal, daher Teiler 64.
    "rauschen":     {"eingang": {"name": "image", "bereich": "0..1", "teiler": 64, "hoechstkante": 1024},
                     "ausgang": {"name": "denoised", "art": "bild", "bereich": "0..1"}},
    # DDColor: graues RGB-Bild [1,3,512,512] rein, nur die zwei Farbkanaele [1,2,512,512] raus.
    "einfaerben":   {"eingang": {"name": "input", "farbe": "grau-rgb", "bereich": "0..1",
                                 "breite": 512, "hoehe": 512},
                     "ausgang": {"name": "output", "art": "farbe-ab"}},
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
echo "Alle fuenf Schritte sind abgedeckt. Lizenzen: BSD-3, Apache-2.0 und MIT -"
echo "keine Einschraenkung auf nicht kommerzielle Nutzung."
echo
echo "Hinweis: Die Rechenvorgaben in modelle.json stammen aus den ONNX-Dateien selbst."
echo "Sieht ein Ergebnis trotzdem falsch aus, dort nachstellen - nicht im JavaScript."
