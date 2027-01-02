"""Warteschlange für gemietete Karten: Jedes Netz ist ein eigener kleiner Auftrag, so steht bis zum Schluss keine Karte still.

  reihe.py dazu ORDNER VARIANTEN NETZE [JAHRE] [RANG]   einreihen, zum Beispiel: reihe.py dazu evolution auswahl-gleich-8 8. Kleiner Rang kommt zuerst
  reihe.py laufen JE_KARTE                              arbeiten, bis nichts mehr wartet. Auch während es läuft, darf eingereiht werden
  reihe.py stand                                        was wartet, läuft und fertig ist

ORDNER beginnt mit „gross“ (handeln_gross.py) oder „evolution“ (evolution.py), endet er auf „-gemischt“, sind die Tage gemischt (Gegenprobe).
Weitere Wörter im Namen, mit Strich verbunden: geduld = jeder Handel kostet 0,25 statt 0,1 %, lang = Kurse seit 1990 (kurse_lang.py),
zwei / monat = nur alle zwei / vier Wochen entscheiden, rang = zusätzlich der Platz der Aktie unter allen am selben Tag,
sicher = über die Hälfte gefallene Aktien nie bevorzugen, ruhig = belohnt wird nur, was nicht bloß von mehr Risiko kommt (beides nur gross).
JAHRE mit Komma, „ende“ rechnet ab 2024, „heute“ lernt bis 2024, hört nach 2025/26 auf und ist für neue Tage gedacht (nichts zu messen). Die Gewichte liegen je Netz in ORDNER/netze. Wer das letzte Netz einer Gruppe fertig hat, misst den
Durchschnitt und schreibt ORDNER/VARIANTE-JAHR.json. Ein Absturz kostet nur dieses eine Netz, es kommt noch zweimal dran.
"""
import glob, json, os, signal, subprocess, sys, time

STAND = os.environ.get("KI_STAND", "/stand")
R = f"{STAND}/reihe"
WARTET, LAEUFT, KAPUTT = f"{R}/wartet", f"{R}/laeuft", f"{R}/kaputt"
ALLE = (2012, 2014, 2016, 2018, 2020, 2022)
FRUEH = (2000, 2002, 2004, 2006, 2008, 2010)   # nur mit „lang“
REGELN = ("gefallene", "gestiegene", "unruhige", "markttief")
ZUSATZ = ("gemischt", "geduld", "lang", "rang", "zwei", "monat", "sicher", "ruhig")
art = lambda ort: (ort.startswith("evolution"), *(x in ort.split("-") for x in ZUSATZ))


def dauer(ort, v):
    """Grobe Dauer, nur für die Reihenfolge: Langes zuerst, Kurzes füllt am Ende die Lücken."""
    if v in REGELN:
        return 0
    x = v.split("-")
    return (4 if x[2] == "32" else 3) if ort.startswith("evolution") else (1 if x[0] in ("halten", "takt") else 3) * (2 if x[2] == "gross" else 1) * {"16": 2, "32": 2, "64": 2, "128": 3, "256": 3}[x[1]]


def dazu(ort, varianten, netze, jahre=None, rang="5"):
    for d in (WARTET, LAEUFT, KAPUTT, f"{STAND}/handeln/{ort}/netze"):
        os.makedirs(d, exist_ok=True)
    n = 0
    for v in varianten.split(","):
        for j in ((FRUEH + ALLE if "lang" in ort.split("-") else ALLE) if not jahre or jahre == "alle" else [{"ende": 2024, "heute": 2027}.get(x) or int(x) for x in jahre.split(",")]):
            if os.path.exists(f"{STAND}/handeln/{ort}/{v}-{j}.json"):
                continue
            zahl = 1 if v in REGELN else int(netze)
            for s in range(1, zahl + 1):
                name = f"{int(rang)}_{99 - dauer(ort, v):02d}_{s:02d}_{ort}_{v}_{j}.json"
                if not any(os.path.exists(f"{d}/{name}") for d in (WARTET, LAEUFT)):
                    with open(f"{R}/{name}.neu", "w") as f:
                        json.dump(dict(ort=ort, variante=v, jahr=j, s=s, netze=zahl, versuch=0), f)
                    os.replace(f"{R}/{name}.neu", f"{WARTET}/{name}"); n += 1
    print(n, "Aufträge eingereiht")


def nehmen(meine):
    """Der nächste Auftrag. Bevorzugt werden solche mit denselben Kursen und demselben Programm, sonst müsste der Arbeiter neu laden."""
    l = sorted(os.listdir(WARTET))
    if not l:
        return None
    rang = l[0].split("_")[0]
    for x in sorted(l, key=lambda x: (x.split("_")[0] != rang, art(x.split("_")[3]) != meine, x)):
        try:
            os.rename(f"{WARTET}/{x}", f"{LAEUFT}/{x}")
            return x
        except FileNotFoundError:
            continue
    return None


def welt(ort):
    """Kurse und Programme so laden, wie es der Name des Ordners verlangt. Zurück: Markt, Programm (Handels-KI oder Evolutions-KI), trainieren, handeln_gross."""
    evo, gemischt, geduld, lang, rang, zwei, monat, sicher, ruhig = art(ort)
    os.environ["KI_GEGENPROBE"] = "1" if gemischt else "0"
    os.environ["KI_TAKT"] = "20" if monat else "10" if zwei else "5"
    if lang:
        os.environ["KI_KURSE"] = os.environ.get("KI_KURSE", f"{STAND}/kurse").rstrip("/").removesuffix("-lang") + "-lang"
    elif "KI_KURSE" in os.environ:
        os.environ["KI_KURSE"] = os.environ["KI_KURSE"].removesuffix("-lang")
    import torch, trainieren as t, handeln_lernen as h, handeln_gross as g
    p = g
    if geduld:
        h.KOSTEN = .0025
    if evo:
        import evolution as p
    m = h.Markt(t.Daten())
    g.SPERRE, g.RUHIG = m.L if sicher else None, ruhig
    # Platz auf kleinen Karten: Merkmale mit halber Genauigkeit, was nur die Schwankungs-KI braucht, fällt weg
    m.d.H = m.d.Y = m.d.ziel = None
    m.d.X = m.d.X.half()
    if rang:
        m.d.X = torch.cat([m.d.X, raenge(m, t, torch)], 1); m.d.F = m.d.X.shape[1]
    if torch.cuda.is_available():
        torch.cuda.empty_cache()
    return m, p, t, g


def raenge(m, t, torch):
    """Je Tag und Region: Wo steht die Aktie unter allen? −1 = am niedrigsten, 1 = am höchsten. Nur für Merkmale, in denen sich Aktien unterscheiden."""
    X, aus = m.d.X, []
    tafeln = []
    for reg in ("US", "EU"):
        nr = [i for i in m.d.info if t.region(i["symbol"]) == reg]
        T = torch.full((t.TAFEL, len(nr)), -1, device=X.device)
        for j, i in enumerate(nr):
            T[torch.from_numpy(i["d"]).to(X.device), j] = torch.arange(i["ab"], i["ab"] + i["n"], device=X.device)
        tafeln.append(T[(T >= 0).sum(1) >= 20])
    for c in range(X.shape[1]):
        neu, T = torch.zeros(len(X), device=X.device, dtype=X.dtype), tafeln[0]
        z = T[len(T) // 2]; z = z[z >= 0]
        if X[z, c].float().std() < 1e-4:
            continue        # Gesamtmarkt und Angstindex: für alle gleich
        for T in tafeln:
            da = T >= 0
            w = torch.where(da, X[T.clamp(min=0), c].float(), torch.inf)
            r = w.argsort(1).argsort(1).float() / (da.sum(1, keepdim=True) - 1).clamp(min=1) * 2 - 1
            neu[T[da]] = r[da].to(X.dtype)
        aus.append(neu)
    return torch.stack(aus, 1)


def arbeiter(erster):
    with open(f"{LAEUFT}/{erster}") as f:
        a = json.load(f)
    meine = art(a["ort"])
    import torch
    m, p, t, g = welt(a["ort"])
    signal.signal(signal.SIGTERM, t.anhalten)
    torch.set_num_threads(2); torch.backends.cuda.matmul.allow_tf32 = True
    x = erster
    while x:
        with open(f"{LAEUFT}/{x}") as f:
            a = json.load(f)
        if art(a["ort"]) != meine:      # andere Kurse oder anderes Programm: frisch anfangen
            print("NIMMT", x, flush=True)
            os.execv(sys.executable, [sys.executable, "-u", __file__, "arbeiter", x])
        print("NIMMT", x, flush=True)
        ort, v, j, uhr = f"{STAND}/handeln/{a['ort']}", a["variante"], a["jahr"], time.time()
        datei = lambda s: f"{ort}/netze/{v}-{j}-{s}.pt"
        os.makedirs(f"{ort}/netze", exist_ok=True)
        if not os.path.exists(datei(a["s"])):
            e = (None, []) if v in REGELN else p.lernen(m, v, j, a["s"])
            if e is None:
                os.rename(f"{LAEUFT}/{x}", f"{WARTET}/{x}"); return
            torch.save(dict(gewichte=e[0], note=e[1], sekunden=round(time.time() - uhr)), datei(a["s"]) + ".neu"); os.replace(datei(a["s"]) + ".neu", datei(a["s"]))
        if all(os.path.exists(datei(s)) for s in range(1, a["netze"] + 1)) and not os.path.exists(f"{ort}/{v}-{j}.json"):
            l = [torch.load(datei(s), map_location=g.G, weights_only=True) for s in range(1, a["netze"] + 1)]
            e = dict(variante=v, jahr=j, netze=[y["note"] for y in l], test=[], fremd=[]) if j == 2027 else g.messen(m, v, j, j == 2024, [(y["gewichte"], y["note"]) for y in l], *([p.spieler] if meine[0] else []))
            e["sekunden"] = sum(y["sekunden"] for y in l)
            with open(f"{ort}/{v}-{j}.neu{os.getpid()}", "w") as f:
                json.dump(e, f)
            os.replace(f.name, f"{ort}/{v}-{j}.json")
            print(f"{a['ort']} {v} {j}: fertig" if j == 2027 else f"{a['ort']} {v} {j}: gegen Halten {g.guete(e['test'])[0]:+.2f} ± {g.guete(e['test'])[1]:.2f}, {e['sekunden']} s", flush=True)
        os.remove(f"{LAEUFT}/{x}")
        x = None if t.soll_halten() else nehmen(meine)


def laufen(je):
    for d in (WARTET, LAEUFT, KAPUTT):
        os.makedirs(d, exist_ok=True)
    for x in os.listdir(LAEUFT):   # Reste eines Abbruchs
        os.rename(f"{LAEUFT}/{x}", f"{WARTET}/{x}")
    karten = [z for z in subprocess.run(["nvidia-smi", "--query-gpu=index", "--format=csv,noheader"], capture_output=True, text=True).stdout.split()] if not os.environ.get("KI_OHNE_KARTE") else [""]
    plaetze, halt = {(k, n): None for n in range(int(je)) for k in karten}, []
    signal.signal(signal.SIGTERM, lambda *_: halt.append(1))
    while True:
        halten = halt or os.path.exists(f"{STAND}/halt")
        for platz, w in plaetze.items():
            if w and w[0].poll() is not None:
                with open(w[1]) as f:
                    genommen = [z.split()[1] for z in f if z.startswith("NIMMT ")] or [w[2]]
                x = genommen[-1]
                if w[0].returncode and os.path.exists(f"{LAEUFT}/{x}"):
                    with open(f"{LAEUFT}/{x}") as f:
                        a = json.load(f)
                    a["versuch"] += 1
                    with open(f"{LAEUFT}/{x}", "w") as f:
                        json.dump(a, f)
                    os.rename(f"{LAEUFT}/{x}", f"{WARTET if a['versuch'] < 3 else KAPUTT}/{x}")
                    with open(w[1]) as f:
                        print(f"ABGEBROCHEN (Versuch {a['versuch']}) {x}:", f.read()[-400:], flush=True)
                plaetze[platz] = w = None
            if not w and not halten:
                x = nehmen(None)
                if x:
                    log = f"{R}/arbeiter-{platz[0]}-{platz[1]}.txt"
                    with open(log, "w") as f:
                        plaetze[platz] = (subprocess.Popen([sys.executable, "-u", __file__, "arbeiter", x], stdout=f, stderr=subprocess.STDOUT, env={**os.environ, "CUDA_VISIBLE_DEVICES": platz[0]}), log, x)
        if halten:
            [w[0].terminate() for w in plaetze.values() if w and w[0].poll() is None]
        if not any(plaetze.values()) and (halten or not os.listdir(WARTET)):
            break
        time.sleep(2)
    print("Angehalten" if halten else "Fertig", flush=True)


def stand():
    z = lambda d: len(os.listdir(d)) if os.path.isdir(d) else 0
    print(f"wartet {z(WARTET)}, läuft {z(LAEUFT)}, aufgegeben {z(KAPUTT)}, Netze fertig {len(glob.glob(f'{STAND}/handeln/*/netze/*.pt'))}")


if __name__ == "__main__":
    dict(dazu=dazu, laufen=laufen, arbeiter=arbeiter, stand=stand)[sys.argv[1]](*sys.argv[2:])
