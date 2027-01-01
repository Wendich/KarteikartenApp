"""Jede Aktie für sich: Was holt die KI heraus, wie lange war sie dafür investiert, und wie schlug sie sich bei fallenden Aktien?

  auswerten.py ORDNER VARIANTE [JAHRE]   Tabelle, Einzelheiten je Aktie in ORDNER/aktien-VARIANTE.json. Nimmt die gespeicherten Netze aus reihe.py

Ein Fall ist eine Aktie in einem Zeitraum von zwei Jahren. „investiert“: Anteil von Zeit und Geld, 50 % heißt halb drin oder die halbe Zeit ganz.
„je Jahr im Markt“: Gewinn geteilt durch die Zeit, in der das Geld wirklich drin war. So lässt sich kurz Investiertes mit Dauerhalten vergleichen.
"""
import glob, json, math, os, sys
ORT, NAME = sys.argv[1:3]
os.environ["KI_GEGENPROBE"] = "1" if ORT.endswith("-gemischt") else "0"
import numpy as np
import torch
import trainieren as t, handeln_lernen as h, handeln_gross as g
p = g
if "geduld" in ORT:
    h.KOSTEN = .0025
if ORT.startswith("evolution"):
    import evolution as p
GRUPPEN = (("stark gefallen", -1e9, -20), ("leicht gefallen", -20, 0), ("leicht gestiegen", 0, 20), ("stark gestiegen", 20, 1e9))


@torch.no_grad()
def faelle(m, wahl, jahr, von, bis):
    aus = []
    namen = {r: [i["symbol"] for i in m.d.info if t.region(i["symbol"]) == r] for r in ("US", "EU")}
    for k in m.tafeln:
        ab, ende = np.searchsorted(k["tage"], von), np.searchsorted(k["tage"], bis)
        Z = k["T"][ab:ende:h.WOCHE]
        da = Z >= 0
        a = torch.cat([wahl(z, z >= 0) for z in Z.split(8)]) * da
        R = torch.nan_to_num(m.R[Z]) * da
        anteil = a.sum(0) / da.sum(0).clamp(min=1)
        x = a * R; x[1:] -= h.KOSTEN * (a[1:] - a[:-1]).abs()
        geld = lambda y: ((1 + y.clamp(min=-.95)).prod(0) - 1) * 100
        ki, halten, gleich = geld(x), geld(R), geld(anteil * R)
        tief = lambda y: ((1 - (1 + y.clamp(min=-.95)).cumprod(0) / (1 + y.clamp(min=-.95)).cumprod(0).cummax(0).values).amax(0)) * 100
        tk, th = tief(x), tief(R)
        for i in torch.nonzero(da.float().mean(0) > .8)[:, 0].tolist():
            aus.append(dict(aktie=namen[k["reg"]][i], jahr=jahr, fremd=bool(k["fremd"][i]), wochen=int(da[:, i].sum()), halten=round(float(halten[i]), 2), ki=round(float(ki[i]), 2),
                            gleich=round(float(gleich[i]), 2), investiert=round(float(anteil[i]), 3), tiefKi=round(float(tk[i]), 1), tiefHalten=round(float(th[i]), 1)))
    return aus


def zeile(name, l):
    if not l:
        return
    s = lambda k: np.array([x[k] for x in l], float)
    jahre = s("wochen") / 50.4
    zeit = (s("investiert") * jahre).sum()
    print(f"{name:18}{len(l):7}{s('halten').mean():+10.1f}{s('ki').mean():+8.1f}{s('investiert').mean():12.0%}{s('ki').sum() / max(zeit, .01):+12.1f}{s('halten').sum() / jahre.sum():+10.1f}"
          f"{(s('ki') > 0).mean():10.0%}{(s('halten') > 0).mean():10.0%}{(s('ki') > s('gleich')).mean():14.0%}{s('tiefKi').mean():9.0f}{s('tiefHalten').mean():9.0f}")


def main():
    jahre = [int(x) for x in sys.argv[3].split(",")] if len(sys.argv) > 3 else [2012, 2014, 2016, 2018, 2020, 2022]
    m, alle = h.Markt(t.Daten()), []
    for j in jahre:
        if NAME in g.REGELN:
            wahl = g.regel(m, NAME)
        else:
            fertig = f"{t.STAND}/handeln/{ORT}/{NAME}-{j}.json"
            if not os.path.exists(fertig):
                print(j, "noch nicht fertig"); continue
            zahl = len(json.load(open(fertig))["netze"])
            l = [torch.load(f"{t.STAND}/handeln/{ORT}/netze/{NAME}-{j}-{s}.pt", map_location=g.G, weights_only=True)["gewichte"] for s in range(1, zahl + 1)]
            n = [p.spieler(m, NAME, x) if x is not None else lambda Z, da: torch.ones(Z.shape, device=g.G) for x in l]
            wahl = lambda Z, da: sum(x(Z, da) for x in n) / len(n)
        alle += faelle(m, wahl, j, *g.zeiten(m, j, j == 2024)[1])
    with open(f"{t.STAND}/handeln/{ORT}/aktien-{NAME}.json", "w") as f:
        json.dump(alle, f)
    print(f"{ORT} {NAME}, Prozent in zwei Jahren nach Gebühren\n{'Aktie ist':18}{'Fälle':>7}{'Halten':>10}{'KI':>8}{'investiert':>12}{'KI je Jahr':>12}{'Halten':>10}{'KI im':>10}{'Halten':>10}{'besser als':>14}{'tiefster Fall':>18}")
    print(f"{'':18}{'':7}{'':10}{'':8}{'':12}{'im Markt':>12}{'je Jahr':>10}{'Plus':>10}{'im Plus':>10}{'gleich lang':>14}{'KI':>9}{'Halten':>9}")
    for n, a, b in GRUPPEN:
        zeile(n, [x for x in alle if a <= x["halten"] < b])
    zeile("alle", alle); zeile("nie gesehene", [x for x in alle if x["fremd"]])


if __name__ == "__main__":
    main()
