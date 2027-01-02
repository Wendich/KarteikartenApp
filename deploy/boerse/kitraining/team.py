"""KI-Team: 24 Netze, die selbst entscheiden, in welche Aktien wie viel Geld kommt. Sie führen ein Depot mit Spielgeld (Reiter „KI-Team“).

  team.py              nach Börsenschluss: wenn fünf Handelstage um sind, neu entscheiden, danach das Depot mit den Kursen bis heute nachrechnen
  team.py rueckblick   einmalig: dasselbe Depot ab 2024 mit den Netzen, die nur Kurse bis 2023 kannten
  team.py verlauf 2000,2002   einmalig für „Auf Zeitspanne prüfen“: jede Woche dieser Zwei-Jahres-Stücke entscheiden, immer mit Netzen, die nur ältere Kurse kannten (Kurse ab 1990)
  team.py verlauf fertig      die Stücke zusammenlegen

Daneben gibt es das „lernende Team“: dieselben 24 Netze am Anfang, aber jede Nacht ersetzt team_lernen.py eines durch ein frisch gelerntes. Es entscheidet am selben
Abend, seine Beschlüsse stehen in beschluesse-lernend.json. Das feste Team bleibt davon unberührt, nur so lässt sich messen, ob das Weiterlernen hilft.

Die feste Mannschaft ist seit dem 02.01.2027 festgelegt (Auswahl mit reihe.py und pleiten.py): je zwölf Netze „stark“ mit 64 und mit 128 Tagen Rückblick.
Zwei Sicherungen: Wer in 250 Handelstagen über die Hälfte verlor, bekommt höchstens den üblichen Anteil, und keine Aktie mehr als 5 % ihrer Region.

Alles in /stand/team: netze/ (Gewichte), beschluesse.json (jede Entscheidung mit Zeitpunkt, wird nur ergänzt, nie geändert), anzeige.json und
rueckblick.json (für die Seite). Entschieden wird mit den Kursen von heute Abend, gehandelt zum Schlusskurs des nächsten Handelstags. Das Depot wird
jedes Mal ganz neu aus Beschlüssen und Kursen gerechnet, Aktiensplits stören deshalb nicht. Ausfälle werden nicht nachgeholt: Ein Beschluss gilt immer
erst ab dem nächsten Handelstag, den es beim Entscheiden noch nicht gab.
"""
import glob, json, math, os, sys, time
import numpy as np
import torch
import trainieren as t
import handeln_gross as g

O = f"{t.STAND}/team"
TEAM = ("stark-64-klein", "stark-128-klein")
TAKT, KOSTEN, SCHWELLE, HOECHSTENS, GEFALLEN, START = 5, .0025, .5, .05, .5, 10000.


class Region:
    """Kurse einer Region als Tafel Handelstag x Aktie. zeile = Zeile in den Merkmalen (−1 = kein Kurs oder zu jung), wuchs = Kurs zum vorigen Kurs."""
    def __init__(s, name, info):
        s.name, s.info = name, [k for k in info if t.region(k["symbol"]) == name]
        zahl = np.zeros(t.TAFEL, int)
        for k in s.info:
            zahl[k["d"]] += 1
        s.tage = np.nonzero(zahl >= zahl.max() * .3)[0]
        wo = np.searchsorted(s.tage, np.arange(t.TAFEL + 1))      # ein Kurs an einem Feiertag zählt am nächsten Handelstag mit
        s.zeile, lg = np.full((len(s.tage), len(s.info)), -1), np.zeros((len(s.tage) + 1, len(s.info)))
        for j, k in enumerate(s.info):
            np.add.at(lg[:, j], wo[k["d"]], k["r"])
            i = np.arange(t.VORLAUF, k["n"]); i = i[s.tage[np.minimum(wo[k["d"][i]], len(s.tage) - 1)] == k["d"][i]]
            s.zeile[wo[k["d"][i]], j] = k["ab"] + i
        # Feiertag nur an dieser Börse: Bis zu fünf Handelstage gilt ihr letzter Kurs weiter, sonst würde die Aktie an so einem Abend verkauft
        da = s.zeile >= 0
        vor = np.maximum.accumulate(np.where(da, np.arange(len(da))[:, None], -99), 0)
        s.zeile = np.where(np.arange(len(da))[:, None] - vor <= 5, np.take_along_axis(s.zeile, np.maximum(vor, 0), 0), -1)
        s.wuchs = np.exp(lg[:-1])
        s.symbole = [k["symbol"] for k in s.info]


def netze(ordner, jahr, F):
    gruppen = []
    for name in TEAM:
        l = [torch.load(f, map_location=t.G, weights_only=True)["gewichte"] for f in sorted(glob.glob(f"{ordner}/{name}-{jahr}-*.pt"))]
        if len(l) != 12:
            raise SystemExit(f"{ordner}: {len(l)} statt 12 Netze {name}-{jahr}")
        gruppen.append([None if x is None else laden(name, x, F) for x in l])      # None = dieses Netz hält alles gleich
    return gruppen


def laden(name, gewichte, F):
    n = g.Netz(F, name).to(t.G); n.load_state_dict(gewichte)
    return n.eval()


@torch.no_grad()
def wunsch(X, fiel, gruppen, zeilen):
    """Ein Abend einer Region: Geld je Aktie, 1 = so viel wie beim Halten, im Schnitt 1. Dieselbe Rechnung wie „dazu höchstens 5 %“ in pleiten.py."""
    Z = torch.from_numpy(zeilen)[None].to(t.G); da = Z >= 0
    a = sum(sum(torch.ones(Z.shape, device=t.G) if n is None else n(X, Z) for n in l) / len(l) for l in gruppen) / len(gruppen)
    a = g.verteilen(torch.where(fiel[Z.clamp(min=0)] < math.log(1 - GEFALLEN), a.clamp(max=1), a), da)
    for _ in range(20):
        a = g.verteilen(torch.minimum(a, HOECHSTENS * da.sum(1, keepdim=True)), da)
    return (a * da)[0].cpu().numpy()


def fuehren(r, beschluesse, geld):
    """Das Depot einer Region. beschluesse: Liste aus (Tag, Wunsch je Aktie; 0 = nicht dabei). Zum Vergleich: am ersten Tag in alle gleich viel, danach nichts tun."""
    n = len(r.symbole)
    h, b, einstand, gewinn, bar, kosten, zahl = np.zeros(n), np.zeros(n), np.zeros(n), np.zeros(n), geld, 0., 0
    kurve, wechsel, wartet = [], [], sorted(beschluesse, key=lambda x: x[0])
    halten_start = None
    if wartet:
        kurve.append([int(wartet[0][0]), geld, geld])
    for i in range(int(np.searchsorted(r.tage, wartet[0][0], "right")) if wartet else 0, len(r.tage)):
        gewinn += h * (r.wuchs[i] - 1); h, b = h * r.wuchs[i], b * r.wuchs[i]
        if wartet and r.tage[i] > wartet[0][0]:
            while len(wartet) > 1 and r.tage[i] > wartet[1][0]:
                wartet.pop(0)
            w = wartet.pop(0)[1]
            einheit = (h.sum() + bar) / max((w > 0).sum(), 1)
            d = w * einheit - h
            d[(np.abs(d) <= SCHWELLE * einheit) & (h > 0) & (w > 0)] = 0
            weg, dazu = np.maximum(-d, 0), np.maximum(d, 0)
            bar += weg.sum() * (1 - KOSTEN)
            dazu *= min(1, bar / (1 + KOSTEN) / max(dazu.sum(), 1e-9)); bar -= dazu.sum() * (1 + KOSTEN)
            einstand *= 1 - weg / np.maximum(h, 1e-12); einstand += dazu
            h = h - weg + dazu; h[h < 1e-9] = 0
            k = (weg + dazu) * KOSTEN; gewinn -= k; kosten += k.sum(); zahl += int(((weg + dazu) > 0).sum())
            wechsel.append((int(r.tage[i]), dazu, weg, dazu.sum() + weg.sum()))
            if halten_start is None:
                b = (w > 0) * geld / (w > 0).sum() / (1 + KOSTEN); halten_start, ab = b.copy(), i
        kurve.append([int(r.tage[i]), float(h.sum() + bar), float(b.sum()) if halten_start is not None else geld])
    lauf = np.prod(r.wuchs[ab + 1:], 0) if halten_start is not None else np.ones(n)
    return dict(kurve=kurve, h=h, b=b, bar=bar, einstand=einstand, gewinn=gewinn, kosten=kosten, zahl=zahl, wechsel=wechsel, lauf=lauf, halten_start=halten_start)


def zusammen(teile):
    """Kurven beider Regionen auf gemeinsamen Tagen; wo eine Feiertag hat, gilt ihr letzter Wert."""
    teile = [x for x in teile if x["kurve"]]
    if not teile:
        return []
    k = [np.array(x["kurve"]) for x in teile]
    aus = []
    for d in sorted({int(y) for x in k for y in x[:, 0]}):
        w = [x[max(np.searchsorted(x[:, 0], d, "right") - 1, 0), 1:] for x in k]
        aus.append([d, *(round(float(y), 2) for y in np.sum(w, 0))])
    return aus


def rueckschlag(x):
    x = np.array(x)
    return round(float((1 - x / np.maximum.accumulate(x)).max() * 100), 1)


def gruppen_nach_kurs(regionen, teile):
    """Wie ging es der KI mit Aktien, die fielen, und mit denen, die stiegen? Gewinn in Geld, beim Halten in jeder gleich viel."""
    zeilen = []
    for r, x in zip(regionen, teile):
        if x["halten_start"] is not None:
            m = x["halten_start"] > 0
            zeilen += list(zip(x["lauf"][m] - 1, x["gewinn"][m], (x["b"] - x["halten_start"] * (1 + KOSTEN))[m]))
    aus = []
    for name, von, bis in (("Stark gefallen, über 20 %", -9, -.2), ("Etwas gefallen", -.2, 0), ("Etwas gestiegen, bis 20 %", 0, .2), ("Stark gestiegen, über 20 %", .2, 1e9)):
        l = [x for x in zeilen if von <= x[0] < bis]
        aus.append(dict(name=name, zahl=len(l), ki=round(float(sum(x[1] for x in l)), 2), halten=round(float(sum(x[2] for x in l)), 2)))
    return aus


def bericht(regionen, teile, namen, letzte):
    """Alles, was die Seite zeigt. letzte: je Region der neueste Beschluss (Tag, Wunsch)."""
    kurve = zusammen(teile)
    wert = sum(x["h"].sum() + x["bar"] for x in teile)
    aktien = []
    for r, x, l in zip(regionen, teile, letzte):
        if l is None:
            continue
        ganz = max(x["h"].sum() + x["bar"], 1e-9)
        for j, s in enumerate(r.symbole):
            if l[1][j] > 0 or x["h"][j] > 0:
                aktien.append(dict(s=s, n=namen.get(s, s), w=round(float(l[1][j]), 2), g=round(float(x["h"][j]), 2), a=round(float(x["h"][j] / max(wert, 1e-9) * 100), 3),
                                   p=round(float((x["h"][j] / x["einstand"][j] - 1) * 100), 1) if x["einstand"][j] > 1e-9 else None))
    wechsel = []
    for r, x in zip(regionen, teile):
        if len(x["wechsel"]) > 1:
            d, kauf, verkauf, summe = x["wechsel"][-1]
            z = lambda v: [dict(s=r.symbole[j], n=namen.get(r.symbole[j], r.symbole[j]), g=round(float(v[j]), 2)) for j in np.argsort(-v)[:8] if v[j] > 0]
            wechsel.append(dict(region=r.name, tag=d, kauf=z(kauf), verkauf=z(verkauf), summe=round(float(summe), 2)))
    return dict(start=START, kurve=kurve, wert=round(float(wert), 2), halten=kurve[-1][2] if kurve else START, bar=round(float(sum(x["bar"] for x in teile)), 2),
                kosten=round(float(sum(x["kosten"] for x in teile)), 2), handel=sum(x["zahl"] for x in teile), tief=rueckschlag([k[1] for k in kurve]) if kurve else 0,
                tief_halten=rueckschlag([k[2] for k in kurve]) if kurve else 0, gruppen=gruppen_nach_kurs(regionen, teile), aktien=sorted(aktien, key=lambda x: (-x["g"], -x["w"])), wechsel=wechsel)


def abschnitte(kurve, laenge=42):
    """Je zwei Monate: Ertrag der KI und des Haltens in Prozent."""
    aus = []
    for i in range(0, len(kurve) - laenge, laenge):
        a, b = kurve[i], kurve[i + laenge]
        aus.append([a[0], b[0], round((b[1] / a[1] - 1) * 100, 2), round((b[2] / a[2] - 1) * 100, 2)])
    return aus


def ablegen(name, r, ab, arten):
    """Für die Website (BoersenKiTeam.cs): Kopf als JSON in einer Zeile, danach je Art eine Tafel Tag x Aktie aus 32-Bit-Zahlen."""
    with open(f"{O}/{name}.neu", "wb") as f:
        f.write((json.dumps(dict(region=r.name, symbole=r.symbole, tage=[int(x) for x in r.tage[ab:]], arten=list(arten))) + "\n").encode())
        for x in arten.values():
            f.write(np.asarray(x, np.float32).tobytes())
    os.replace(f"{O}/{name}.neu", f"{O}/{name}")


def verlauf(X, fiel, regionen, was):
    """Die Wünsche je Woche, mitten im Jahr geht es im selben Takt weiter. Zeilen ohne Entscheidung sind −1."""
    os.makedirs(f"{O}/stuecke", exist_ok=True)
    takte = {r.name: range(int(np.searchsorted(r.tage, t.tag(2000))), len(r.tage), TAKT) for r in regionen}
    if was == "fertig":
        for r in regionen:
            w = np.full((len(r.tage), len(r.symbole)), -1, np.float32)
            for f in glob.glob(f"{O}/stuecke/{r.name}-*.npy"):
                x = np.load(f); w[x[:, 0].astype(int)] = x[:, 1:]
            if any(w[i, 0] < 0 for i in takte[r.name]):
                raise SystemExit(f"{r.name}: Es fehlen Wochen")
            ab = takte[r.name][0]
            ablegen(f"verlauf-{r.name}.bin", r, ab, dict(wuchs=r.wuchs[ab:], wunsch=w[ab:]))
        return
    for j in [int(x) for x in was.split(",")]:
        gruppen = netze(f"{t.STAND}/handeln/gross12-lang-geduld/netze", j, X.shape[1])
        for r in regionen:
            l = [i for i in takte[r.name] if t.tag(j) <= r.tage[i] < (t.tag(j + 2) if j < 2024 else t.TAFEL)]
            if l:
                np.save(f"{O}/stuecke/{r.name}-{j}.npy", np.stack([np.concatenate([[i], wunsch(X, fiel, gruppen, r.zeile[i])]) for i in l]))
        print(j, "fertig", flush=True)


def entscheiden(X, fiel, regionen, ordner, datei):
    """Wenn fünf Handelstage um sind, ein neuer Beschluss je Region. Zurück: alle Beschlüsse und die neuen."""
    pfad, gruppen, neu = f"{O}/{datei}", None, []
    alle = json.load(open(pfad)) if os.path.exists(pfad) else []
    for r in regionen:
        bisher = [b["tag"] for b in alle if b["region"] == r.name]
        if not bisher or (r.tage > max(bisher)).sum() >= TAKT:
            gruppen = gruppen or netze(f"{O}/{ordner}", 2027, X.shape[1])
            w = wunsch(X, fiel, gruppen, r.zeile[-1])
            neu.append(dict(region=r.name, tag=int(r.tage[-1]), ts=time.time(), wunsch={s: round(float(w[j]), 4) for j, s in enumerate(r.symbole) if w[j] > 0}))
    if neu:
        alle += neu
        t.schreiben(f"team/{datei}", alle)
    return alle, neu


def main():
    uhr = time.time()
    os.makedirs(O, exist_ok=True)
    with open(f"{t.KURSE}/kurse.json") as f:
        kurse = json.load(f)
    X, _, _, info, *_ = t.laden()
    X = torch.from_numpy(np.concatenate(X)).to(t.G)
    fiel = np.full(len(X), np.nan, np.float32)
    for k in info:
        c = np.cumsum(k["r"]); fiel[k["ab"] + 250:k["ab"] + k["n"]] = c[250:] - c[:-250]
    fiel = torch.from_numpy(fiel).to(t.G)
    regionen = [Region(x, info) for x in ("US", "EU")]
    geld = START / len(regionen)

    if sys.argv[1:2] == ["verlauf"]:
        verlauf(X, fiel, regionen, sys.argv[2])
        return
    if sys.argv[1:] == ["rueckblick"]:
        gruppen, teile, letzte = netze(f"{O}/netze-2024", 2024, X.shape[1]), [], []
        for r in regionen:
            l = [(r.tage[i], wunsch(X, fiel, gruppen, r.zeile[i])) for i in range(int(np.searchsorted(r.tage, t.TEST_AB)), len(r.tage), TAKT)]
            teile.append(fuehren(r, l, geld)); letzte.append(l[-1])
        e = bericht(regionen, teile, kurse["namen"], letzte)
        e.update(ts=time.time(), abschnitte=abschnitte(e["kurve"]), aktien=e["aktien"][:20])
        t.schreiben("team/rueckblick.json", e)
        print(f"Rückblick: KI {e['wert']:.0f}, Halten {e['halten']:.0f}, Kosten {e['kosten']:.0f}, {time.time() - uhr:.0f} s")
        return

    alle, neu = entscheiden(X, fiel, regionen, "netze", "beschluesse.json")
    lernend, auch = entscheiden(X, fiel, regionen, "netze-lernend", "beschluesse-lernend.json") if os.path.isdir(f"{O}/netze-lernend") else ([], [])
    teile, letzte, naechste = [], [], []
    for r in regionen:
        l = [(b["tag"], np.array([b["wunsch"].get(s, 0) for s in r.symbole])) for b in alle if b["region"] == r.name]
        teile.append(fuehren(r, l, geld)); letzte.append(l[-1])
        naechste.append(dict(region=r.name, beschluss=int(l[-1][0]), ts=max(b["ts"] for b in alle if b["region"] == r.name), noch=int(TAKT - (r.tage > l[-1][0]).sum()), offen=bool(r.tage[-1] <= l[-1][0]), kurs=int(r.tage[-1])))
    for r in regionen:      # für die eigenen Depots und „Auf Zeitspanne prüfen“; was in verlauf-….bin steht, geht dort vor
        ab = int(np.searchsorted(r.tage, t.TEST_AB))
        ablegen(f"kurse-{r.name}.bin", r, ab, dict(wuchs=r.wuchs[ab:]))
    e = bericht(regionen, teile, kurse["namen"], letzte)
    e.update(ts=time.time(), kurse=kurse["ts"], regionen=naechste, beschluesse=len(alle), abschnitte=abschnitte(e["kurve"]))
    if lernend:
        x = zusammen([fuehren(r, [(b["tag"], np.array([b["wunsch"].get(s, 0) for s in r.symbole])) for b in lernend if b["region"] == r.name], geld) for r in regionen])
        e["lernend"] = dict(wert=x[-1][1], halten=x[-1][2], ab=x[0][0], kurve=x)
    t.schreiben("team/anzeige.json", e)      # als Letztes: Daran erkennt die Website, dass alles andere neu ist
    print(f"{len(neu)}+{len(auch)} neue Beschlüsse, {len(e['aktien'])} Aktien, KI {e['wert']:.2f}, Halten {e['halten']:.2f}, {time.time() - uhr:.0f} s")


if __name__ == "__main__":
    main()
