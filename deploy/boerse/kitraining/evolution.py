"""Dritte KI, die Evolutions-KI (genetischer Algorithmus): viele kleine Netze, Auswahl der besten, zufällige Veränderung. Gelernt wird über reihe.py.

Viele winzige Netze handeln je Generation dieselben zufälligen Jahre und Aktien durch, mit Gebühren. Das beste Achtel bekommt Nachkommen (Mischung aus
zwei Eltern, leicht verändert), der Rest fällt weg. Gemessen wird das Geld am Ende gegen volles Halten, kein Lernschritt je Woche.
Variante = Ziel-Wunsch-Breite. Ziel wie in handeln_gross.py (halten, auswahl, beides). Wunsch: „geld“ nur Ertrag, „ruhe“ zieht tiefere Rückschläge ab,
„gleich“ zählt nur Mehrertrag bei gleichem Risiko (der Teil, der bloß stärkeres Mitgehen mit dem Markt ist, fällt weg).
Zeiträume, Messung, Regeln und Tabelle kommen aus handeln_gross.py, damit beide vergleichbar bleiben. Es handelt am Ende der Durchschnitt der Eltern.
Gegenprobe (Ordner mit -gemischt): Tage je Aktie gemischt. Was dann noch an Vorsprung bleibt, kommt nur daher, welche Aktien überlebt haben.
"""
import math, os
import numpy as np
import torch
import trainieren as t
import handeln_lernen as h
import handeln_gross as g

G, W = t.G, h.WOCHE
VOLK, GENERATIONEN, JE, GEDULD = int(os.environ.get("KI_VOLK", 512)), int(os.environ.get("KI_GENERATIONEN", 3000)), int(os.environ.get("KI_PRUEFEN", 50)), 16
JAHRE, WOCHEN, ZAHL = 8, 260 // W, 64   # acht Spieljahre je Generation
ELTERN = VOLK // 8


def sehen(X, Z):
    """Heute, Schnitt der letzten Woche und vor einem Monat. Mehr Vorgeschichte steckt schon in den Merkmalen (bis 250 Tage)."""
    z = Z.clamp(min=30)
    woche = sum(X[z - i].float() for i in range(5)) / 5
    return torch.cat([X[z].float(), woche, X[z - 20].float()], -1).clamp(-5, 5)


class Volk:
    """Alle Netze einer Evolution als eine Zahlentafel: Netz x Gewichte."""
    def __init__(s, F, name, zufall):
        s.ziel, s.wunsch, b = name.split("-")
        s.E, s.b, s.z = F * 3, int(b), zufall
        # Veränderungen so groß, dass jede Schicht gleich viel davon abbekommt
        s.mass = torch.cat([torch.full((s.E * s.b,), 1 / math.sqrt(s.E)), torch.ones(s.b), torch.full((s.b * 2,), 1 / math.sqrt(s.b)), torch.ones(2)]).to(G)
        s.w = s.rausch(VOLK) * s.mass * .5
        s.w[:, -2 * s.b - 2:] *= .1          # fängt nahe beim Halten an
        s.schritt = torch.full((VOLK, 1), .1, device=G)

    def rausch(s, n, breite=None):
        return torch.randn(n, breite or len(s.mass), device=G, generator=s.z)

    def handeln(s, w, x, da):
        """w: Netze x Gewichte, x: Wochen x Aktien x Eingaben → Netze x Wochen x Aktien, 1 = wie beim Halten."""
        n, (wo, ak, _), e = len(w), x.shape, s.E * s.b
        v = torch.tanh(torch.matmul(x.reshape(1, wo * ak, s.E), w[:, :e].reshape(n, s.E, s.b)) + w[:, None, e:e + s.b])
        o = torch.matmul(v, w[:, e + s.b:e + 3 * s.b].reshape(n, s.b, 2)) + w[:, None, -2:]
        o = o.reshape(n, wo, ak, 2)
        drin = torch.sigmoid(o[..., 0] * 3 + 4) * da   # anfangs 98 % drin
        if s.ziel == "halten":
            return drin
        v = torch.exp(torch.tanh(o[..., 1]) * math.log(3)) * da
        v = v / (v.sum(2, keepdim=True) / da.sum(1).clamp(min=1)[None, :, None]).clamp(min=1e-6)
        return v if s.ziel == "auswahl" else v * drin

    def note(s, m, w, bis):
        """Ein Jahr handeln. Zurück: Vorsprung im Geldzuwachs (log), bei „ruhe“ dazu der halbe Unterschied im tiefsten Rückschlag."""
        for _ in range(200):
            l = g.lernbar(m, bis, WOCHEN * W)
            k, ende = l[int(w.integers(len(l)))]
            ab = int(w.integers(0, ende))
            Z = k["T"][ab:ab + WOCHEN * W:W]
            gut = torch.nonzero((Z >= 0).all(0))[:, 0]
            if len(gut) >= 20:
                break
        else:
            raise RuntimeError("Zu wenige Aktien in den Lernjahren")
        Z = Z[:, gut[torch.from_numpy(w.permutation(len(gut))[:ZAHL]).to(G)]]
        R, a = m.R[Z], s.handeln(s.w, sehen(m.d.X, Z), Z >= 0)
        kosten = h.KOSTEN * (a[:, 1:] - a[:, :-1]).abs().mean(2)
        geld = (a * R).mean(2); geld[:, 1:] -= kosten
        if s.wunsch == "gleich":
            x, y = R.mean(1) - R.mean(), geld - geld.mean(1, keepdim=True)
            mit = (y * x).sum(1) / (x * x).sum()
            return (geld.mean(1) - mit * R.mean()) * WOCHEN
        geld, halten = torch.log1p(geld.clamp(min=-.9)).cumsum(1), torch.log1p(R.mean(1)).cumsum(0)[None]
        n = geld[:, -1] - halten[:, -1]
        if s.wunsch == "ruhe":
            tief = lambda x: (x.cummax(1).values - x).amax(1)
            n = n + .5 * (tief(halten) - tief(geld))
        return n

    def generation(s, m, w, bis):
        n = torch.stack([s.note(m, w, bis) for _ in range(JAHRE)])
        # Rang je Spieljahr statt Punkte: Ein einzelnes wildes Jahr soll nicht allein entscheiden
        rang = n.argsort(1).argsort(1).float().mean(0)
        beste = rang.topk(ELTERN).indices
        e, sch = s.w[beste], s.schritt[beste]
        p, q = (torch.randint(ELTERN, (VOLK - ELTERN,), device=G, generator=s.z) for _ in range(2))
        misch = torch.rand(VOLK - ELTERN, 1, device=G, generator=s.z)
        neu = (sch[p] * torch.exp(.2 * s.rausch(VOLK - ELTERN, 1))).clamp(.002, .5)
        kind = e[p] * misch + e[q] * (1 - misch) + s.rausch(VOLK - ELTERN) * s.mass * neu
        s.w, s.schritt = torch.cat([e, kind * (1 - .0005)]), torch.cat([sch, neu])
        return e

    def wahl(s, X, eltern):
        return lambda Z, da: s.handeln(eltern, sehen(X, Z), da).mean(0)


@torch.no_grad()
def lernen(m, name, jahr, s):
    """Eine Evolution. Zurück: die Eltern der besten Generation (None = lag in den Auswahljahren nie vor dem Halten) und [Generation, Note]."""
    bekannt, (pruef, _) = g.nur(m, False), g.zeiten(m, jahr, False)
    w, v = np.random.default_rng([s, jahr]), Volk(m.d.F, name, torch.Generator(G).manual_seed(s * 1000 + jahr))
    bestes, note, wann = None, 0., 0
    for n in range(1, GENERATIONEN + 1):
        e = v.generation(bekannt, w, t.tag(jahr - 3, 11, 25))
        if n % JE == 0:
            x, f = g.lohn(g.lauf(bekannt, v.wahl(m.d.X, e), *pruef), h.KOSTEN)
            if x / max(f, .05) > note:
                bestes, note, wann = e.clone(), x / max(f, .05), n
            elif n - wann >= GEDULD * JE:
                break
            if t.soll_halten():
                return None
    return bestes, [wann, round(note, 3)]


def spieler(m, name, eltern):
    return Volk(m.d.F, name, torch.Generator(G)).wahl(m.d.X, eltern)
