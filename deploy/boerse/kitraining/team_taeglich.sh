#!/usr/bin/env bash
# KI-Team: entscheidet einmal je Woche und rechnet jeden Börsentag das Spielgeld-Depot nach (team.py). Gelernt wird nichts. Vier Prozessorkerne, Grafikkarte und
# Sprachmodell bleiben unberührt. Gestartet nach Börsenschluss von Services/Boerse/KiTraining.cs, das vorher die Kurse holt. Einmalig: team_taeglich.sh rueckblick
set -euo pipefail
HIER=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
O=${BLUEPRINTHUB_KITRAINING:-$HOME/.local/share/blueprinthub/kitraining}
ABBILD=${BLUEPRINTHUB_KITRAINING_IMAGE:-mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14}
[ -d "$O/team/netze" ] || { echo "Keine Netze in $O/team" >&2; exit 1; }
exec 9> "$O/team/sperre"; flock -n 9 || { echo "Läuft schon"; exit 0; }
docker rm -f blueprinthub-kiteam >/dev/null 2>&1 || true
timeout 6000 docker run --rm --name blueprinthub-kiteam --user "$(id -u):$(id -g)" --network none --cpus "${KI_KERNE:-4}" --memory 24g -e HOME=/tmp -e PYTHONDONTWRITEBYTECODE=1 -e KI_ART=aktien \
  -e OMP_NUM_THREADS="${KI_KERNE:-4}" -e HIP_VISIBLE_DEVICES=-1 -v "$HIER:/k:ro" -v "$O:/stand" --entrypoint python3 "$ABBILD" /k/team.py "$@"
