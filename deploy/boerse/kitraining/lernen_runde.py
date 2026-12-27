"""Viele Lernverfahren auf allen Karten nacheinander messen: lernen_runde.py RUNDE JE_KARTE < liste.txt. Schon Gemessenes wird übersprungen.

Ergebnisse stehen in lern/RUNDE.jsonl, Fehler in lern/RUNDE.fehler."""
import json, os, queue, subprocess, sys, threading
import torch

runde, je = sys.argv[1], int(sys.argv[2])
hier, ort = os.path.dirname(os.path.abspath(__file__)), os.environ["KI_STAND"]
fertig = set()
if os.path.exists(f"{ort}/{runde}.jsonl"):
    fertig = {(x["name"], x["zeit"]) for x in map(json.loads, open(f"{ort}/{runde}.jsonl"))}
q, schloss = queue.Queue(), threading.Lock()
for name in dict.fromkeys(z.strip() for z in sys.stdin if z.strip()):
    for zeit in ("neu", "alt"):
        if (name, zeit) not in fertig:
            q.put((name, zeit))


def arbeiten(karte):
    while True:
        try:
            name, zeit = q.get_nowait()
        except queue.Empty:
            return
        p = subprocess.run([sys.executable, f"{hier}/lernen_messen.py", name], capture_output=True, text=True, env={**os.environ, "CUDA_VISIBLE_DEVICES": str(karte), "KI_ZEIT": zeit})
        z = [x[9:] for x in p.stdout.splitlines() if x.startswith("ERGEBNIS ")]
        with schloss, open(f"{ort}/{runde}.jsonl" if z else f"{ort}/{runde}.fehler", "a") as f:
            f.write(z[0] + "\n" if z else f"{name} {zeit}: {p.stderr[-600:]}\n")


# Eine Auswahl von außen gilt weiter, sonst rechnete eine Messung neben dem Training auf derselben Karte
karten = [k for k in os.environ.get("CUDA_VISIBLE_DEVICES", "").split(",") if k] or range(torch.cuda.device_count())
w = [threading.Thread(target=arbeiten, args=(k,)) for k in karten for _ in range(je)]
[x.start() for x in w]
[x.join() for x in w]
if not w:
    sys.exit("Keine Grafikkarte gefunden")
open(f"{ort}/{runde}.fertig", "w").close()
