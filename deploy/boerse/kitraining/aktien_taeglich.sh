#!/usr/bin/env bash
# Aktien-KI: Der fertige Meister schätzt mit den frischen Kursen neu, gelernt wird nichts. Rechnet auf vier Prozessorkernen, Grafikkarte und
# Sprachmodell bleiben unberührt. Gestartet nach Börsenschluss von Services/Boerse/KiTraining.cs, das vorher die Kurse holt.
set -euo pipefail
HIER=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
O=${BLUEPRINTHUB_KITRAINING:-$HOME/.local/share/blueprinthub/kitraining}
ABBILD=${BLUEPRINTHUB_KITRAINING_IMAGE:-mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14}
[ -f "$O/stand.pt" ] || { echo "Kein gelernter Stand in $O" >&2; exit 1; }
# Lernt die Aktien-KI gerade (kilauf.py hält die Sperre), schätzt sie mit neuen Kursen von selbst neu.
exec 9> "$O/sperre"; flock -n 9 || { echo "Läuft schon"; exit 0; }
docker rm -f blueprinthub-kiaktien >/dev/null 2>&1 || true
timeout 6000 docker run --rm --name blueprinthub-kiaktien --user "$(id -u):$(id -g)" --network none --cpus 4 --memory 24g -e HOME=/tmp -e PYTHONDONTWRITEBYTECODE=1 -e KI_ART=aktien \
  -e HIP_VISIBLE_DEVICES=-1 -v "$HIER:/k:ro" -v "$O:/stand" --entrypoint python3 "$ABBILD" /k/trainieren.py --nur-schaetzen
