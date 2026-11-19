#!/usr/bin/env bash
# Setzt den Sprachmodell-Container auf Knoten 1 auf.
#
# Aufruf im eigenen Terminal (kein sudo nötig):
#   bash ~/KI-Ordner/Karteikarten\ App/deploy/server/sprachmodell.sh
#
# Das Modell gehört nicht zu BlueprintHub, teilt sich aber die Maschine.
# Es läuft auf Knoten 1 (CPUs 48-95), BlueprintHub auf Knoten 0.
# Das 122B-Modell benötigt RAM beider Knoten. Die meisten Experten-Layer bleiben
# auf der CPU, damit neben den GPU-Gewichten Platz für Kontext und Rechenpuffer bleibt.
#
# Warum dieses Skript nötig ist
# -----------------------------
# Das Container-Image bringt eine unvollständige rocBLAS-Bibliothek mit: von
# 210 Tensile-Dateien fehlen 54, und zwar genau alle "*_fallback.dat". Die
# passenden Code-Objekte sind vorhanden, nur die Indexdateien fehlen. Trifft
# llama.cpp auf eine Matrixform ohne passende Lösung, greift rocBLAS ins Leere
# und der Server stirbt mit SIGSEGV (Exit-Code 139):
#
#   llama-server[...]: segfault at 8 ip ... in librocblas.so.5[...]
#
# Das passierte zuverlässig beim letzten, unvollständigen Stapel eines Prompts:
# 2048 Token liefen durch, die restlichen 1152 lösten den Absturz aus. Kurze
# Anfragen blieben unauffällig, weil llama.cpp dafür eigene Kernel benutzt und
# rocBLAS gar nicht erst anspricht. Beide Images (ROCm 7.2.7 und 6.3.3) haben
# den Fehler.
#
# Die Reparatur ersetzt den Bibliotheksordner durch den vollständigen aus dem
# offiziellen AMD-Paket. Da die Radeon VII (gfx906) seit ROCm 7 nicht mehr
# unterstützt wird, ist ROCm 6.3.3 die letzte passende Fassung; dessen
# librocblas.so.4 entspricht der ABI im Image mit dem Tag "rocm-633".
#
# Wiederholte Ausführung ist unschädlich.
set -Eeuo pipefail

NAME="llama"
IMAGE="mxxm/llama-cpp-gfx906:rocm-633"
MODELL="unsloth/Qwen3.5-122B-A10B-GGUF:UD-Q4_K_XL"
MODELL_DATEI="/models/qwen35-122b-ud-q4-k-xl/Qwen3.5-122B-A10B-UD-Q4_K_XL-00001-of-00003.gguf"
ALTES_MODELL="unsloth/Qwen3.6-35B-A3B-GGUF:Q6_K"
# Knoten 1; Knoten 0 (0-47,96-143) gehört BlueprintHub.
CPUS="48-95"
ROCBLAS_DEB="https://repo.radeon.com/rocm/apt/6.3.3/pool/main/r/rocblas/rocblas_4.3.0.60303-74~24.04_amd64.deb"
ROCBLAS_DIR="$HOME/rocblas-633/library"

meldung() { printf '\n=== %s ===\n' "$1"; }

meldung "Vollständige rocBLAS-Bibliothek"
if [ -d "$ROCBLAS_DIR" ] && [ "$(find "$ROCBLAS_DIR" -name '*_fallback.dat' | wc -l)" -eq 54 ]; then
    echo "Bereits vorhanden: $ROCBLAS_DIR"
else
    arbeit="$(mktemp -d)"
    trap 'rm -rf "$arbeit"' EXIT
    echo "Lade offizielles Paket ..."
    curl -fsSL -o "$arbeit/rocblas.deb" "$ROCBLAS_DEB"
    dpkg-deb -x "$arbeit/rocblas.deb" "$arbeit/entpackt"
    quelle="$(find "$arbeit/entpackt" -type d -path '*rocblas*' -name library | head -1)"
    [ -n "$quelle" ] || { echo "Bibliotheksordner im Paket nicht gefunden." >&2; exit 1; }

    # Das Paket enthält alle Architekturen (3,7 GB). Übernommen wird nur, was
    # die Radeon VII braucht: gfx906, die Fallback-Dateien und alles, was keine
    # Architektur im Namen trägt.
    rm -rf "$HOME/rocblas-633"
    mkdir -p "$ROCBLAS_DIR"
    for pfad in "$quelle"/*; do
        datei="$(basename "$pfad")"
        if [ "${datei#*gfx}" = "$datei" ] \
            || [ "${datei#*gfx906}" != "$datei" ] \
            || [ "${datei#*fallback}" != "$datei" ]; then
            cp "$pfad" "$ROCBLAS_DIR/"
        fi
    done
    echo "Übernommen: $(ls "$ROCBLAS_DIR" | wc -l) Dateien, davon"
    echo "  $(ls "$ROCBLAS_DIR" | grep -c gfx906) für gfx906"
    echo "  $(ls "$ROCBLAS_DIR" | grep -c 'fallback\.dat$') Fallback-Indexdateien"
fi

anzahl="$(find "$ROCBLAS_DIR" -name '*_fallback.dat' | wc -l)"
[ "$anzahl" -eq 54 ] || { echo "Erwartet wurden 54 Fallback-Dateien, gefunden: $anzahl" >&2; exit 1; }

meldung "Container"
for teil in 00001 00002 00003; do
    datei="/srv/models/qwen35-122b-ud-q4-k-xl/Qwen3.5-122B-A10B-UD-Q4_K_XL-${teil}-of-00003.gguf"
    [ -s "$datei" ] || { echo "Geprüfter Modellteil fehlt: $datei" >&2; exit 1; }
done
[ -s /srv/models/qwen35-122b-ud-q4-k-xl/manifest.json ] \
    || { echo "Download und SHA256-Prüfung zuerst mit qwen122-herunterladen.py abschließen." >&2; exit 1; }
docker rm -f "$NAME" >/dev/null 2>&1 || true
# "always" statt "unless-stopped": der Container soll mit dem Server hochkommen.
# Bei "unless-stopped" bliebe er nach einem manuellen Stopp auch über einen
# Neustart hinweg unten.
docker run -d --name "$NAME" --restart always \
    --network host --ipc host --security-opt label=disable \
    --device /dev/kfd --device /dev/dri --group-add video \
    --cpuset-cpus "$CPUS" --cpuset-mems 0,1 --shm-size 8g \
    -e LLAMA_CACHE=/models -e HSA_OVERRIDE_GFX_VERSION=9.0.6 \
    -v /srv/models:/models -v /srv/llama:/secrets:ro \
    -v "$ROCBLAS_DIR:/opt/rocm/lib/rocblas/library:ro" \
    "$IMAGE" \
    llama-server -m "$MODELL_DATEI" --alias "$MODELL,$ALTES_MODELL" \
    -ngl 99 -ncmoe 45 -t 24 -c 16384 -np 1 -b 512 -ub 128 \
    -fa off --no-mmproj --load-mode none --jinja \
    --api-key-file /secrets/api-key --host 0.0.0.0 --port 8080 >/dev/null

echo "Warte auf das Modell ..."
bereit=false
for _ in $(seq 1 240); do
    [ "$(docker inspect "$NAME" --format '{{.State.Status}}')" = running ] \
        || { echo "Container beendet:" >&2; docker logs "$NAME" 2>&1 | tail -20 >&2; exit 1; }
    if curl -fsS --max-time 5 http://127.0.0.1:8080/health >/dev/null 2>&1; then
        bereit=true
        break
    fi
    sleep 5
done
[ "$bereit" = true ] \
    || { echo "Modell nach 20 Minuten noch nicht bereit:" >&2; docker logs "$NAME" 2>&1 | tail -20 >&2; exit 1; }

meldung "Prüfung"
schluessel="$(docker exec "$NAME" cat /secrets/api-key | tr -d '\r\n')"
nutzlast="$(mktemp)"
trap 'rm -f "$nutzlast"' EXIT
# Rund 3200 Token: ein unvollständiger zweiter Stapel, genau die Form, die
# ohne die Fallback-Dateien den Absturz ausgelöst hat.
python3 -c "import json,sys;print(json.dumps({'model':sys.argv[1],'messages':[{'role':'user','content':'Analysiere den folgenden Abschnitt sorgfaeltig und ausfuehrlich. '*200}],'max_tokens':16,'chat_template_kwargs':{'enable_thinking':False}}))" "$MODELL" \
    >"$nutzlast"
code="$(curl -sS -m 600 -o /dev/null -w '%{http_code}' \
    -H "Authorization: Bearer $schluessel" -H 'Content-Type: application/json' \
    -X POST --data @"$nutzlast" http://127.0.0.1:8080/v1/chat/completions)"
zustand="$(docker inspect "$NAME" --format '{{.State.Status}}')"
[ "$code" = 200 ] && [ "$zustand" = running ] \
    || { echo "Prüfung fehlgeschlagen: HTTP $code, Container $zustand" >&2; exit 1; }
echo "Langer Prompt beantwortet (HTTP 200), Container läuft."
echo "Gebundene CPUs: $(docker inspect "$NAME" --format '{{.HostConfig.CpusetCpus}}')"
