#!/bin/bash
# Richtet ACE-Step 1.5 XL fuer blueprinthub.org ein: Quelltext holen, Abbild bauen,
# Modelldateien laden, kurz gegenpruefen. Laeuft ohne Rechte des Verwalters.
#
# Platzbedarf: etwa 30 GB Modelldateien und 12 GB fuer das Abbild.
# Nach dem Einrichten braucht die Website nur noch musiklauf.sh daneben.
set -euo pipefail

DATEN="${BLUEPRINTHUB_ACESTEP_DATEN:-$HOME/.local/share/blueprinthub/acestep}"
ABBILD="${BLUEPRINTHUB_ACESTEP_IMAGE:-blueprinthub/acestep:gfx906}"
QUELLE="$DATEN/quelle"
BAU="$DATEN/bau"
HIER="$(cd "$(dirname "$0")" && pwd)"
# Feste Fassung des Grundabbilds: PyTorch fuer gfx906, siehe Dockerfile.
GRUND="mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14"

echo "== 1/5 Quelltext von ACE-Step 1.5"
mkdir -p "$DATEN"
if [ -d "$QUELLE/.git" ]; then
    git -C "$QUELLE" fetch --depth 1 origin HEAD && git -C "$QUELLE" reset --hard FETCH_HEAD
else
    git clone --depth 1 https://github.com/ace-step/ACE-Step-1.5.git "$QUELLE"
fi

echo "== 2/5 Grundabbild"
docker pull "$GRUND"

echo "== 3/5 Abbild bauen ($ABBILD)"
rm -rf "$BAU"
mkdir -p "$BAU"
cp "$HIER/Dockerfile" "$HIER/pakete.txt" "$HIER/erzeugen.py" "$BAU/"
# Ohne .git: der Bauzusammenhang soll klein bleiben.
rsync -a --exclude .git "$QUELLE/" "$BAU/quelle/"
docker build -t "$ABBILD" "$BAU"
rm -rf "$BAU"

echo "== 4/5 Modelldateien (etwa 30 GB, nur was fehlt)"
mkdir -p "$DATEN/checkpoints"
# huggingface_hub laeuft in einer eigenen kleinen Umgebung; uv ist schon da.
if [ ! -x "$DATEN/hf/bin/hf" ]; then
    uv venv --python 3.12 "$DATEN/hf"
    uv pip install --python "$DATEN/hf/bin/python" huggingface_hub hf_transfer
fi
export HF_HUB_ENABLE_HF_TRANSFER=1
# Kernmodelle: VAE, Textkodierer, Textmodell (5 Hz) und das kleine DiT.
"$DATEN/hf/bin/hf" download ACE-Step/Ace-Step1.5 --local-dir "$DATEN/checkpoints"
# Das grosse XL-Turbo-DiT (4 Mrd. Parameter) – das ist der eigentliche Musikmacher.
"$DATEN/hf/bin/hf" download ACE-Step/acestep-v15-xl-turbo \
    --local-dir "$DATEN/checkpoints/acestep-v15-xl-turbo"

echo "== 5/5 Gegenpruefung"
fehlt=0
for pfad in vae Qwen3-Embedding-0.6B acestep-5Hz-lm-1.7B acestep-v15-xl-turbo; do
    if [ -d "$DATEN/checkpoints/$pfad" ]; then
        echo "  ✓ $pfad"
    else
        echo "  ✗ $pfad fehlt"; fehlt=1
    fi
done
docker run --rm --device /dev/kfd --device /dev/dri --group-add video \
    --group-add "$(getent group render | cut -d: -f3)" \
    --security-opt seccomp=unconfined --entrypoint python3 "$ABBILD" -c '
import torch
print("  ✓ PyTorch", torch.__version__, "ROCm", torch.version.hip)
assert torch.version.hip, "keine ROCm-Fassung"
assert torch.cuda.is_available(), "Grafikkarte nicht sichtbar"
print("  ✓ Karte:", torch.cuda.get_device_name(0),
      round(torch.cuda.get_device_properties(0).total_memory/1024**3, 2), "GiB")
import acestep.inference
print("  ✓ ACE-Step importierbar")
' || fehlt=1
[ "$fehlt" = "0" ] || { echo "Einrichtung unvollstaendig."; exit 1; }
echo
echo "Fertig. Ein Lied erzeugen (zum Ausprobieren von Hand):"
echo "  mkdir -p /tmp/lied && echo '{\"beschreibung\":\"ruhiger Synthwave\",\"dauer\":30}' > /tmp/lied/auftrag.json"
echo "  $HIER/musiklauf.sh /tmp/lied"
