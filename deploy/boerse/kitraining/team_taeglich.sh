#!/usr/bin/env bash
# KI-Team, alles auf dem Prozessor: Grafikkarte und Sprachmodell bleiben unberührt. Gestartet nach Börsenschluss von Services/Boerse/KiTraining.cs, das vorher die Kurse holt.
#   team_taeglich.sh             entscheidet einmal je Woche und rechnet jeden Börsentag die Depots nach (team.py, vier Kerne, unter einer Minute)
#   team_taeglich.sh lernen      ein neues Netz für das lernende Team (team_lernen.py, acht Kerne, eine bis fünf Stunden; mehr Kerne machen es nicht schneller)
#   team_taeglich.sh rueckblick | verlauf …   einmalig, siehe team.py
set -euo pipefail
HIER=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
O=${BLUEPRINTHUB_KITRAINING:-$HOME/.local/share/blueprinthub/kitraining}
ABBILD=${BLUEPRINTHUB_KITRAINING_IMAGE:-mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14}
[ -d "$O/team/netze" ] || { echo "Keine Netze in $O/team" >&2; exit 1; }
if [ "${1:-}" = lernen ]; then shift; NAME=blueprinthub-kiteam-lernen PROGRAMM=team_lernen.py KERNE=${KI_KERNE:-8} SPERRE=sperre-lernen
else NAME=blueprinthub-kiteam PROGRAMM=team.py KERNE=${KI_KERNE:-4} SPERRE=sperre; fi
NAME=${KI_NAME:-$NAME}
exec 9> "$O/team/$SPERRE"; flock -n 9 || { echo "Läuft schon"; exit 0; }
docker rm -f "$NAME" >/dev/null 2>&1 || true
timeout 30000 docker run --rm --name "$NAME" --user "$(id -u):$(id -g)" --network none --cpus "$KERNE" --memory 30g -e HOME=/tmp -e PYTHONDONTWRITEBYTECODE=1 -e KI_ART=aktien \
  -e OMP_NUM_THREADS="$KERNE" -e HIP_VISIBLE_DEVICES=-1 -v "$HIER:/k:ro" -v "$O:/stand" --entrypoint python3 "$ABBILD" -u "/k/$PROGRAMM" "$@"
