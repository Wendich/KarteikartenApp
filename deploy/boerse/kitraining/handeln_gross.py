"""Große Suche für zwei gemietete Karten: Netze, die selbst handeln und gegen volles Halten gewinnen sollen (Aufruf: vast.sh handeln).

Anders als handeln_lernen.py: Dort wurde nur belohnt, wann innerhalb von acht Wochen mehr Geld besser ist, nie, überhaupt investiert zu sein.
Hier ist volles Halten der Startpunkt und das Maß, gelernt werden nur Abweichungen davon:
  halten    jede Aktie voll drin, das Netz darf Geld herausnehmen
  auswahl   immer alles angelegt, das Netz verteilt es auf die Aktien (ein Drittel bis das Dreifache des Üblichen)
  beides    verteilen und herausnehmen
  stark     wie auswahl, aber ein Zehntel bis das Zehnfache: wenige Aktien tragen dann den größten Teil
  takt      jede Aktie für sich: Wann rein, wann raus? Maß ist hier dieselbe Aktie mit gleich viel Geld durchgehend gehalten, nichts wird verschoben
Dazu Blick zurück (16, 64, 256 Tage) und Größe (klein, gross). Jede Variante lernt sechsmal neu: lernen bis J−3, aufhören nach J−2 und J−1,
geprüft an J und J+1, J = 2012, 2014 … 2022. Über die Variante entscheiden nur diese zwölf Jahre. Erst die gewählte rechnet „ende“: ab 2024.

Achtung: Es gibt in den Kursen nur Firmen, die heute noch leben. „auswahl“ sieht deshalb zu gut aus und muss die einfachen Regeln schlagen, die mitlaufen.
Und ab 2024 wurde schon oft gemessen: Ein ehrlicher letzter Beweis sind nur neue Tage nach dem Training.
Die Umrechnung der Schwankung (d.basis) kennt Jahre bis 2021. Sie gewichtet nur die Lernbeispiele, das Netz sieht sie nicht.

Gelernt wird über die Warteschlange in reihe.py. Hier: handeln_gross.py [ORDNER] zeigt ein Ergebnis als Tabelle.
"""
import copy, glob, json, math, os, sys
import numpy as np
import torch
import torch.nn as nn
import trainieren as t
import handeln_lernen as h

G, W = t.G, h.WOCHE
ORT = f"{t.STAND}/handeln/gross" + ("-gemischt" if t.GEGENPROBE else "")   # Gegenprobe wie in evolution.py
JAHRE = [int(x) for x in os.environ.get("KI_JAHRE", "2012,2014,2016,2018,2020,2022").split(",")]
VARIANTEN = os.environ.get("KI_VARIANTEN", ",".join(f"{z}-{b}-{g}" for g in ("klein", "gross") for b in (16, 64, 256) for z in ("halten", "auswahl", "beides"))).split(",")
REGELN = ("gefallene", "gestiegene", "unruhige", "markttief")
SCHRITTE, JE, GEDULD = int(os.environ.get("KI_SCHRITTE", 3000)), int(os.environ.get("KI_PRUEFEN", 100)), 8
STUECKE, WOCHEN, ZAHL = int(os.environ.get("KI_STUECKE", 6)), 26, 64


SPERRE = None      # Kursänderung in 250 Tagen je Zeile: Wer über die Hälfte verloren hat, bekommt höchstens den üblichen Anteil (reihe.py, „sicher“)
RUHIG = False      # Lernziel ohne den Teil des Ertrags, der nur vom stärkeren Mitgehen mit dem Markt kommt (reihe.py, „ruhig“)


class Netz(nn.Module):
    def __init__(s, F, name):
        super().__init__()
        s.ziel, blick, gross = name.split("-")
        s.blick = int(blick)
        s.p = {16: 4, 32: 4, 64: 8, 128: 8, 256: 16}[s.blick]
        b, lagen, aus = (256, 4, .2) if gross == "gross" else (96, 2, .2)
        lage = lambda: nn.TransformerEncoderLayer(b, 8, b * 3, aus, "gelu", batch_first=True, norm_first=True)
        s.ein, s.ort, s.zeit = nn.Linear(F * s.p, b), nn.Parameter(torch.randn(1, s.blick // s.p, b) * .02), nn.ModuleList(lage() for _ in range(lagen))
        s.quer = nn.ModuleList(lage() for _ in range(2)) if s.ziel not in ("halten", "takt") else []
        s.norm, s.aus = nn.LayerNorm(b), nn.Linear(b, 2)
        nn.init.zeros_(s.aus.weight); nn.init.zeros_(s.aus.bias)
        s.fern = torch.arange(-s.blick + 1, 1, device=G)

    def forward(s, X, Z):
        """Z: Wochen x Aktien, Zeilen in den Merkmalen. Heraus kommt das Geld je Aktie, 1 = so viel wie beim Halten."""
        da = Z >= 0
        x = X[Z.clamp(min=s.blick)[..., None] + s.fern].float()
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
        drin = torch.sigmoid(o[..., 0] + (0 if s.ziel == "takt" else 2))
        if s.ziel in ("halten", "takt"):
            return drin
        v = verteilen(torch.exp(torch.tanh(o[..., 1]) * math.log(10 if s.ziel == "stark" else 3)), da)
        if SPERRE is not None:
            for _ in range(2):
                v = verteilen(torch.where(SPERRE[Z.clamp(min=0)] < math.log(.5), v.clamp(max=1), v), da)
        return v if s.ziel in ("auswahl", "stark") else v * drin


def verteilen(v, da):
    v = v * da
    return v / (v.sum(1, keepdim=True) / da.sum(1, keepdim=True).clamp(min=1)).clamp(min=1e-6)


def nur(m, fremd):
    """Dieselben Tafeln mit nur den bekannten oder nur den nie gesehenen Aktien. Verteilt wird dann auch nur unter ihnen."""
    n = copy.copy(m)
    n.tafeln = [dict(k, T=k["T"][:, k["fremd"] == fremd], fremd=k["fremd"][k["fremd"] == fremd]) for k in m.tafeln]
    return n


def lernbar(m, bis, tage):
    """Regionen mit genug Tagen vor der Grenze. Europa beginnt später: Ohne diese Auswahl reichte ein Stück in die Prüfjahre hinein."""
    l = [(k, int(np.searchsorted(k["tage"], bis)) - tage - 2) for k in m.tafeln]
    return [x for x in l if x[1] > 50]


def verlust(netz, m, w, bis):
    l = lernbar(m, bis, WOCHEN * W)
    k, ende = l[int(w.integers(len(l)))]
    for _ in range(200):
        ab = int(w.integers(0, ende))
        Z = k["T"][ab:ab + WOCHEN * W:W]
        gut = torch.nonzero((Z >= 0).all(0))[:, 0]
        if len(gut) >= 20:
            break
    else:
        raise RuntimeError("Zu wenige Aktien in den Lernjahren")
    Z = Z[:, gut[torch.from_numpy(w.permutation(len(gut))[:ZAHL]).to(G)]]
    a, s = netz(m.d.X, Z), (m.d.basis[Z][..., 1].exp() * math.sqrt(W)).clamp(min=.005)
    if netz.ziel == "takt":
        # Je Aktie über ein halbes Jahr: mehr Geld in den guten Wochen als in den schlechten. Die kleine Strafe hält es davon ab, sich früh festzulegen
        x = a - a.mean(0, keepdim=True)
        return -(x * m.R[Z] / s).mean() + ((a[1:] - a[:-1]).abs() / s[1:]).mean() * h.KOSTEN + .02 * (x ** 2).mean()
    R = m.R[Z]
    if RUHIG:
        R = R - s / s.mean(1, keepdim=True) * R.mean(1, keepdim=True)
    return ((1 - a) * R / s).mean() + ((a[1:] - a[:-1]).abs() / s[1:]).mean() * h.KOSTEN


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


@torch.no_grad()
def lauf(m, wahl, von, bis, ab=0, schwelle=0.):
    """Ohne Unterbrechung durch die Testjahre handeln, auch jeder Wechsel zwischen den Abschnitten kostet. Je 40 Handelstage und im Schnitt der Regionen:
    Tag, Ertrag vor Kosten, volles Halten, Anteil im Markt, umgeschichtet (Kosten = Umgeschichtet mal Satz). Geändert wird nur über der Schwelle."""
    teile = {}
    for k in m.tafeln:
        Z = k["T"][np.searchsorted(k["tage"], von) + ab:np.searchsorted(k["tage"], bis):W]
        tage = k["tage"][np.searchsorted(k["tage"], von) + ab:np.searchsorted(k["tage"], bis):W]
        if len(Z) < 2 or tage[0] - von > 45:
            continue        # diese Region gibt es in den Kursen erst später
        da = Z >= 0
        a = torch.cat([wahl(z, z >= 0) for z in Z.split(8)])
        if schwelle:
            b = [a[0]]
            for i in range(1, len(a)):
                b.append(torch.where(((a[i] - b[-1]).abs() <= schwelle) & da[i - 1], b[-1], a[i]))
            a = torch.stack(b)
        a, R, n = a * da, torch.nan_to_num(m.R[Z]) * da, da.sum(1).clamp(min=1)
        um = torch.cat([torch.zeros(1, device=G), ((a[1:] - a[:-1]).abs() * da[1:] * da[:-1]).sum(1) / n[1:]])
        x = torch.stack([(a * R).sum(1) / n * 100, R.sum(1) / n * 100, a.sum(1) / n, um * 100], 1).cpu().numpy()
        je = 40 // W
        for i in range(0, len(x) - je + 1, je):
            y = x[i:i + je]
            teile.setdefault(i, []).append([int(tage[i]), y[:, 0].sum(), y[:, 1].sum(), y[:, 2].mean(), y[:, 3].sum()])
    return [[round(float(v), 4) for v in np.mean(x, 0)] for _, x in sorted(teile.items())]


def staffel(m, wahl, von, bis, schwelle=0.):
    """Das Geld in vier Töpfen, die an verschiedenen Tagen handeln: weniger Zufall durch den Wochentag."""
    l = [lauf(m, wahl, von, bis, ab, schwelle) for ab in range(0, W, max(1, W // 4))][:4]
    return [[round(float(v), 4) for v in np.mean(x, 0)] for x in zip(*l)]


def lohn(l, kosten, gegen=2):
    """Vorsprung je Abschnitt und doppelter Fehler. gegen=2 volles Halten, gegen=3 gleich viel Geld gehalten."""
    x = np.array(l)
    v = x[:, 1] - kosten * x[:, 4] - x[:, 2] * (1 if gegen == 2 else x[:, 3].mean())
    return float(v.mean()), float(2 * v.std(ddof=1) / math.sqrt(len(v)))


def zeiten(m, jahr, ende):
    return (t.tag(jahr - 2), t.tag(jahr - 1, 11, 25)), (t.tag(jahr), t.tag(jahr + 2) if not ende else int(m.d.tage.max()) + 1)


def lernen(m, name, jahr, s, grenzen=None):
    """Ein Netz. grenzen: Tage (lernen bis, auswählen von, auswählen bis) statt der festen Jahre (team_lernen.py). Zurück: Gewichte (None = lag in den Auswahljahren nie vor dem Halten, also hält es) und [Schritt, Note]. Bei „halt“ nur None."""
    bekannt, pruef, bis = nur(m, False), *((grenzen[1:], grenzen[0]) if grenzen else (zeiten(m, jahr, False)[0], t.tag(jahr - 3, 11, 25)))
    torch.manual_seed(s * 1000 + jahr); w = np.random.default_rng([s, jahr])
    netz = Netz(m.d.F, name).to(G)
    o = torch.optim.AdamW(netz.parameters(), 2e-4, weight_decay=.05)
    bestes, note, wann = None, 0., 0
    for n in range(1, SCHRITTE + 1):
        netz.train()
        for p in o.param_groups:
            p["lr"] = 2e-4 * min(1, n / 200)
        o.zero_grad(set_to_none=True)
        for _ in range(STUECKE):
            (verlust(netz, bekannt, w, bis) / STUECKE).backward()
        nn.utils.clip_grad_norm_(netz.parameters(), 1.); o.step()
        if n % JE == 0:
            netz.eval()
            x, f = lohn(lauf(bekannt, lambda Z, da: netz(m.d.X, Z), *pruef), h.KOSTEN, 3 if netz.ziel == "takt" else 2)
            if x / max(f, .05) > note:
                bestes, note, wann = {k: v.detach().clone() for k, v in netz.state_dict().items()}, x / max(f, .05), n
            elif n - wann >= GEDULD * JE:
                break
            if t.soll_halten():
                return None
    return bestes, [wann, round(note, 3)]


def spieler(m, name, gewichte):
    netz = Netz(m.d.F, name).to(G); netz.load_state_dict(gewichte); netz.eval()
    return lambda Z, da: netz(m.d.X, Z)


@torch.no_grad()
def jeaktie(m, wahl, von, bis):
    """Jede Aktie für sich über die ganzen Testjahre, je Liste in Prozent: Gewinn der KI nach Gebühren, und Vorsprung vor gleich viel Geld durchgehend."""
    ki, vor = [], []
    for k in m.tafeln:
        ab, ende = np.searchsorted(k["tage"], von), np.searchsorted(k["tage"], bis)
        Z = k["T"][ab:ende:W]
        a = torch.cat([wahl(z, z >= 0) for z in Z.split(8)])
        da = Z >= 0
        gut = da.float().mean(0) > .8
        a, R = a * da, torch.nan_to_num(m.R[Z]) * da
        x = (a * R).sum(0) - h.KOSTEN * (a[1:] - a[:-1]).abs().sum(0)
        ki += (x[gut] * 100).tolist(); vor += ((x - a.sum(0) / da.sum(0).clamp(min=1) * R.sum(0))[gut] * 100).tolist()
    return [[round(y, 2) for y in x] for x in (ki, vor)]


def messen(m, name, jahr, ende, netze, spieler=spieler):
    """Der Durchschnitt aller Netze an den Testjahren. netze: Liste aus (Gewichte, [Schritt, Note])."""
    bekannt, neu, (_, test) = nur(m, False), nur(m, True), zeiten(m, jahr, ende)
    if name in REGELN:
        wahl = lambda x: regel(x, name)
    else:
        alle = [spieler(m, name, g) if g is not None else lambda Z, da: torch.ones(Z.shape, device=G) for g, _ in netze]
        wahl = lambda x: lambda Z, da: sum(a(Z, da) for a in alle) / len(alle)
    e = dict(variante=name, jahr=jahr, netze=[x for _, x in netze], test=punkte(bekannt, wahl(bekannt), *test), fremd=punkte(neu, wahl(neu), *test))
    for s in (0, .5):
        e[f"staffel{s}"], e[f"staffelfremd{s}"] = staffel(bekannt, wahl(bekannt), *test, s), staffel(neu, wahl(neu), *test, s)
    if name.startswith("takt") or name == "markttief":
        e["jeaktie"] = jeaktie(m, wahl(m), *test)
    return e


def tabelle():
    alle = {}
    for f in sorted(glob.glob(f"{ORT}/*.json")):
        if os.path.basename(f).startswith("aktien-"):
            continue
        e = json.load(open(f))
        a = alle.setdefault(("ENDE " if os.path.basename(f).startswith("ende-") else "") + e["variante"], dict(test=[], fremd=[], jahre=[]))
        a["test"] += e["test"]; a["fremd"] += e["fremd"]; a["jahre"].append(guete(e["test"])[0])
    print("Punkte je zwei Monate, ± = doppelter Fehler\n" + f"{'Variante':24}{'gegen Halten':>16}{'nie gesehene':>16}{'gleich viel Geld':>18}{'im Markt':>10}{'Zeiträume vorn':>16}")
    for n, a in sorted(alle.items(), key=lambda x: (x[0].startswith("ENDE"), -guete(x[1]["test"])[0])):
        z = lambda l, s=2: "{:+.2f} ± {:.2f}".format(*guete(l, s))
        print(f"{n:24}{z(a['test']):>16}{z(a['fremd']):>16}{z(a['test'], 3):>18}{np.mean([x[4] for x in a['test']]):>10.0%}{sum(x > 0 for x in a['jahre']):>12} / {len(a['jahre'])}")


if __name__ == "__main__":
    ORT = f"{t.STAND}/handeln/{sys.argv[1]}" if len(sys.argv) > 1 else ORT
    tabelle()
