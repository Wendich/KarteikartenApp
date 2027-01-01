"""Versuch: ein Netz, das selbst kaufen und verkaufen lernt. Es sagt einmal je Woche je Aktie, wie viel Geld darin stecken soll (0 bis 1).

Gelernt wird direkt am Ergebnis nach Gebühren, verglichen mit „gleich viel Geld gehalten“. Zwei Arten:
  einzeln  jede Aktie für sich: Wann ist mehr Geld besser als sonst?
  alle     alle Aktien einer Region zugleich (Aufmerksamkeit über die Aktien): Welche läuft besser als die anderen?
Kurse und Merkmale kommen aus trainieren.py, samt Trennung: Lernen bis 2021, Auswahl 2022/23, Prüfung ab 2024, 15 % nie gesehene Aktien.
Entschieden wird am Abend, gehandelt zum Schlusskurs des nächsten Tages. Die letzten zwei Monate stehen nur mit KI_SCHLUSS=1 im Ergebnis.

Achtung: In den Kursen stehen nur Firmen, die es heute noch gibt. Wer abgestürzte kauft, gewinnt hier immer. Deshalb laufen einfache Regeln mit
(„gefallene“, „unruhige“, „gestiegene“): Erst ein Vorsprung vor ihnen ist Können.

  handeln_lernen.py            alle Arten und Startwerte nacheinander, Ergebnis je Zeile in /stand/handeln/<Lauf>.jsonl
  KI_LAEUFE=gegenprobe,versuch Voreinstellung: erst gemischte Kurse (dann muss rund 0 herauskommen), danach die echten; „mannschaft“ lernt nichts, sondern prüft
                               den Durchschnitt aller Netze aus „versuch“, auch mit mehr Geld im Markt
Auf der Grafikkarte: KI_PROGRAMM=handeln_lernen.py kilauf.py, das tauscht Sprachmodell gegen Training und zurück.
"""
import glob, json, math, os, signal, time
import numpy as np
import torch
import torch.nn as nn
import trainieren as t

G, KOSTEN, WOCHE, TAGE, STUECK = t.G, .001, int(os.environ.get("KI_TAKT", 5)), 16, 4
SCHRITTE, JE, GEDULD = int(os.environ.get("KI_SCHRITTE", 2000)), 100, 6
ARTEN, STARTWERTE = os.environ.get("KI_ARTEN", "einzeln,alle").split(","), [int(x) for x in os.environ.get("KI_STARTWERTE", "1,2,3").split(",")]
SCHLUSS = os.environ.get("KI_SCHLUSS") == "1"


class Netz(nn.Module):
    def __init__(s, F, art, h=96, aus=.2):
        super().__init__()
        s.art = art
        lage = lambda: nn.TransformerEncoderLayer(h, 4, h * 3, aus, "gelu", batch_first=True, norm_first=True)
        s.ein, s.ort, s.zeit = nn.Linear(F * STUECK, h), nn.Parameter(torch.randn(1, TAGE // STUECK, h) * .02), nn.ModuleList([lage(), lage()])
        s.quer = nn.ModuleList([lage(), lage()]) if art == "alle" else []
        s.norm, s.aus = nn.LayerNorm(h), nn.Linear(h, 1)
        nn.init.zeros_(s.aus.weight); nn.init.zeros_(s.aus.bias)   # fängt bei „immer halb drin“ an

    def forward(s, x, da):
        """x: Gruppen x Aktien x Tage x Merkmale, da: gibt es die Aktie an diesem Tag? Eine Gruppe ist ein Tag einer Region."""
        g, n = x.shape[:2]
        z = s.ein(x.reshape(g * n, TAGE // STUECK, -1)) + s.ort
        for b in s.zeit:
            z = b(z)
        z = z.mean(1).reshape(g, n, -1)
        for b in s.quer:
            z = b(z, src_key_padding_mask=~da)
        return torch.sigmoid(s.aus(s.norm(z)))[:, :, 0]


class Markt:
    """Je Region eine Tafel Handelstag x Aktie mit der Zeile in den Merkmalen, −1 = kein brauchbarer Tag."""
    def __init__(s, d):
        s.d, s.tafeln = d, []
        R, V = np.full(len(d.tage), np.nan, np.float32), np.concatenate([i["v20"] for i in d.info])
        L = np.full((len(d.tage), 1), np.nan, np.float32)
        for k in d.info:
            c, n = np.cumsum(k["r"]), k["n"]
            i = np.arange(max(0, n - WOCHE - 1))
            R[k["ab"] + i] = np.expm1(c[i + 1 + WOCHE] - c[i + 1])
            i = np.arange(250, n)
            L[k["ab"] + i, 0] = c[i] - c[i - 250]
        s.R, s.V, s.L = (torch.from_numpy(x).to(G) for x in (R, V, L[:, 0]))
        for reg in ("US", "EU"):
            nr = [k for k in d.info if t.region(k["symbol"]) == reg]
            if len(nr) < 5:
                continue
            zahl = np.zeros(t.TAFEL, int)
            for k in nr:
                zahl[k["d"]] += 1
            tage = np.nonzero(zahl >= zahl.max() * .3)[0]
            wo = np.full(t.TAFEL, -1); wo[tage] = np.arange(len(tage))
            T = np.full((len(tage), len(nr)), -1)
            for j, k in enumerate(nr):
                i = np.arange(t.VORLAUF, k["n"])
                i = i[(wo[k["d"][i]] >= 0) & ~np.isnan(R[k["ab"] + i])]
                T[wo[k["d"][i]], j] = k["ab"] + i
            s.tafeln.append(dict(reg=reg, tage=tage, T=torch.from_numpy(T).to(G), fremd=torch.tensor([k["fremd"] for k in nr], device=G)))
        s.fern = torch.arange(-TAGE + 1, 1, device=G)

    def sehen(s, zeilen):
        return s.d.X[zeilen.clamp(min=TAGE)[..., None] + s.fern]


def gewinn(a, R, da):
    """a, R, da: Wochen x Aktien. Ertrag je Woche und Aktie im Schnitt nach Gebühren."""
    n = da.sum().clamp(min=1)
    vor = torch.cat([a[:1], a[:-1]])
    kosten = KOSTEN * ((a - vor).abs() * da).sum() / n
    return (a * R * da).sum() / n - kosten


def lernschritt(netz, m, w, wochen=8, zahl=96):
    """Ein Stück von acht Wochen aus einer Region. R wird durch die erwartete Schwankung geteilt, sonst bestimmen wenige wilde Aktien alles."""
    k = m.tafeln[int(w.integers(len(m.tafeln)))]
    bis = int(np.searchsorted(k["tage"], t.LERN_BIS)) - wochen * WOCHE - 2
    while True:
        ab = int(w.integers(300, bis))
        Z = k["T"][ab:ab + wochen * WOCHE:WOCHE]
        gut = torch.nonzero((Z >= 0).all(0) & ~k["fremd"])[:, 0]
        if len(gut) >= 20:
            break
    Z = Z[:, gut[torch.randperm(len(gut), device=G)[:zahl]]]
    da, R = Z >= 0, m.R[Z]
    a = netz(m.sehen(Z), da)
    R = R / (m.d.basis[Z][..., 1].exp() * math.sqrt(WOCHE)).clamp(min=.005)
    # „einzeln“ gegen dieselbe Aktie über die acht Wochen, „alle“ gegen die anderen Aktien derselben Woche
    vergleich = R.mean(0, keepdim=True) if netz.art == "einzeln" else R.mean(1, keepdim=True)
    umsatz = (a[1:] - a[:-1]).abs().mean() * KOSTEN / .03   # 3 % ist eine übliche Wochenschwankung, so sind beide im selben Maß
    breite = a.std(0).mean() if netz.art == "einzeln" else a.std(1).mean()
    return -(a * (R - vergleich)).mean() + umsatz + .02 * breite ** 2


@torch.no_grad()
def spielen(m, wahl, von, bis, fremd):
    """Zwei-Monats-Abschnitte (42 Handelstage) ab „von“, je Region alle Aktien mit gleich viel Startgeld. Liste aus (KI, Halten, Gleich viel gehalten)."""
    aus = []
    for k in m.tafeln:
        ab, ende = np.searchsorted(k["tage"], von), np.searchsorted(k["tage"], bis)
        sp = torch.nonzero(k["fremd"] == fremd)[:, 0] if fremd is not None else torch.arange(k["T"].shape[1], device=G)
        erster = None
        for teil in range(ab, ende - 39, 42):
            Z = k["T"][teil:teil + 40:WOCHE]
            da = (Z >= 0)
            a = wahl(Z, da)[:, sp]
            z, d = Z[:, sp], da[:, sp]
            R = torch.nan_to_num(m.R[z]) * d
            n = d.sum().clamp(min=1)
            anteil = (a * d).sum() / n
            ki, halten = float(gewinn(a, R, d)) * len(Z) * 100, float(R.sum() / n) * len(Z) * 100
            aus.append((int(k["tage"][teil]), ki, halten, float(anteil) * halten, float(anteil), float(((a[1:] - a[:-1]).abs() * d[1:]).sum() / n) * len(Z)))
    return aus


def zahlen(l):
    """Regionen desselben Abschnitts zusammen, damit ein Abschnitt als eine Beobachtung zählt."""
    l = sorted(l); g = []
    for x in l:
        if g and x[0] - g[-1][0][0] < 30:
            g[-1].append(x)
        else:
            g.append([x])
    g = np.array([np.mean(x, 0) for x in g])
    def mitte(x):
        return [round(float(x.mean()), 3), round(float(2 * x.std(ddof=1) / math.sqrt(len(x))), 3), int((x > 0).sum()), len(x)]
    return dict(gleich=mitte(g[:, 1] - g[:, 3]), halten=mitte(g[:, 1] - g[:, 2]), imMarkt=round(float(g[:, 4].mean()), 2), umsatz=round(float(g[:, 5].mean()), 2), ki=round(float(g[:, 1].mean()), 2), nurHalten=round(float(g[:, 2].mean()), 2))


def regel(m, was):
    def wahl(Z, da):
        x = {"gefallene": -m.L[Z], "gestiegene": m.L[Z], "unruhige": m.V[Z]}[was]
        x = torch.where(da & ~torch.isnan(x), x, torch.full_like(x, -1e9))
        return (x.argsort(1).argsort(1).float() / x.shape[1] > .5).float() * .8 + .1
    return wahl


def netzwahl(netz, m):
    netz.eval()
    return lambda Z, da: netz(m.sehen(Z), da)


def lauf(NAME):
    os.makedirs(f"{t.STAND}/handeln", exist_ok=True)
    uhr = time.time()
    d = t.Daten(); m = Markt(d)
    ende = int(d.tage.max())
    # Die letzten zwei Monate bleiben zu, bis alles entschieden ist
    pruef, test, zu = (t.PRUEF_AB, t.PRUEF_BIS), (t.TEST_AB, ende - 62), (ende - 62, ende + 1)
    print(f"{len(d.info)} Aktien auf {G}, {time.time() - uhr:.0f} s", flush=True)
    def raus(**x):
        with open(f"{t.STAND}/handeln/{NAME}.jsonl", "a") as f:
            f.write(json.dumps(x) + "\n")
        print(json.dumps(x), flush=True)
    def alles(wahl):
        e = dict(pruef=zahlen(spielen(m, wahl, *pruef, False)), test=zahlen(spielen(m, wahl, *test, False)), fremd=zahlen(spielen(m, wahl, *test, True)))
        if SCHLUSS:
            e["schluss"] = spielen(m, wahl, *zu, None)
        return e
    for w in ("gefallene", "gestiegene", "unruhige"):
        raus(art="regel " + w, **alles(regel(m, w)))
    for s in STARTWERTE:
        for art in ARTEN:
            if t.soll_halten():
                return
            uhr = time.time(); torch.manual_seed(s); w = np.random.default_rng(s)
            netz = Netz(d.F, art).to(G)
            o = torch.optim.AdamW(netz.parameters(), 3e-4, weight_decay=.05)
            bestes, note, wann = {k: v.clone() for k, v in netz.state_dict().items()}, -9., 0
            for n in range(1, SCHRITTE + 1):
                netz.train()
                for p in o.param_groups:
                    p["lr"] = 3e-4 * min(1, n / 100)
                o.zero_grad(set_to_none=True)
                sum(lernschritt(netz, m, w) / 4 for _ in range(4)).backward()
                nn.utils.clip_grad_norm_(netz.parameters(), 1.); o.step()
                if n % JE == 0:
                    z = zahlen(spielen(m, netzwahl(netz, m), *pruef, False))["gleich"]
                    x = z[0] / max(z[1], .05)   # Vorsprung gemessen an seiner Unsicherheit
                    print(f"  {art} {s} Schritt {n}: {z} {time.time() - uhr:.0f} s", flush=True)
                    if x > note:
                        bestes, note, wann = {k: v.clone() for k, v in netz.state_dict().items()}, x, n
                    elif n - wann >= GEDULD * JE:
                        break
                    if t.soll_halten():
                        return
            netz.load_state_dict(bestes)
            torch.save(dict(art=art, startwert=s, F=d.F, gewichte={k: v.cpu() for k, v in bestes.items()}), f"{t.STAND}/handeln/{NAME}-{art}-{s}.pt")
            raus(art=art, startwert=s, schritte=wann, sekunden=round(time.time() - uhr), **alles(netzwahl(netz, m)))


def mannschaft():
    """Der Durchschnitt aller Netze der Art „einzeln“. Dazu dieselben Entscheidungen mit mehr Geld: Anteil mal Faktor, höchstens alles. Die Faktoren stehen
    vorher fest, an den Testjahren wird nichts eingestellt. Und einfache Regeln für den Zeitpunkt: Erst ein Vorsprung vor ihnen ist etwas Gelerntes."""
    d = t.Daten(); m = Markt(d)
    ende = int(d.tage.max())
    netze = []
    for f in sorted(glob.glob(f"{t.STAND}/handeln/versuch-einzeln-*.pt")):
        x = torch.load(f, map_location=G, weights_only=True)
        n = Netz(x["F"], x["art"]).to(G); n.load_state_dict(x["gewichte"]); n.eval()
        netze.append(n)
    print(len(netze), "Netze", flush=True)
    merken = {}
    def schnitt(Z, da):
        k = (int(Z.max()), Z.shape)
        if k not in merken:
            x = m.sehen(Z)
            merken[k] = sum(n(x, da) for n in netze) / len(netze)
        return merken[k]
    zeiten = dict(pruef=(t.PRUEF_AB, t.PRUEF_BIS, False), test=(t.TEST_AB, ende - 62, False), fremd=(t.TEST_AB, ende - 62, True))
    if SCHLUSS:
        zeiten["schluss"] = (ende - 62, ende + 1, None)
    def zeile(name, wahl):
        aus = dict(art=name)
        for k, (von, bis, fr) in zeiten.items():
            l = spielen(m, wahl, von, bis, fr)
            aus[k] = l if k == "schluss" else zahlen(l)
        with open(f"{t.STAND}/handeln/mannschaft.jsonl", "a") as f:
            f.write(json.dumps(aus) + "\n")
        print(json.dumps(aus), flush=True)
    zeile("schnitt", schnitt)
    for c in (3, 12):
        zeile(f"Faktor {c}", lambda Z, da, c=c: (schnitt(Z, da) * c).clamp(max=1))
    # Spalten der Merkmale in trainieren.py: 6 = Abstand der Aktie zum 20-Tage-Schnitt, 21 = Markt unruhiger als im Jahr davor, 22 = Markt zum 50-Tage-Schnitt
    for name, nr, v in (("Aktie unter 20-Tage-Schnitt", 6, -1), ("Aktie über 20-Tage-Schnitt", 6, 1), ("Markt unruhig", 21, 1), ("Markt unter 50-Tage-Schnitt", 22, -1), ("Markt über 50-Tage-Schnitt", 22, 1)):
        zeile("Regel: " + name, lambda Z, da, nr=nr, v=v: (d.X[Z.clamp(min=0)][..., nr] * v > 0).float() * .8 + .1)


def main():
    signal.signal(signal.SIGTERM, t.anhalten)
    torch.set_num_threads(4)
    for name in os.environ.get("KI_LAEUFE", "gegenprobe,versuch").split(","):
        print("Lauf", name, flush=True)
        t.GEGENPROBE = name.startswith("gegenprobe")
        mannschaft() if name == "mannschaft" else lauf(name)
        torch.cuda.empty_cache()
    print("Angehalten" if t.soll_halten() else "Fertig", flush=True)


if __name__ == "__main__":
    main()
