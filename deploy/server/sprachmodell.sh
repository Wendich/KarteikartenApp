#!/usr/bin/env bash
# Die fruehere Installationsfassung bleibt in sprachmodell-vor-modellmanager.sh erhalten.
set -Eeuo pipefail
hier="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
case "${1:-neustart}" in
    35b|122b) exec /usr/bin/python3 "$hier/modellwechsel.py" wechsel "$1" ;;
    status|neustart|dialog) exec /usr/bin/python3 "$hier/modellwechsel.py" "${1:-neustart}" ;;
    *) echo "Aufruf: sprachmodell.sh [35b|122b|status|neustart|dialog]" >&2; exit 2 ;;
esac
