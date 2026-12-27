"""Die zweite Karte nie leer stehen lassen: lernen_dauernd.py JE_KARTE (Ordner in KI_STAND, dort „halt“ anlegen zum Aufhören).

Wartet auf r5, misst dann neue Ideen (r6), die fünf besten mit zwölf frischen Netzen nach (r7) und sucht danach endlos rund um die besten weiter;
jede dritte Runde ist wieder eine Nachmessung. Ausgewählt wird nur nach den Auswahljahren beider Zeiträume, nie nach dem Test.
Was wann lief, steht in lern/geschichte.txt."""
import glob, json, os, random, subprocess, sys, time

ort, hier, je = os.environ["KI_STAND"], os.path.dirname(os.path.abspath(__file__)), sys.argv[1]
B = "kurz=2,breite=192,lagen=2,misch=4,schritte=5000,geduld=1200,netze=6"
IDEEN = ["misch=8", "spalten=0.1", "rauschen=0.2", "marktrauschen=0.5", "tageanteil=0.7", "klein=0.3", "jung=8", "stueck=4,kurz=4", "stueck=4,kurz=3", "los=4096", "los=256", "bremse=1",
         "lagen=3", "ausfall=0.1", "breite=64"]
WERTE = dict(misch=[1, 2, 3, 4, 6, 8, 12], breite=[64, 96, 128, 160, 192, 256], lagen=[1, 2, 3, 4], ausfall=[.1, .15, .2, .3, .4], tempo=[5e-5, 7e-5, 1e-4, 1.5e-4, 2e-4], los=[256, 512, 1024, 2048, 4096],
             bremse=[.01, .05, .1, .3, 1], spalten=[0, .05, .1, .2], rauschen=[0, .1, .2, .4], marktrauschen=[0, .25, .5, 1], tageanteil=[0, .5, .7, .85], klein=[0, .1, .3, 1], jung=[0, 5, 8, 15])


def lesen(n): return dict(x.split("=") for x in n.split(",") if "=" in x)
def name(d): return ",".join(f"{k}={v}" for k, v in d.items())
def kern(d): return tuple(sorted((k, float(v)) for k, v in d.items() if k not in ("wurf", "netze", "schritte", "geduld")))


def rangliste():
    d = {}
    for f in glob.glob(f"{ort}/r*.jsonl"):
        for x in map(json.loads, open(f)):
            q = lesen(x["name"])
            if q.get("kurz"):
                d.setdefault(kern(q), {}).setdefault(x["zeit"], []).append((x, q))
    aus = []
    for z in d.values():
        if len(z) == 2:   # eine Nachmessung mit frischen Netzen gilt mehr als der Wert, mit dem ausgewählt wurde
            w = {k: next((x for x in v if x[1].get("wurf")), v[0]) for k, v in z.items()}
            aus.append((sum(x[0]["pruef"] for x in w.values()) / 2, w["neu"][1], bool(w["neu"][1].get("wurf")), {k: (x[0]["pruef"], x[0]["test"], x[0]["fremd"]) for k, x in w.items()}))
    return sorted(aus, key=lambda x: -x[0])


def sagen(t):
    print(t, flush=True)
    with open(f"{ort}/geschichte.txt", "a") as f:
        f.write(time.strftime("%d.%m. %H:%M UTC ") + t + "\n")


def runde(nr, namen):
    sagen(f"Runde {nr}: {len(namen)} Verfahren, je zwei Zeiträume: " + " | ".join(namen))
    subprocess.run([sys.executable, "-u", f"{hier}/lernen_runde.py", f"r{nr}", je], input="\n".join(namen), text=True, check=True)
    r = rangliste()
    sagen(f"Runde {nr} fertig. Beste bisher: " + " | ".join(f"{n:.2f}{' nachgemessen' if g else ''} {name(q)} {w}" for n, q, g, w in r[:4]))


nr = 6
while not os.path.exists(f"{ort}/r5.fertig"):
    time.sleep(10)
while os.path.exists(f"{ort}/r{nr}.fertig"):
    nr += 1
while not os.path.exists(f"{ort}/halt"):
    r = rangliste()
    if nr == 6:
        liste = [name({**lesen(B), **lesen(i)}) for i in IDEEN]
    elif nr % 3 == 1:
        liste = [name({**q, "netze": 12, "wurf": 100}) for _, q, g, _ in r[:8] if not g][:5] or [name({**r[0][1], "netze": 12, "wurf": 100 + nr})]
    else:
        w, da, liste = random.Random(nr), {kern(q) for _, q, _, _ in r}, []
        for _ in range(3000):
            q = {k: v for k, v in w.choice(r[:4])[1].items() if k != "wurf"} | {"netze": 6}
            for k in w.sample(list(WERTE), w.choice([1, 2, 2, 3])):
                q[k] = w.choice(WERTE[k])
            if kern(q) not in da:
                da.add(kern(q)); liste.append(name(q))
            if len(liste) == 12:
                break
    runde(nr, liste)
    if os.path.exists(f"{ort}/r{nr}.jsonl") is False:
        sagen(f"Runde {nr} brachte kein einziges Ergebnis, Schluss."); break
    nr += 1
