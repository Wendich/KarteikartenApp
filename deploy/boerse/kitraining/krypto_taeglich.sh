#!/usr/bin/env bash
# Krypto-KI: frische Vier-Stunden-Kurse holen, dann schätzt der fertige Meister alle Münzen neu. Rechnet auf vier Prozessorkernen, die Grafikkarte
# und das Sprachmodell bleiben unberührt. Gestartet einmal am Tag von Services/Boerse/KiKrypto.cs. „krypto_taeglich.sh schaetzen“ lässt die Kurse weg.
set -euo pipefail
HIER=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
O=${BLUEPRINTHUB_KIKRYPTO:-$HOME/.local/share/blueprinthub/kikrypto}
ABBILD=${BLUEPRINTHUB_KITRAINING_IMAGE:-mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14}
[ -f "$O/stand/stand.pt" ] || { echo "Kein gelernter Stand in $O/stand" >&2; exit 1; }
mkdir -p "$O/stand/kurse"
exec 8> "$O/kurssperre"; flock -n 8 || { echo "Läuft schon"; exit 0; }
[ "${1:-}" = schaetzen ] || timeout 900 python3 "$HIER/kurse_krypto.py" "$O/kurse"
# Lernt die Krypto-KI gerade auf der Grafikkarte (kilauf.py hält die Sperre), nimmt sie sich die neuen Kurse selbst und schätzt damit.
exec 9> "$O/sperre"; flock -n 9 || { echo "Kurse geholt, das Training schätzt selbst neu"; exit 0; }
docker rm -f blueprinthub-kikrypto >/dev/null 2>&1 || true
timeout 3000 docker run --rm --name blueprinthub-kikrypto --user "$(id -u):$(id -g)" --network none --cpus 4 --memory 16g -e HOME=/tmp -e PYTHONDONTWRITEBYTECODE=1 -e KI_ART=krypto \
  -e HIP_VISIBLE_DEVICES=-1 -v "$HIER:/k:ro" -v "$O/stand:/stand" -v "$O/kurse:/stand/kurse:ro" --entrypoint python3 "$ABBILD" /k/trainieren.py --nur-schaetzen
