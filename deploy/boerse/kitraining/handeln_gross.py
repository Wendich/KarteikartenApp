"""Große Suche für zwei gemietete Karten: Netze, die selbst handeln und gegen volles Halten gewinnen sollen (Aufruf: vast.sh handeln).

Anders als handeln_lernen.py: Dort wurde nur belohnt, wann innerhalb von acht Wochen mehr Geld besser ist, nie, überhaupt investiert zu sein.
Hier ist volles Halten der Startpunkt und das Maß, gelernt werden nur Abweichungen davon:
  halten    jede Aktie voll drin, das Netz darf Geld herausnehmen
  auswahl   immer alles angelegt, das Netz verteilt es auf die Aktien (ein Drittel bis das Dreifache des Üblichen)
  beides    verteilen und herausnehmen
Dazu Blick zurück (16, 64, 256 Tage) und Größe (klein, gross). Jede Variante lernt sechsmal neu: lernen bis J−3, aufhören nach J−2 und J−1,
geprüft an J und J+1, J = 2012, 2014 … 2022. Über die Variante entscheiden nur diese zwölf Jahre. Erst die gewählte rechnet „ende“: ab 2024.

Achtung: Es gibt in den Kursen nur Firmen, die heute noch leben. „auswahl“ sieht deshalb zu gut aus und muss die einfachen Regeln schlagen, die mitlaufen.
Und ab 2024 wurde schon oft gemessen: Ein ehrlicher letzter Beweis sind nur neue Tage nach dem Training.
Die Umrechnung der Schwankung (d.basis) kennt Jahre bis 2021. Sie gewichtet nur die Lernbeispiele, das Netz sieht sie nicht.

  handeln_gross.py                 alle Varianten auf allen Karten, KI_JE Arbeiter je Karte. Fertiges wird übersprungen, Abbrechen ist erlaubt
  handeln_gross.py ende VARIANTE   die gewählte Variante ab 2024, acht Netze, Gewichte werden aufgehoben
  handeln_gross.py tabelle         Ergebnis als Tabelle
"""
import copy, glob, json, math, os, signal, subprocess, sys, time
import numpy as np
import torch
import torch.nn as nn
import trainieren as t
import handeln_lernen as h

G, W = t.G, h.WOCHE
ORT = f"{t.STAND}/handeln/gross"
JAHRE = [int(x) for x in os.environ.get("KI_JAHRE", "2012,2014,2016,2018,2020,2022").split(",")]
VARIANTEN = os.environ.get("KI_VARIANTEN", ",".join(f"{z}-{b}-{g}" for g in ("klein", "gross") for b in (16, 64, 256) for z in ("halten", "auswahl", "beides"))).split(",")
REGELN = ("gefallene", "gestiegene", "unruhige", "markttief")
NETZE, SCHRITTE, JE, GEDULD = int(os.environ.get("KI_NETZE", 3)), int(os.environ.get("KI_SCHRITTE", 3000)), int(os.environ.get("KI_PRUEFEN", 100)), 8
STUECKE, WOCHEN, ZAHL = int(os.environ.get("KI_STUECKE", 6)), 26, 64


class Netz(nn.Module):
    def __init__(s, F, name):
        super().__init__()
        s.ziel, blick, gross = name.split("-")
        s.blick = int(blick)
        s.p = {16: 4, 64: 8, 256: 16}[s.blick]
        b, lagen, aus = (256, 4, .2) if gross == "gross" else (96, 2, .2)
        lage = lambda: nn.TransformerEncoderLayer(b, 8, b * 3, aus, "gelu", batch_first=True, norm_first=True)
        s.ein, s.ort, s.zeit = nn.Linear(F * s.p, b), nn.Parameter(torch.randn(1, s.blick // s.p, b) * .02), nn.ModuleList(lage() for _ in range(lagen))
        s.quer = nn.ModuleList(lage() for _ in range(2)) if s.ziel != "halten" else []
        s.norm, s.aus = nn.LayerNorm(b), nn.Linear(b, 2)
        nn.init.zeros_(s.aus.weight); nn.init.zeros_(s.aus.bias)
        s.fern = torch.arange(-s.blick + 1, 1, device=G)

    def forward(s, X, Z):
        """Z: Wochen x Aktien, Zeilen in den Merkmalen. Heraus kommt das Geld je Aktie, 1 = so viel wie beim Halten."""
        da = Z >= 0
        x = X[Z.clamp(min=s.blick)[..., None] + s.fern]
        g, n = Z.shape
        with torch.autocast("cuda", torch.bfloat16, enabled=G == "cuda"):
            z = s.ein(x.reshape(g * n, s.blick // s.p, -1)) + s.ort
            for b in s.zeit:
                z = b(z)
            z = (z.mean(1) + z[:, -1]).reshape(g, n, -1)
            for b in s.quer:
                z = b(z, src_key_padding_mask=~(da | ~da.any(1, keepdim=True)))
            o = s.aus(s.norm(z))
        o = o.float()
        drin = torch.sigmoid(o[..., 0] + 2)
        if s.ziel == "halten":
            return drin
        v = verteilen(torch.exp(torch.tanh(o[..., 1]) * math.log(3)), da)
        return v if s.ziel == "auswahl" else v * drin


def verteilen(v, da):
    v = v * da
    return v / (v.sum(1, keepdim=True) / da.sum(1, keepdim=True).clamp(min=1)).clamp(min=1e-6)


def nur(m, fremd):
    """Dieselben Tafeln mit nur den bekannten oder nur den nie gesehenen Aktien. Verteilt wird dann auch nur unter ihnen."""
    n = copy.copy(m)
    n.tafeln = [dict(k, T=k["T"][:, k["fremd"] == fremd], fremd=k["fremd"][k["fremd"] == fremd]) for k in m.tafeln]
    return n


def verlust(netz, m, w, bis):
    k = m.tafeln[int(w.integers(len(m.tafeln)))]
    ende = int(np.searchsorted(k["tage"], bis)) - WOCHEN * W - 2
    for _ in range(200):
        ab = int(w.integers(0, max(1, ende)))
        Z = k["T"][ab:ab + WOCHEN * W:W]
        gut = torch.nonzero((Z >= 0).all(0))[:, 0]
        if len(gut) >= 20:
            break
    else:
        raise RuntimeError("Zu wenige Aktien in den Lernjahren")
    Z = Z[:, gut[torch.from_numpy(w.permutation(len(gut))[:ZAHL]).to(G)]]
    a, s = netz(m.d.X, Z), (m.d.basis[Z][..., 1].exp() * math.sqrt(W)).clamp(min=.005)
    return ((1 - a) * m.R[Z] / s).mean() + ((a[1:] - a[:-1]).abs() / s[1:]).mean() * h.KOSTEN


def punkte(m, wahl, von, bis):
    """Je Zwei-Monats-Abschnitt: Tag, Ergebnis, volles Halten, gleich viel Geld gehalten, Anteil, Umsatz. Beide Regionen gemittelt."""
    g = []
    with torch.no_grad():
        for x in sorted(h.spielen(m, wahl, von, bis, None)):
            if g and x[0] - g[-1][0][0] < 30:
                g[-1].append(x)
            else:
                g.append([x])
    return [[round(float(y), 4) for y in np.mean(x, 0)] for x in g]


def guete(l, spalte=2):
    x = np.array(l)
    x = x[:, 1] - x[:, spalte]
    return float(x.mean()), float(2 * x.std(ddof=1) / math.sqrt(len(x)))


def regel(m, was):
    if was == "markttief":   # Spalte 22 = Gesamtmarkt zu seinem 50-Tage-Schnitt: darüber halb drin, darunter ganz
        return lambda Z, da: (m.d.X[Z.clamp(min=0)][..., 22] < 0).float() * .5 + .5
    r = h.regel(m, was)
    return lambda Z, da: verteilen(r(Z, da), da)


def auftrag(m, name, jahr, netze, ende):
    bekannt, neu = nur(m, False), nur(m, True)
    pruef, test = (t.tag(jahr - 2), t.tag(jahr - 1, 11, 25)), (t.tag(jahr), t.tag(jahr + 2) if not ende else int(m.d.tage.max()) + 1)
    uhr, einzeln, mannschaft = time.time(), [], []
    if name in REGELN:
        wahl = lambda x: regel(x, name)
    else:
        for s in range(1, netze + 1):
            torch.manual_seed(s * 1000 + jahr); w = np.random.default_rng([s, jahr])
            netz = Netz(m.d.F, name).to(G)
            o = torch.optim.AdamW(netz.parameters(), 2e-4, weight_decay=.05)
            bestes, note, wann = None, 0., 0   # wer in den Auswahljahren nie vor dem Halten liegt, hält
            for n in range(1, SCHRITTE + 1):
                netz.train()
                for p in o.param_groups:
                    p["lr"] = 2e-4 * min(1, n / 200)
                o.zero_grad(set_to_none=True)
                for _ in range(STUECKE):
                    (verlust(netz, bekannt, w, t.tag(jahr - 3, 11, 25)) / STUECKE).backward()
                nn.utils.clip_grad_norm_(netz.parameters(), 1.); o.step()
                if n % JE == 0:
                    netz.eval()
                    x, f = guete(punkte(bekannt, lambda Z, da: netz(m.d.X, Z), *pruef))
                    if x / max(f, .05) > note:
                        bestes, note, wann = {k: v.detach().clone() for k, v in netz.state_dict().items()}, x / max(f, .05), n
                    elif n - wann >= GEDULD * JE:
                        break
                    if t.soll_halten():
                        return None
            if bestes:
                netz.load_state_dict(bestes)
                if ende:
                    torch.save(dict(variante=name, F=m.d.F, gewichte={k: v.cpu() for k, v in bestes.items()}), f"{ORT}/ende-{name}-{s}.pt")
            mannschaft.append(netz.eval() if bestes else None); einzeln.append([wann, round(note, 3)])
        wahl = lambda x: lambda Z, da: sum(n(m.d.X, Z) if n else torch.ones(Z.shape, device=G) for n in mannschaft) / len(mannschaft)
    return dict(variante=name, jahr=jahr, netze=einzeln, sekunden=round(time.time() - uhr), test=punkte(bekannt, wahl(bekannt), *test), fremd=punkte(neu, wahl(neu), *test))


def arbeiter(liste, netze, ende):
    signal.signal(signal.SIGTERM, t.anhalten)
    torch.set_num_threads(4)
    torch.backends.cuda.matmul.allow_tf32 = True
    m = h.Markt(t.Daten())
    for name, jahr in liste:
        ziel = f"{ORT}/{'ende-' if ende else ''}{name}-{jahr}"
        if t.soll_halten():
            return
        if os.path.exists(ziel + ".json"):
            continue
        try:
            os.close(os.open(ziel + ".nimmt", os.O_CREAT | os.O_EXCL))
        except FileExistsError:
            continue
        e = auftrag(m, name, jahr, netze, ende)
        if e is None:
            return
        with open(ziel + ".neu", "w") as f:
            json.dump(e, f)
        os.replace(ziel + ".neu", ziel + ".json")
        print(f"{name} {jahr}: gegen Halten {guete(e['test'])[0]:+.2f} ± {guete(e['test'])[1]:.2f}, {e['sekunden']} s", flush=True)


def tabelle():
    alle = {}
    for f in sorted(glob.glob(f"{ORT}/*.json")):
        e = json.load(open(f))
        a = alle.setdefault(("ENDE " if os.path.basename(f).startswith("ende-") else "") + e["variante"], dict(test=[], fremd=[], jahre=[]))
        a["test"] += e["test"]; a["fremd"] += e["fremd"]; a["jahre"].append(guete(e["test"])[0])
    print("Punkte je zwei Monate, ± = doppelter Fehler\n" + f"{'Variante':24}{'gegen Halten':>16}{'nie gesehene':>16}{'gleich viel Geld':>18}{'im Markt':>10}{'Zeiträume vorn':>16}")
    for n, a in sorted(alle.items(), key=lambda x: (x[0].startswith("ENDE"), -guete(x[1]["test"])[0])):
        z = lambda l, s=2: "{:+.2f} ± {:.2f}".format(*guete(l, s))
        print(f"{n:24}{z(a['test']):>16}{z(a['fremd']):>16}{z(a['test'], 3):>18}{np.mean([x[4] for x in a['test']]):>10.0%}{sum(x > 0 for x in a['jahre']):>12} / {len(a['jahre'])}")


def main():
    if sys.argv[1:2] == ["tabelle"]:
        return tabelle()
    ende = sys.argv[2] if sys.argv[1:2] == ["ende"] else None
    if ende and ende not in VARIANTEN:
        sys.exit("Diese Variante gibt es nicht: " + ende)
    liste = [(n, 2024) for n in (*REGELN, ende)] if ende else [(n, j) for n in (*REGELN, *VARIANTEN) for j in JAHRE]
    netze = 8 if ende else NETZE
    if os.environ.get("KI_ARBEITER"):
        return arbeiter(liste, netze, bool(ende))
    os.makedirs(ORT, exist_ok=True)
    for f in glob.glob(f"{ORT}/*.nimmt"):
        os.remove(f)
    karten, je = torch.cuda.device_count(), int(os.environ.get("KI_JE", 3))
    w = [subprocess.Popen([sys.executable, "-u", *sys.argv], env={**os.environ, "KI_ARBEITER": "1", **({"CUDA_VISIBLE_DEVICES": str(k)} if karten else {})})
         for _ in range(je) for k in range(max(1, karten))]
    signal.signal(signal.SIGTERM, lambda *_: [x.terminate() for x in w])
    schlecht = sum(x.wait() != 0 for x in w)
    tabelle()
    offen = sum(not os.path.exists(f"{ORT}/{'ende-' if ende else ''}{n}-{j}.json") for n, j in liste)
    print("Fertig" if not offen else f"Noch {offen} offen, {schlecht} Arbeiter mit Fehler. Derselbe Aufruf macht weiter.", flush=True)


if __name__ == "__main__":
    main()
