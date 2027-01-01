"""Wie viel vom Vorsprung hängt an abgestürzten Aktien? In den Kursen fehlen Firmen, die pleitegingen, also sieht „nach dem Absturz kaufen“ zu gut aus.

  pleiten.py ORDNER VARIANTE [SCHWELLE]   nimmt die gespeicherten Netze aus reihe.py

„ohne Abgestürzte“: Aktien, die in 250 Tagen über 30 oder 50 % verloren haben, bekommen höchstens so viel Geld wie beim Halten.
„mit Pleiten“: Von den über 50 % Gefallenen verschwindet je Jahr zusätzlich ein Anteil ganz (Totalverlust), beim Halten ebenso.
"""
import json, math, sys
import numpy as np
import torch
import reihe
ORT, NAME = sys.argv[1:3]
SCHWELLE = float(sys.argv[3]) if len(sys.argv) > 3 else .5
alle, p, t, g = reihe.welt(ORT)
import handeln_lernen as h
m = g.nur(alle, False)
KOSTEN, W, erg, anteil = .0025, h.WOCHE, {}, []


def messen(name, wahl, jahr, R=None):
    alt = m.R
    if R is not None:
        m.R = R
    erg.setdefault(name, []).append((jahr, g.staffel(m, wahl, *g.zeiten(m, jahr, False)[1], SCHWELLE)))
    m.R = alt


with torch.no_grad():
    for j in reihe.FRUEH + reihe.ALLE if "lang" in ORT.split("-") else reihe.ALLE:
        try:
            zahl = len(json.load(open(f"{t.STAND}/handeln/{ORT}/{NAME}-{j}.json"))["netze"])
        except FileNotFoundError:
            continue
        l = [torch.load(f"{t.STAND}/handeln/{ORT}/netze/{NAME}-{j}-{s}.pt", map_location=g.G, weights_only=True)["gewichte"] for s in range(1, zahl + 1)]
        n = [p.spieler(m, NAME, x) for x in l if x is not None]
        merken = {}

        def wahl(Z, da):
            k = (int(Z.max()), int(Z.sum()), len(Z))
            if k not in merken:
                merken[k] = (sum(x(Z, da) for x in n) + (zahl - len(n))) / zahl
            return merken[k]

        def ohne(grenze):
            def w(Z, da):
                a = wahl(Z, da)
                return g.verteilen(torch.where(m.L[Z.clamp(min=0)] < math.log(1 - grenze), a.clamp(max=1), a), da)
            return w
        messen("alles", wahl, j)
        messen("ohne über 50 % Gefallene", ohne(.5), j); messen("ohne über 30 % Gefallene", ohne(.3), j)
        tief = m.L < math.log(.5)
        for rate in (.05, .1, .2):
            messen(f"mit Pleiten {rate:.0%} je Jahr", wahl, j, torch.where(tief, (1 + m.R) * (1 - rate) ** (W / 252) - 1, m.R))
        for k in m.tafeln:
            Z = k["T"][np.searchsorted(k["tage"], t.tag(j)):np.searchsorted(k["tage"], t.tag(j + 2)):W]
            if len(Z) > 1:
                da = Z >= 0; a = torch.cat([wahl(z, z >= 0) for z in Z.split(8)]) * da; x = tief[Z.clamp(min=0)] & da
                anteil.append((float(x.sum() / da.sum()), float((a * x).sum() / a.sum())))
print(f"{ORT} {NAME}, Kosten 0,25 %, Schwelle {SCHWELLE}. Über 50 % Gefallene: {np.mean([x[0] for x in anteil]):.1%} der Aktien, {np.mean([x[1] for x in anteil]):.1%} des Geldes der KI")
for name, l in erg.items():
    z = lambda ab: "%+.2f ± %.2f" % g.lohn([y for j, x in l if j >= ab for y in x], KOSTEN)
    print(f"{name:28} {z(0)}   ab 2012 {z(2012)}   " + " ".join("%02d:%+.1f" % (j % 100, g.lohn(x, KOSTEN)[0]) for j, x in l))
