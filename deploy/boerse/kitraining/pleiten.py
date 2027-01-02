"""Wie viel vom Vorsprung hängt an abgestürzten Aktien? In den Kursen fehlen Firmen, die pleitegingen, also sieht „nach dem Absturz kaufen“ zu gut aus.

  pleiten.py ORDNER/VARIANTE[,ORDNER/VARIANTE …] [SCHWELLE] [JAHRE]   nimmt die gespeicherten Netze aus reihe.py

Mehrere mit Komma sind ein Team: Jede Fassung für sich gemittelt, dann der Schnitt daraus. Alle brauchen dieselben Kurse und denselben Takt.

„ohne Abgestürzte“: Aktien, die in 250 Tagen über 30 oder 50 % verloren haben, bekommen höchstens so viel Geld wie beim Halten.
„dazu höchstens“: dieselbe Sperre ab 50 % und eine Obergrenze je Aktie.
„mit Pleiten“: Von den über 50 % Gefallenen verschwindet je Jahr zusätzlich ein Anteil ganz (Totalverlust), beim Halten ebenso.
"""
import glob, math, sys
import numpy as np
import torch
import reihe
TEAM = [x.split("/") for x in sys.argv[1].split(",")]
ORT = TEAM[0][0]
SCHWELLE = float(sys.argv[2]) if len(sys.argv) > 2 else .5
assert len({reihe.art(o) for o, _ in TEAM}) == 1, "Verschiedene Kurse oder Takte"
alle, p, t, g = reihe.welt(ORT)
import handeln_lernen as h
m = g.nur(alle, False)
KOSTEN, W, erg, anteil = .0025, h.WOCHE, {}, []


def messen(name, wahl, jahr, R=None):
    alt = m.R
    if R is not None:
        m.R = R
    erg.setdefault(name, []).append((jahr, g.staffel(m, wahl, *g.zeiten(m, jahr, jahr == 2024)[1], SCHWELLE)))
    m.R = alt


with torch.no_grad():
    for j in [int(x) for x in sys.argv[3].split(",")] if len(sys.argv) > 3 else reihe.FRUEH + reihe.ALLE if "lang" in ORT.split("-") else reihe.ALLE:
        gruppen = []
        for ort, name in TEAM:
            l = [torch.load(f, map_location=g.G, weights_only=True)["gewichte"] for f in glob.glob(f"{t.STAND}/handeln/{ort}/netze/{name}-{j}-*.pt")]
            if l:
                gruppen.append([p.spieler(m, name, x) if x is not None else lambda Z, da: torch.ones(Z.shape, device=g.G) for x in l])
        if len(gruppen) < len(TEAM):
            print(j, "unvollständig"); continue
        merken = {}

        def wahl(Z, da):
            k = (int(Z.max()), int(Z.sum()), len(Z))
            if k not in merken:
                merken[k] = sum(sum(x(Z, da) for x in n) / len(n) for n in gruppen) / len(gruppen)
            return merken[k]

        def ohne(grenze, hoechstens=1.):
            def w(Z, da):
                a = wahl(Z, da)
                a = g.verteilen(torch.where(m.L[Z.clamp(min=0)] < math.log(1 - grenze), a.clamp(max=1), a), da)
                for _ in range(20 if hoechstens < 1 else 0):      # was über der Grenze liegt, verteilt sich auf die anderen
                    a = g.verteilen(torch.minimum(a, hoechstens * da.sum(1, keepdim=True)), da)
                return a
            return w
        messen("alles", wahl, j)
        messen("ohne über 50 % Gefallene", ohne(.5), j); messen("ohne über 30 % Gefallene", ohne(.3), j)
        for x in (.05, .03, .02):
            messen(f"dazu höchstens {x:.0%} je Aktie", ohne(.5, x), j)
        tief = m.L < math.log(.5)
        for rate in (.1,):
            messen(f"mit Pleiten {rate:.0%} je Jahr", wahl, j, torch.where(tief, (1 + m.R) * (1 - rate) ** (W / 252) - 1, m.R))
        for k in m.tafeln:
            Z = k["T"][np.searchsorted(k["tage"], t.tag(j)):np.searchsorted(k["tage"], t.tag(j + 2)):W]
            if len(Z) > 1:
                da = Z >= 0; a = torch.cat([wahl(z, z >= 0) for z in Z.split(8)]) * da; x = tief[Z.clamp(min=0)] & da
                v = a / a.sum(1, keepdim=True)
                anteil.append((float(x.sum() / da.sum()), float((a * x).sum() / a.sum()), float(v.amax(1).mean()), float((1 / (v ** 2).sum(1)).mean()), float(v.topk(20).values.sum(1).mean())))
print(f"{sys.argv[1]}, Kosten 0,25 %, Schwelle {SCHWELLE}. Über 50 % Gefallene: {np.mean([x[0] for x in anteil]):.1%} der Aktien, {np.mean([x[1] for x in anteil]):.1%} des Geldes der KI\nGrößte Aktie {np.mean([x[2] for x in anteil]):.1%}, die 20 größten {np.mean([x[4] for x in anteil]):.0%} des Geldes, wirkt wie {np.mean([x[3] for x in anteil]):.0f} gleich große Aktien je Region")
for name, l in erg.items():
    z = lambda ab: "%+.2f ± %.2f" % g.lohn([y for j, x in l if j >= ab for y in x], KOSTEN)
    a = np.array([y for _, x in l for y in x]); ki, ha = a[:, 1] - KOSTEN * a[:, 4], a[:, 2]
    b = np.polyfit(ha, ki, 1)[0]; rest = ki - b * ha
    tief = lambda x: float((1 - (c := np.cumprod(1 + x / 100)) / np.maximum.accumulate(c)).max() * 100)
    print(f"{name:28} {z(0)}   gleiches Risiko {rest.mean():+.2f} ± {2 * rest.std(ddof=1) / math.sqrt(len(rest)):.2f}   tief {tief(ki):.0f}/{tief(ha):.0f}   ab 2012 {z(2012)}   " + " ".join("%02d:%+.1f" % (j % 100, g.lohn(x, KOSTEN)[0]) for j, x in l))
