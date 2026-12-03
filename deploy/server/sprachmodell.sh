#!/usr/bin/env bash
# Die fruehere Installationsfassung bleibt in sprachmodell-vor-modellmanager.sh erhalten.
# Es ist immer genau ein Modell geladen; "standard" laedt die Vorgabe (Qwen 3.5 35B).
set -Eeuo pipefail
hier="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
case "${1:-neustart}" in
    qwen35b|devstral24b|gptoss120b|gemma26b) exec /usr/bin/python3 "$hier/modellwechsel.py" wechsel "$1" ;;
    status|neustart|standard|dialog) exec /usr/bin/python3 "$hier/modellwechsel.py" "${1:-neustart}" ;;
    *) echo "Aufruf: sprachmodell.sh [qwen35b|devstral24b|gptoss120b|gemma26b|standard|status|neustart|dialog]" >&2; exit 2 ;;
esac
