#!/usr/bin/env bash
# Das Live KI Training auf einem gemieteten Rechner (Vast.ai) rechnen lassen. Alles geht von hier aus, der fremde Rechner bekommt keinen Zugang.
#   vast.sh schluessel                        Eigenen SSH-Schlüssel nur für Mietrechner anlegen und zeigen
#   vast.sh verbinden "ssh -p PORT root@IP"   Adresse merken (Zeile aus „Connect“ bei Vast.ai) und prüfen
#   vast.sh hin                               Kurse, Programm und gelernten Stand hinschicken
#   vast.sh hin kurse                         Nur Kurse und Programm, für Tests. Das Training hier darf weiterlaufen
#   vast.sh hin laufend                       Wie „hin“, aber das Training hier darf weiterlaufen. Dann später: vast.sh her ersetzen
#   vast.sh start                             Training auf der ersten Karte starten
#   vast.sh test ["ohne,vix,alle"]            Eingaben einzeln messen, auf der zweiten Karte
#   vast.sh handeln [ende VARIANTE]           Netze suchen, die selbst handeln, auf allen Karten (handeln_gross.py). Vorher: hin kurse
#   vast.sh handeln stand | her               Zwischenstand zeigen | Ergebnisse hierher holen
#   vast.sh stand                             Wie weit ist es?
#   vast.sh halt                              Training drüben sichern und anhalten
#   vast.sh her                               Stand holen, prüfen und hier einsetzen. Drüben darf es weiterlaufen
#   vast.sh her ersetzen                      Auch dann, wenn hier inzwischen weitergelernt wurde (der alte Stand wird aufgehoben)
set -euo pipefail
HIER=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
O=${BLUEPRINTHUB_KITRAINING:-$HOME/.local/share/blueprinthub/kitraining}
V=${BLUEPRINTHUB_VAST:-$HOME/.local/share/blueprinthub/vast}
F=${VAST_ORDNER:-/workspace/blueprinthub-ki}
ABBILD=mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14
S="$V/schluessel"   # nur für Mietrechner, nie der von GitHub
mkdir -p "$V"; chmod 700 "$V"
nein() { echo "$*" >&2; exit 1; }

adresse() { [ -f "$V/adresse" ] || nein 'Erst verbinden: vast.sh verbinden "ssh -p PORT root@IP"'; read -r PORT WER < "$V/adresse"; }
# Eigene Liste bekannter Rechner; Schlüssel und Verbindungen von hier werden nie weitergereicht
OPT=(-a -x -i "$S" -o IdentitiesOnly=yes -o BatchMode=yes -o ConnectTimeout=20 -o ServerAliveInterval=15 -o StrictHostKeyChecking=accept-new -o "UserKnownHostsFile=$V/rechner")
fern() { ssh "${OPT[@]}" -p "$PORT" "$WER" "$@"; }
kopie() {   # eine abgebrochene Übertragung ist ein Fehler, nie „angekommen“
  local aus
  aus=$(rsync -az --partial --stats -e "ssh -a -x -i $S -o IdentitiesOnly=yes -o BatchMode=yes -o ConnectTimeout=20 -o StrictHostKeyChecking=accept-new -o UserKnownHostsFile=$V/rechner -p $PORT" "$@" 2>&1) || { echo "$aus" | tail -3 >&2; nein "Die Übertragung ist abgebrochen. Einfach noch einmal versuchen, es geht dort weiter."; }
  echo "$aus" | sed -n 's/^Total transferred file size: \([0-9.,]*\).*/  übertragen: \1 Byte/p'
}
# Vast.ai-Abbilder haben ihr Python an verschiedenen Stellen
PY='for p in '"${VAST_PYTHON:-/venv/main/bin/python /opt/conda/bin/python /opt/venv/bin/python python3}"'; do "$p" -c "import torch, numpy" 2>/dev/null && break; p=; done; [ -n "$p" ] || { echo "Dort fehlt PyTorch oder numpy. Nimm bei Vast.ai die Vorlage „PyTorch“." >&2; exit 1; }'
LAEUFT='[ -f '"$F"'/pid ] && kill -0 "$(cat '"$F"'/pid)" 2>/dev/null'

hier_steht() {   # rechnet hier gerade nichts, und soll auch nichts anlaufen?
  python3 - "$O" <<'P' || nein 'Hier läuft das Training noch. Bitte zuerst im Reiter „Live KI Training“ auf Pause drücken.'
import json, os, sys
o = sys.argv[1]
def lies(n):
    try: return json.load(open(f"{o}/{n}"))
    except (OSError, ValueError): return {}
sys.exit(1 if lies("wunsch.json").get("Aktiv") or os.path.exists(f"{o}/grafikkarte.json") else 0)
P
}
summe() { [ -f "$1" ] && sha256sum "$1" | cut -d' ' -f1 || echo keiner; }

case "${1:-hilfe}" in
schluessel)
  [ -f "$S" ] || ssh-keygen -q -t ed25519 -N "" -C mietrechner -f "$S"
  echo "Diese eine Zeile bei Vast.ai unter Keys > SSH Keys > +New einfügen:"; echo; cat "$S.pub" ;;
verbinden)
  [ -f "$S" ] || nein "Erst einen Schlüssel anlegen: vast.sh schluessel"
  [[ "${2:-}" =~ -p\ *([0-9]+) ]] || nein 'So: vast.sh verbinden "ssh -p PORT root@IP"'; PORT=${BASH_REMATCH[1]}
  [[ "$2" =~ ([A-Za-z0-9_]+@[A-Za-z0-9.-]+) ]] || nein "In der Zeile fehlt root@IP"; WER=${BASH_REMATCH[1]}
  fern "$PY; mkdir -p $F/stand/kurse $F/k; \$p -c 'import torch; n=torch.cuda.device_count(); print(\"Verbunden.\", n, \"Karte(n):\", \", \".join(torch.cuda.get_device_name(i) for i in range(n)) or \"keine\")'; command -v rsync >/dev/null || (apt-get update -qq && apt-get install -y -qq rsync) >/dev/null" || nein "Keine Verbindung. Läuft die Instanz, und steht dein öffentlicher SSH-Schlüssel im Vast.ai-Konto?"
  echo "$PORT $WER" > "$V/adresse" ;;
hin)
  adresse; [[ "${2:-}" =~ ^(kurse|laufend)$ ]] || hier_steht
  ls "$O"/kurse/*.v6 >/dev/null 2>&1 || nein "Hier liegen noch keine Kurse mit Umsatz. Das Training einmal kurz hier starten, dann holt es sie."
  fern "$LAEUFT" && nein "Drüben läuft das Training schon. Erst: vast.sh halt"
  fern "mkdir -p $F/stand/kurse $F/k" || nein "Der Rechner ist nicht erreichbar. Läuft die Instanz noch?"
  kopie --delete --exclude __pycache__ --include '*.py' --exclude '*' "$HIER/" "$WER:$F/k/"
  kopie --delete --include '*.v6' --include kurse.json --exclude '*' "$O/kurse/" "$WER:$F/stand/kurse/"
  [ "${2:-}" = kurse ] && { rm -f "$V/geschickt"; echo "Kurse und Programm sind da, der gelernte Stand blieb hier."; exit 0; }
  if [ -f "$O/stand.pt" ]; then
    # Ein Stand drüben, den es hier nicht gibt, wird nicht überschrieben
    da=$(fern "[ -f $F/stand/stand.pt ] && sha256sum $F/stand/stand.pt | cut -d' ' -f1 || echo keiner")
    case "$da" in keiner|"$(summe "$O/stand.pt")"|"$(cat "$V/geholt" 2>/dev/null || echo -)") ;; *) nein "Drüben liegt ein Stand, der hier noch nicht angekommen ist. Erst: vast.sh her" ;; esac
    kopie "$O/stand.pt" "$WER:$F/stand/"
  fi
  summe "$O/stand.pt" > "$V/geschickt"; echo "Angekommen. Weiter mit: vast.sh start" ;;
start)
  adresse
  fern "$LAEUFT" && nein "Drüben läuft das Training schon."
  [ -f "$O/stand.pt" ] && [ ! -f "$V/geschickt" ] && nein "Drüben fehlt dein gelernter Stand, es finge bei null an. Erst: vast.sh hin"
  fern "$PY; cd $F && rm -f stand/halt && { CUDA_VISIBLE_DEVICES=0 KI_STAND=$F/stand KI_KURSE=$F/stand/kurse ${KI_SEKUNDEN:+KI_SEKUNDEN=$KI_SEKUNDEN} PYTHONDONTWRITEBYTECODE=1 nohup setsid \$p k/trainieren.py > training.txt 2>&1 < /dev/null & echo \$! > pid; }; sleep 5; $LAEUFT || { tail -5 training.txt; exit 1; }"
  echo "Gestartet. Es läuft weiter, auch wenn du hier zumachst." ;;
test)
  adresse; var=${2:-}; [[ "$var" =~ ^[a-z+,]*$ ]] || nein "Nur Namen mit Komma, zum Beispiel ohne,vix,alle"
  fern "$PY; k=\$(\$p -c 'import torch; print(1 if torch.cuda.device_count() > 1 else 0)'); $LAEUFT && [ \$k = 0 ] && echo 'Nur eine Karte: Training und Test bremsen sich gegenseitig.'; cd $F && { VAR='$var' CUDA_VISIBLE_DEVICES=\$k KI_STAND=$F/stand KI_KURSE=$F/stand/kurse PYTHONDONTWRITEBYTECODE=1 nohup setsid \$p -u k/eingaben_messen.py ki > test.txt 2>&1 < /dev/null & }; sleep 1"
  echo "Test gestartet. Ergebnis mit: vast.sh stand" ;;
handeln)
  adresse; U="KI_STAND=$F/stand KI_KURSE=$F/stand/kurse PYTHONDONTWRITEBYTECODE=1"
  case "${2:-}" in
  stand) fern "$PY; $LAEUFT && echo läuft || echo steht; cd $F; grep -v 'Warn\|warn' handeln.txt | tail -4; ls stand/handeln/gross/*.json 2>/dev/null | wc -l; $U \$p k/handeln_gross.py tabelle; nvidia-smi --query-gpu=utilization.gpu,memory.used --format=csv,noheader"; exit 0 ;;
  her) mkdir -p "$O/handeln/gross"; kopie --include '*.json' --include '*.pt' --exclude '*' "$WER:$F/stand/handeln/gross/" "$O/handeln/gross/"; echo "Liegt in $O/handeln/gross"; exit 0 ;;
  ende) [[ "${3:-}" =~ ^[a-z]+-[0-9]+-[a-z]+$ ]] || nein "Welche Variante? Zum Beispiel: vast.sh handeln ende beides-64-gross"; was="ende $3" ;;
  "") was= ;;
  *) nein "So: vast.sh handeln [ende VARIANTE | stand | her]" ;;
  esac
  fern "$LAEUFT" && nein "Drüben läuft schon etwas. Erst: vast.sh halt"
  fern "$PY; cd $F && rm -f stand/halt && { $U KI_JE=${KI_JE:-3} nohup setsid \$p -u k/handeln_gross.py $was > handeln.txt 2>&1 < /dev/null & echo \$! > pid; }; sleep 5; $LAEUFT || { tail -5 handeln.txt; exit 1; }"
  echo "Gestartet. Zwischenstand mit: vast.sh handeln stand" ;;
stand)
  adresse
  fern "$LAEUFT && echo 'Training: läuft' || echo 'Training: steht'; tail -3 $F/training.txt 2>/dev/null; echo ---; cat $F/stand/anzeige.json 2>/dev/null; echo; echo ---; grep -v 'Warn\|attn' $F/test.txt 2>/dev/null | tail -60" | python3 -c '
import json, sys
kopf, anzeige, test = (sys.stdin.read().split("---\n") + ["", ""])[:3]
print(kopf.strip())
try:
    a = json.loads(anzeige); m = a.get("meister")
    print("%s, Herausforderer Nr. %s, %.1f Stunden gerechnet, %s Beispiele je Sekunde" % (a["phase"], a["nr"], a["sekunden"] / 3600, a.get("tempo")))
    if m: h = m["handel"]["ki"]; print("Meister Fassung %s: Geldtest %+.1f %%, Halten bei gleichem Rückschlag %+.1f %%, Differenz %+.1f Punkte" % (m["nr"], h["ertrag"], h["halten_gleich"], h["ertrag"] - h["halten_gleich"]))
except (ValueError, KeyError, TypeError): print("Noch keine Anzeige.")
if test.strip(): print("Test:\n" + test.strip())' ;;
halt)
  adresse
  fern "$LAEUFT || { echo 'Es läuft nichts.'; exit 0; }; touch $F/stand/halt; for i in \$(seq 120); do $LAEUFT || { echo 'Gesichert und angehalten.'; exit 0; }; sleep 1; done; echo 'Es sichert nach zwei Minuten immer noch.' >&2; exit 1" ;;
her)
  adresse; N="$V/neu"; rm -rf "$N"; mkdir -p "$N"
  fern "[ -f $F/stand/stand.pt ]" || nein "Drüben liegt noch kein Stand, oder der Rechner ist nicht erreichbar."
  kopie "$WER:$F/stand/stand.pt" "$N/fremd.pt"
  docker run --rm --network none --read-only --cap-drop ALL --security-opt no-new-privileges --memory 6g --user "$(id -u):$(id -g)" -e HOME=/tmp --tmpfs /tmp -v "$HIER/stand_pruefen.py:/p.py:ro" -v "$N:/n" --entrypoint python3 "$ABBILD" /p.py /n/fremd.pt /n/stand.pt || nein "Der Stand wurde nicht übernommen."
  liegt="Er liegt geprüft in $N/stand.pt."
  if [ "${2:-}" != ersetzen ] && [ "$(summe "$O/stand.pt")" != "$(cat "$V/geschickt" 2>/dev/null)" ]; then nein "Hier wurde inzwischen selbst weitergelernt. Nichts überschrieben. $liegt Trotzdem einsetzen: vast.sh her ersetzen"; fi
  hier_steht || nein "$liegt"
  if [ -f "$O/stand.pt" ]; then B="$V/vorher-$(date +%Y%m%d-%H%M%S)"; mkdir -p "$B"; cp -p "$O/stand.pt" "$B/"; echo "Der alte Stand ist aufgehoben: $B"; fi
  cp "$N/stand.pt" "$O/stand.pt.neu"; mv "$O/stand.pt.neu" "$O/stand.pt"
  summe "$O/stand.pt" > "$V/geschickt"; summe "$N/fremd.pt" > "$V/geholt"
  echo "Eingesetzt. Beim nächsten Start auf der Seite schätzt der Meister alle Aktien neu." ;;
*) sed -n '2,15p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' ;;
esac
