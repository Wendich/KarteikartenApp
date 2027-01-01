"""Seltener handeln: Die Netze aus reihe.py ändern eine Aktie nur, wenn der neue Wunsch um mehr als die Schwelle abweicht. Aufruf: schwelle.py ORDNER VARIANTE"""
import json, math, sys
import numpy as np
import torch
import trainieren as t, handeln_lernen as h, handeln_gross as g
ORT, NAME = sys.argv[1:3]
m = g.nur(h.Markt(t.Daten()), False)
erg = {}
with torch.no_grad():
    for j in (2012, 2014, 2016, 2018, 2020, 2022):
        zahl = len(json.load(open(f"{t.STAND}/handeln/{ORT}/{NAME}-{j}.json"))["netze"])
        l = [torch.load(f"{t.STAND}/handeln/{ORT}/netze/{NAME}-{j}-{s}.pt", map_location=g.G, weights_only=True)["gewichte"] for s in range(1, zahl + 1)]
        n = [g.spieler(m, NAME, x) for x in l if x is not None]
        von, bis = g.zeiten(m, j, False)[1]
        for reg, k in enumerate(m.tafeln):
            Z = k["T"][np.searchsorted(k["tage"], von):np.searchsorted(k["tage"], bis):h.WOCHE]
            da = Z >= 0
            a = torch.cat([(sum(x(z, z >= 0) for x in n) + (zahl - len(n))) / zahl for z in Z.split(8)])
            R = torch.nan_to_num(m.R[Z]) * da; zl = da.sum(1).clamp(min=1)
            for band in (0, .1, .2, .3, .5):
                b = a.clone()
                for w in range(1, len(b)):
                    bleibt = ((a[w] - b[w - 1]).abs() <= band) & da[w - 1]
                    b[w] = torch.where(bleibt, b[w - 1], a[w])
                b = b * da
                um = torch.cat([b[:1] * 0, (b[1:] - b[:-1]).abs() * da[1:] * da[:-1]]).sum(1) / zl
                roh, halt, ant = (b * R).sum(1) / zl, R.sum(1) / zl, b.sum(1) / zl
                # Liegt durch die Schwelle mal mehr, mal weniger als alles im Markt, zählt gegen gleich viel Geld gehalten
                vor = roh - ant.mean() * halt
                for x in range(0, len(vor) - 7, 8):
                    erg.setdefault(band, {}).setdefault((j, x), []).append((float(vor[x:x + 8].sum()) * 100, float(um[x:x + 8].sum()) * 100))
print(ORT, NAME, "gegen gleich viel Geld gehalten, Punkte je zwei Monate")
for band, d in erg.items():
    v = np.array([np.mean(x, 0) for x in d.values()])
    print(f"Schwelle {band:.1f}  umgeschichtet {v[:, 1].mean():4.0f} %  " + "  ".join("Kosten %.2f: %+.2f ± %.2f" % (c, (y := v[:, 0] - c / 100 * v[:, 1]).mean(), 2 * y.std(ddof=1) / math.sqrt(len(y))) for c in (.1, .25, .5)))
