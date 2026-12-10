#!/bin/bash
# Nimmt die Grafikkarte fuer ACE-Step in Besitz, erzeugt ein Lied und gibt sie zurueck.
#
# Aufruf:  musiklauf.sh <auftragsordner>
# Im Ordner muss auftrag.json liegen; die Ergebnisse landen in <ordner>/ausgabe.
#
# Warum das Sprachmodell dafuer weichen muss: ACE-Step braucht in der Spitze 13,8 GB
# der 16 GB, llama-server belegt mit dem geladenen Modell schon 13,8 GB. Beide
# gleichzeitig gehen nicht. Die Spurtrennung dagegen rechnet nur auf dem Prozessor
# und laeuft unberuehrt weiter.
#
# Die Website faellt waehrenddessen nicht aus: sie haelt die Sperre des Modellwechsels
# (intake.lock), traegt den Grund in grafikkarte.json ein und zeigt ihn auf jedem
# KI-Reiter an. Das Sprachmodell kommt am Ende dieses Skripts in jedem Fall zurueck –
# auch wenn der Lauf abbricht oder abgeschossen wird (trap).
set -u

AUFTRAG="${1:-}"
if [ -z "$AUFTRAG" ] || [ ! -f "$AUFTRAG/auftrag.json" ]; then
    echo "Aufruf: $0 <auftragsordner mit auftrag.json>" >&2
    exit 2
fi
AUFTRAG="$(cd "$AUFTRAG" && pwd)"

DATEN="${BLUEPRINTHUB_ACESTEP_DATEN:-$HOME/.local/share/blueprinthub/acestep}"
ABBILD="${BLUEPRINTHUB_ACESTEP_IMAGE:-blueprinthub/acestep:gfx906}"
LLAMA="${BLUEPRINTHUB_LLAMA_CONTAINER:-llama}"
# NUMA-Knoten 1: dort liegen 92 GB Arbeitsspeicher, und 80-95 bleiben der Spurtrennung.
KERNE="${BLUEPRINTHUB_ACESTEP_KERNE:-48-79}"
SPEICHER="${BLUEPRINTHUB_ACESTEP_MEMS:-1}"
STAND="$DATEN/grafikkarte.json"
KENNUNG="$(basename "$AUFTRAG")"
NAME="blueprinthub-acestep-$KENNUNG"

stand_schreiben() {
    mkdir -p "$DATEN"
    printf '{"zustand":"%s","seit":"%s","auftrag":"%s","text":"%s"}\n' \
        "$1" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$KENNUNG" "$2" > "$STAND.neu"
    mv -f "$STAND.neu" "$STAND"
}

LIEF=0
aufraeumen() {
    code=$?
    docker rm -f "$NAME" >/dev/null 2>&1
    if [ "$LIEF" = "1" ]; then
        echo "# Sprachmodell wird wieder gestartet"
        stand_schreiben "rueckgabe" "Sprachmodell wird wieder geladen"
        docker start "$LLAMA" >/dev/null 2>&1 || echo "WARNUNG: $LLAMA liess sich nicht starten" >&2
    fi
    rm -f "$STAND" "$STAND.neu"
    exit $code
}
trap aufraeumen EXIT INT TERM

if [ "$(docker inspect -f '{{.State.Running}}' "$LLAMA" 2>/dev/null)" = "true" ]; then
    LIEF=1
    stand_schreiben "uebergabe" "Sprachmodell wird entladen"
    echo "# Sprachmodell wird angehalten, damit die Karte frei wird"
    docker stop "$LLAMA" >/dev/null || { echo "FEHLER: $LLAMA liess sich nicht anhalten" >&2; exit 1; }
    sleep 2
fi

stand_schreiben "musik" "Musik wird erzeugt"
RENDER="$(getent group render | cut -d: -f3)"
GRUPPEN=(--group-add video)
[ -n "$RENDER" ] && GRUPPEN+=(--group-add "$RENDER")

# Als derselbe Benutzer wie die Website: die erzeugten Dateien sollen ihr gehoeren,
# sonst kann sie ihren eigenen Arbeitsordner spaeter nicht mehr aufraeumen.
docker run --rm --name "$NAME" \
    --user "$(id -u):$(id -g)" -e HOME=/tmp \
    --device /dev/kfd --device /dev/dri "${GRUPPEN[@]}" \
    --security-opt seccomp=unconfined --ipc=host --shm-size 2g \
    --cpuset-cpus "$KERNE" --cpuset-mems "$SPEICHER" \
    --network none \
    -v "$AUFTRAG:/auftrag" \
    -v "$DATEN/checkpoints:/modelle/checkpoints" \
    -e ACESTEP_AUFTRAG=/auftrag \
    "$ABBILD"
