"""Live KI Training: eine KI für alle Aktien schätzt, wie stark der Kurs in den nächsten 5 und 20 Tagen schwankt.

Läuft im Abbild mixa3607/pytorch-gfx906 auf der Radeon VII (Start: kilauf.py), bis die Datei „halt“ auftaucht.
Alles liegt in /stand: stand.pt (Gewichte, Lernstand, Meister; jede Minute und beim Anhalten gesichert,
stand.vorher.pt ist die Fassung davor), anzeige.json (für die Seite), prognosen.json (Schätzung des Meisters je Aktie).

Der Meister ist eine Mannschaft aus höchstens acht Netzen, gerechnet wird ihr Durchschnitt. Ein Herausforderer lernt, bis er in den Prüfjahren
nicht mehr besser wird. Dann wird probiert: allein, zusätzlich in der Mannschaft oder anstelle eines Mitglieds. Nur wenn die Prüfjahre dadurch
besser werden, ändert sich der Meister. So wird er mit der Zeit feiner und in den Prüfjahren nie schlechter. Jeder dritte Herausforderer fängt
nicht bei null an, sondern lernt von einem Mitglied aus in kleineren Schritten weiter. Die Testjahre entscheiden nie mit, sie stehen nur daneben.

Das Modell ist ein kleiner Transformer. Er startet bei der einfachen Rechnung (HAR: Regression auf die Schwankung über 5 bis 200 Tage)
und lernt nur, was diese falsch macht. Ohne Wissen ist er also genau so gut wie sie, nie zufällig schlechter.
"""
import hashlib, json, math, os, random, signal, sys, time
import numpy as np
import torch
import torch.nn as nn

STAND, KURSE = os.environ.get("KI_STAND", "/stand"), os.environ.get("KI_KURSE", "/stand/kurse")
GEGENPROBE = "--gegenprobe" in sys.argv or os.environ.get("KI_GEGENPROBE") == "1"          # Tage je Aktie gemischt: Dann darf nichts zu lernen sein
GRENZE = float(os.environ.get("KI_SEKUNDEN", "0"))  # nur zum Ausprobieren
# Die zweite KI (KI_ART=krypto) rechnet mit Vier-Stunden-Kerzen: sechs je Tag, rund um die Uhr. „Tag“ heißt im Folgenden dann „Kerze“, und alle
# Grenzen und Tabellen sind sechsmal so lang. Geschätzt wird ein Tag und eine Woche voraus.
KRYPTO = os.environ.get("KI_ART") == "krypto"
JE_TAG = 6 if KRYPTO else 1
TAFEL = 40000 * JE_TAG
JAHR = 365 * 6 if KRYPTO else 252
FENSTER, VORLAUF, HORIZONTE = 256, 260, (6, 42) if KRYPTO else (5, 20)
Q = (0.05, 0.25, 0.5, 0.75, 0.95)
tag = lambda j, m=1, t=1: (np.datetime64(f"{j}-{m:02d}-{t:02d}") - np.datetime64("1970-01-01")).astype(int) * JE_TAG
# Vor jeder Grenze bleibt gut ein Monat frei, denn das Ziel reicht 20 Handelstage voraus.
LERN_BIS, PRUEF_AB, PRUEF_BIS, TEST_AB = tag(2021, 11, 25), tag(2022), tag(2023, 11, 25), tag(2024)
G = "cuda" if torch.cuda.is_available() else "cpu"
halt = False


def anhalten(*_):
    global halt
    halt = True


def soll_halten(seit=time.time()):
    return halt or os.path.exists(f"{STAND}/halt") or (GRENZE and time.time() - seit > GRENZE)


def schreiben(name, daten):
    with open(f"{STAND}/{name}.neu", "w") as f:
        json.dump(daten, f, ensure_ascii=False)
    os.replace(f"{STAND}/{name}.neu", f"{STAND}/{name}")


def region(s):
    """Der Gesamtmarkt einer Aktie: nur Börsen, die gleichzeitig schließen, sonst sähe sie in die Zukunft."""
    if KRYPTO:
        return "KRYPTO"
    e = s.rsplit(".", 1)[1] if "." in s else ""
    return "US" if e in ("", "TO", "SA") else e if e in ("T", "KS", "HK", "AX", "NS") else "EU"


def fremd(s):
    """15 % der Aktien bekommt die KI beim Lernen nie zu sehen. Hängt nur am Kürzel, bleibt also immer gleich."""
    return int(hashlib.md5(s.encode()).hexdigest(), 16) % 100 < 15


def mittel(x, n):
    """Gleitendes Mittel über die letzten n Werte (der aktuelle zählt mit); am Anfang über weniger."""
    c = np.concatenate([[0.0], np.cumsum(x)])
    i = np.arange(1, len(x) + 1)
    a = np.maximum(i - n, 0)
    return (c[i] - c[a]) / (i - a)


# Zusätzliche Eingaben, einzeln schaltbar (KI_EXTRA="vix,zins"). Gemessen am 27.12.2026: Zinsen, Öl und Dollar helfen nicht, ähnliche Aktien
# („gleiche“) in den Auswahljahren auch nicht. Voreingestellt ist die Auswahl, die dort vorn lag und sich an nie gesehenen Aktien bestätigt hat.
REIHEN = {"vix": ("^VIX", "^VIX3M"), "zins": ("^TNX",), "oel": ("CL=F",), "dollar": ("EURUSD=X",)}
EXTRA = [x for x in os.environ.get("KI_EXTRA", "volumen,btc,uhr" if KRYPTO else "vix,volumen,termine").split(",") if x]


def reihen(name):
    """Angstindex, Zinsen, Öl oder Dollar als Merkmale je Kalendertag. Gilt am Tag selbst; wer wann was wissen darf, regelt laden()."""
    roh = []
    for s in REIHEN[name]:
        k = np.fromfile(f"{KURSE}/{s}.v6").reshape(-1, 6)
        k = k[k[:, 4] != 0]
        roh.append((k[:, 0].astype(int), k[:, 4]))
    t, w = roh[0]
    hinter = lambda x, n: x - x[np.maximum(np.arange(len(x)) - n, 0)]
    if name == "vix":
        a = np.log(w / 100 / math.sqrt(252))
        gibt = t >= roh[1][0][0]   # den Dreimonatswert gibt es erst seit 2006; fehlt er an einem Tag, gilt der letzte bekannte
        drei = roh[1][1][np.maximum(np.searchsorted(roh[1][0], t, "right") - 1, 0)]
        m = [a + 4.6, hinter(a, 1) * 5, hinter(a, 5) * 3, a - mittel(a, 20), np.where(gibt, np.log(drei / w), 0) * 3]
    elif name == "zins":
        x = np.diff(w, prepend=w[0])
        m = [np.log(np.sqrt(mittel(x * x, 20)) + 1e-3) + 3, hinter(w, 20), w / 3 - 1]
    else:
        x = np.clip(np.diff(np.log(np.maximum(w, 1)) if name == "oel" else np.log(w), prepend=0), -.3, .3)   # Öl war 2020 einen Tag lang negativ
        x[0] = 0
        v = np.sqrt(mittel(x * x, 20)) + 1e-4
        m = [np.log(v) + (4 if name == "oel" else 5.2), np.clip(np.convolve(x, np.ones(5))[:len(x)] / v / 2.2, -5, 5)]
    voll = np.zeros((40000, len(m)))
    voll[t] = np.stack(m, 1)
    gut = np.zeros(40000, int); gut[t] = t
    return voll[np.maximum.accumulate(gut)]


def verwandte(roh, markt_r, zahl=8):
    """Statt einer Branchenliste: Welche acht Aktien derselben Region bewegten sich in den Lernjahren am ähnlichsten, wenn der Gesamtmarkt
    abgezogen ist? Je Aktie und Tag: ihre mittlere Bewegung und wie unruhig sie gemessen an ihrem eigenen Alltag sind."""
    aus = [None] * len(roh)
    for reg in {region(x[0]) for x in roh}:
        nr = [i for i, x in enumerate(roh) if region(x[0]) == reg]
        ab, ende = min(roh[i][1][0] for i in nr), max(roh[i][1][-1] for i in nr) + 1
        R, U = (np.full((ende - ab, len(nr)), np.nan, np.float32) for _ in range(2))
        for j, i in enumerate(nr):
            d, x = roh[i][1] - ab, roh[i][3]
            R[d, j] = x
            U[d, j] = np.minimum(x * x / (mittel(x * x, 250) + 1e-7), 60)
        m = slice(max(0, LERN_BIS - ab - 2200), max(1, LERN_BIS - ab + 1))
        Z = R[m] - markt_r[reg][ab:ende][m][:, None]
        da = ~np.isnan(Z)
        Z = np.where(da, Z, 0)
        Z = Z / (np.sqrt((Z ** 2).sum(0) / np.maximum(da.sum(0), 1)) + 1e-9)
        gemeinsam = da.astype(np.float32).T @ da.astype(np.float32)
        K = np.where(gemeinsam >= 250, (Z.T @ Z) / np.maximum(gemeinsam, 1), -9)
        np.fill_diagonal(K, -9)
        for j, i in enumerate(nr):
            p = np.argsort(-K[j])[:zahl]
            p = p[K[j][p] > .05]
            d = roh[i][1] - ab
            if len(p) < 3:   # zu jung oder ohne Verwandte: die ganze Region
                p = np.arange(len(nr))
            with np.errstate(all="ignore"):
                g = ~np.isnan(R[d][:, p])
                n = np.maximum(g.sum(1), 1)
                aus[i] = (np.where(g, R[d][:, p], 0).sum(1) / n, np.where(g.any(1), np.where(g, U[d][:, p], 0).sum(1) / n, 1.0))
    return aus


def termine(r, v60):
    """Quartalszahlen kommen alle drei Monate um dieselbe Zeit. Sprang der Kurs vor einem, zwei, drei, vier Quartalen in dem Fenster, das jetzt
    bevorsteht? Alles liegt mindestens 40 Handelstage zurück."""
    n, u = len(r), np.minimum(np.abs(r) / np.concatenate([np.exp(v60[:1]), np.exp(v60[:-1])]), 8)
    def fenster(lag, von, bis):   # höchster Ausschlag an den Tagen i-lag+von … i-lag+bis
        a = np.stack([np.concatenate([np.zeros(lag - k), u])[:n] for k in range(von, bis + 1)])
        return a.max(0)
    kurz, lang = [fenster(x, -1, 7) for x in (63, 126, 189, 252)], [fenster(x, 1, 20) for x in (63, 126, 189, 252)]
    i = np.arange(n)
    letzter = np.maximum.accumulate(np.where(u > 4, i, -200))
    return np.stack([kurz[0] / 3 - 1, kurz[3] / 3 - 1, sum(kurz) / 12 - 1, lang[3] / 3 - 1, sum(lang) / 12 - 1, np.minimum(i - letzter, 130) / 63 - 1], 1)


def laden():
    """Kurse zu Merkmalen. Alles an einem Tag stammt aus diesem Tag oder von früher."""
    roh = []
    for f in sorted(os.listdir(KURSE)):
        if not f.endswith(".v6") or f[0] == "^" or "=" in f:
            continue
        k = np.fromfile(f"{KURSE}/{f}").reshape(-1, 6)
        k = k[(k[:, 1:5] > 0).all(1)]
        if len(k) < VORLAUF + FENSTER + 50:
            continue
        d, o, h, l, c, um = k[:, 0].astype(int), *k[:, 1:].T
        r = np.clip(np.diff(np.log(c), prepend=np.log(c[0])), -.5, .5)
        if (r == 0).mean() > .25:
            continue   # kaum gehandelt
        sp = np.clip(np.log(np.maximum(h, l) / np.minimum(h, l)), 0, .5)
        lu = np.clip(np.log(o[1:] / c[:-1]), -.5, .5)
        lu = np.concatenate([[0.0], lu])
        if GEGENPROBE:
            p = np.random.default_rng(len(roh)).permutation(len(r))
            r, sp, lu, um = r[p], sp[p], lu[p], um[p]
        roh.append((f[:-3], d, c, r, sp, lu, um))
    maerkte = {}
    for s, d, c, r, sp, lu, um in roh:
        summe, zahl = maerkte.setdefault(region(s), (np.zeros(TAFEL), np.zeros(TAFEL)))
        np.add.at(summe, d, r); np.add.at(zahl, d, 1)
    markt, markt_r = {}, {}
    for m, (summe, zahl) in maerkte.items():
        t = np.nonzero(zahl >= max(3, zahl.max() * .2))[0]
        r = summe[t] / zahl[t]
        markt_r[m] = np.zeros(TAFEL, np.float32); markt_r[m][t] = r
        p = np.cumsum(r)
        s5, s20, s250 = (np.log(np.sqrt(mittel(r * r, n)) + 1e-4) for n in (5, 20, 250))
        w = np.stack([np.clip(r / np.exp(s20), -6, 6), s5 + 4.6, s20 + 4.6, s5 - s250,
                      *((p - mittel(p, n)) / (np.exp(s250) * math.sqrt(n)) for n in (50, 200))], 1)
        voll = np.zeros((TAFEL, w.shape[1]))
        voll[t] = w
        gut = np.zeros(TAFEL, int); gut[t] = t
        markt[m] = voll[np.maximum.accumulate(gut)]
    # New York schließt nach allen anderen Börsen: Angstindex und Zinsen desselben Tages kennen am Abend nur dortige Aktien, alle anderen den
    # Vortag. Öl und Währungen laufen noch weiter, da gilt für alle der Vortag.
    vortag = lambda w: np.concatenate([w[:1], w[:-1]])
    heute = {x: reihen(x) for x in EXTRA if x in REIHEN}
    fuer = lambda us: np.concatenate([np.zeros((TAFEL, 0)), *(w if us and x in ("vix", "zins") else vortag(w) for x, w in heute.items())], 1)
    aussen = {True: fuer(True), False: fuer(False)}
    leit = None
    if "btc" in EXTRA:   # Bitcoin gibt den Takt vor: seine letzte Bewegung und seine Unruhe, zur selben Zeit für alle bekannt
        _, t, _, r, *_ = next(x for x in roh if x[0] == "BTC")
        s6, s42, s250 = (np.log(np.sqrt(mittel(r * r, n)) + 1e-4) for n in (6, 42, 250))
        voll = np.zeros((TAFEL, 5))
        voll[t] = np.stack([np.clip(r / np.exp(s42), -6, 6), s6 + 4.6, s42 + 4.6, s6 - s250, np.log(np.abs(r) + 1e-3) - s42], 1)
        gut = np.zeros(TAFEL, int); gut[t] = t
        leit = voll[np.maximum.accumulate(gut)]
    nah = verwandte(roh, markt_r) if "gleiche" in EXTRA else None
    X, H, Y, info, ab = [], [], [], [], 0
    for nr, (s, d, c, r, sp, lu, um) in enumerate(roh):
        n = len(r)
        v = {k: np.log(np.sqrt(mittel(r * r, k)) + 1e-4) for k in (5, 10, 20, 60, 120, 250)}
        sl = {k: np.log(np.sqrt(mittel(sp * sp, k) / 2.77) + 1e-4) for k in (5, 20, 60)}
        # Mittlere Ausschläge ohne Quadrat (einzelne Sprünge zählen weniger) und die sehr lange Sicht. Ohne sie war die einfache Rechnung zu
        # schwach: Bei gemischten Kursen, wo es nichts zu lernen gibt, schlug die KI sie um 3 bis 6 %.
        b = np.abs(r)
        ab_ = {k: np.log(mittel(b, k) + 1e-4) for k in (20, 60, 250, 1500)}
        wz = {k: np.log(mittel(np.sqrt(b), k) + 1e-3) * 2 for k in (60, 250, 1500)}
        lang = np.log(np.sqrt(mittel(r * r, 1500)) + 1e-4)
        p, e = np.cumsum(r), np.exp(v[60])
        m = markt[region(s)][d]
        x = np.stack([np.clip(r / e, -8, 8), np.log(np.abs(r) + 1e-3) - v[60], np.log(sp + 1e-3) - v[60], np.clip(lu / e, -8, 8),
                      *(np.clip((p - mittel(p, k)) / (e * math.sqrt(k)), -5, 5) for k in (5, 10, 20, 50, 100, 200)),
                      v[5] - v[250], v[20] - v[250], v[60] - v[250], v[20] + 4.2, v[250] + 4.2, lang - v[250], ab_[60] - v[60], wz[250] - v[250]], 1)
        z = aussen[region(s) == "US"][d]
        if "volumen" in EXTRA:
            u = np.log(np.where(um > 0, um, np.nan))
            gut = np.maximum.accumulate(np.where(np.isnan(u), 0, np.arange(n)))   # ohne Angabe gilt der letzte bekannte Umsatz
            u = np.nan_to_num(u[gut], nan=0.0)
            z = np.concatenate([z, np.clip(np.stack([u - mittel(u, 20), mittel(u, 5) - mittel(u, 60), mittel(u, 20) - mittel(u, 250)], 1), -4, 4)], 1)
        if nah:
            pr, pu = nah[nr]
            z = np.concatenate([z, np.stack([np.clip(pr / e, -5, 5), *(np.log(mittel(pu, k) + .05) for k in (1, 5, 20))], 1)], 1)
        if leit is not None:
            z = np.concatenate([z, leit[d]], 1)
        if "uhr" in EXTRA:   # Tageszeit und Wochenende: Nachts und sonntags ist weniger los
            z = np.concatenate([z, np.stack([np.sin(d % 6 * math.pi / 3), np.cos(d % 6 * math.pi / 3), np.sin((d // 6 + 3) % 7 * 2 * math.pi / 7), np.cos((d // 6 + 3) % 7 * 2 * math.pi / 7)], 1)], 1)
        if "termine" in EXTRA:
            z = np.concatenate([z, termine(r, v[60])], 1)
        X.append(np.concatenate([x, m, z], 1).astype(np.float32))
        H.append(np.stack([*(v[k] + 4.2 for k in v), *(sl[k] + 4.2 for k in sl), *(x + 4.2 for x in (*ab_.values(), *wz.values(), lang)), m[:, 1], m[:, 2], *z.T, np.ones(n)], 1).astype(np.float32))
        c2, cs = np.concatenate([[0.0], np.cumsum(r * r)]), np.concatenate([[0.0], np.cumsum(r)])
        y = np.full((n, 4), np.nan, np.float32)
        for j, h in enumerate(HORIZONTE):
            i = np.arange(n - h)
            i = i[d[i + h] - d[i] <= h + 2] if KRYPTO else i   # Handelspause im Ziel: kein Beispiel
            y[i, j] = np.log(np.sqrt((c2[i + 1 + h] - c2[i + 1]) / h) + 1e-3)
            y[i, 2 + j] = cs[i + 1 + h] - cs[i + 1]
        Y.append(y)
        info.append(dict(symbol=s, ab=ab, n=n, fremd=fremd(s), d=d, c=c, r=r, v20=v[20]))
        ab += n
    tage = np.concatenate([i["d"] for i in info])
    fr = np.concatenate([np.full(i["n"], i["fremd"]) for i in info])
    pos = np.concatenate([np.arange(i["n"]) for i in info])
    return X, H, Y, info, tage, fr, pos


class Daten:
    def __init__(s):
        X, H, Y, s.info, tage, fr, pos = laden()
        s.stempel = kursstempel()
        s.X, s.H, s.Y = (torch.from_numpy(np.concatenate(a)).to(G) for a in (X, H, Y))
        s.F = s.X.shape[1]
        alt = (pos >= VORLAUF + FENSTER) & ~np.isnan(np.concatenate(Y)).any(1)
        s.lern = np.nonzero(alt & (tage <= LERN_BIS) & ~fr)[0]
        w = np.random.default_rng(1)
        probe = lambda m, n: np.sort(w.permutation(np.nonzero(m)[0])[:n])
        s.teile = {k: torch.from_numpy(v).to(G) for k, v in dict(
            pruef=probe(alt & (tage >= PRUEF_AB) & (tage <= PRUEF_BIS), 60000),
            test=probe(alt & (tage >= TEST_AB) & ~fr, 60000), fremd=probe(alt & (tage >= TEST_AB) & fr, 60000)).items()}
        s.tage = tage
        L = torch.from_numpy(s.lern).to(G)
        s.lern_g = L
        # HAR: kleinste Quadrate, nur aus den Lernjahren
        h, y = s.H[L].double(), s.Y[L, :2].double()
        s.har = torch.linalg.solve(h.T @ h + 1e-3 * torch.eye(h.shape[1], device=G, dtype=torch.double), h.T @ y).float()
        s.basis = s.H @ s.har                          # log Schwankung je Tag, 5 und 20 Tage voraus
        s.wurzel = torch.tensor([math.sqrt(x) for x in HORIZONTE], device=G)
        s.ziel = s.Y[:, 2:] / (s.basis.exp() * s.wurzel)    # Kursänderung in erwarteten Schwankungen
        z = s.ziel[L[torch.randperm(len(L), device=G)[:400000]]]
        s.q0 = torch.quantile(z, torch.tensor(Q, device=G), dim=0).T   # 2 x 5
        s.streu = ((s.Y[L, :2] - s.basis[L]) ** 2).mean(0)


class Netz(nn.Module):
    """Transformer: Die letzten 256 Tage in Stücken, dazu die einfache Rechnung als Startwert."""
    def __init__(s, F, H, a):
        super().__init__()
        s.p, h = a["stueck"], a["breite"]
        s.sieht = min(FENSTER, a.get("kurz", 0) * s.p) or FENSTER   # nur so viele der letzten Tage, der Rest ist ausgeblendet
        s.ein, s.lage, s.neben = nn.Linear(F * s.p, h), nn.Parameter(torch.randn(1, FENSTER // s.p, h) * .02), nn.Linear(H, h)
        s.bl = nn.ModuleList(nn.TransformerEncoderLayer(h, 8, h * 3, a["ausfall"], "gelu", batch_first=True, norm_first=True) for _ in range(a["lagen"]))
        s.norm, s.aus = nn.LayerNorm(h), nn.Linear(h, 12)
        nn.init.zeros_(s.aus.weight); nn.init.zeros_(s.aus.bias)

    def forward(s, x, h):
        if s.sieht < FENSTER:
            x = torch.cat([torch.zeros_like(x[:, :-s.sieht]), x[:, -s.sieht:]], 1)
        z = s.ein(x.reshape(len(x), FENSTER // s.p, -1)) + s.lage + s.neben(h)[:, None]
        for b in s.bl:
            z = b(z)
        o = s.aus(s.norm(z[:, -1] + z.mean(1)))
        return o[:, :2], o[:, 2:].reshape(-1, 2, 5)


class Mannschaft(nn.Module):
    """Der Durchschnitt mehrerer Netze. Für die Messungen sieht sie aus wie ein einzelnes."""
    def __init__(s, netze):
        super().__init__()
        s.netze = nn.ModuleList(netze)

    def forward(s, x, h):
        v, q = zip(*(n(x, h) for n in s.netze))
        return torch.stack(v).mean(0), torch.stack(q).mean(0)


RUECK = torch.arange(-FENSTER + 1, 1, device=G)
QT = torch.tensor(Q, device=G)


def vorhersage(netz, d, i):
    dv, dq = netz(d.X[i[:, None] + RUECK], d.H[i])
    v = d.basis[i] + dv
    return v, (d.q0 + dq) * dv.exp()[:, :, None]


def pinball(q, z):
    u = z[:, :, None] - q
    return torch.maximum(QT * u, (QT - 1) * u).mean((0, 2))


def verlust(netz, d, i, misch=0.):
    """misch > 0 (Mixup): je zwei Beispiele werden überblendet. Einen Tag, den es nie gab, kann die KI nicht wiedererkennen, also merkt sie sich
    keine einzelnen Tage mehr. Das war ihr Hauptfehler (lernen_messen.py, Runde 1 bis 3)."""
    y, z = d.Y[i, :2], d.ziel[i].clamp(-12, 12)
    if not misch:
        v, q = vorhersage(netz, d, i)
        return (((v - y) ** 2).mean(0) / d.streu).sum() + 4 * pinball(q, z).sum()
    la, p = torch.distributions.Beta(misch, misch).sample((len(i), 1)).to(G), torch.randperm(len(i), device=G)
    m = lambda t: la * t + (1 - la) * t[p]
    x = d.X[i[:, None] + RUECK]
    dv, dq = netz(la[:, :, None] * x + (1 - la[:, :, None]) * x[p], m(d.H[i]))
    v, q = m(d.basis[i]) + dv, (d.q0 + dq) * dv.exp()[:, :, None]
    # Das Band soll beide Ausgänge treffen, jeden nach seinem Anteil. Ein gemittelter Ausgang wäre einer, den es so nie gibt.
    fehler = lambda t: torch.maximum(QT * (t[:, :, None] - q), (QT - 1) * (t[:, :, None] - q)).mean(2)
    return (((v - m(y)) ** 2).mean(0) / d.streu).sum() + 4 * (la * fehler(z) + (1 - la) * fehler(z[p])).mean(0).sum()


@torch.no_grad()
def messen(netz, d, teil):
    """Fehler der KI gegen die zwei einfachen Rechnungen. Positiv heißt: weniger Fehler, in Prozent."""
    netz.eval()
    i = d.teile[teil]
    vs, qs = zip(*(vorhersage(netz, d, b) for b in i.split(4096)))
    v, q, y, z = torch.cat(vs), torch.cat(qs), d.Y[i, :2], d.ziel[i].clamp(-12, 12)
    mse = lambda a: ((a - y) ** 2).mean(0)
    f = mse(v)
    w = d.H[i, 2:3] - 4.2       # „es schwankt weiter wie in den letzten 20 Tagen“, im Mittel richtig gestellt
    w = w + (y - w).mean(0)
    pb, p0 = pinball(q, z), pinball(d.q0.expand(len(i), 2, 5), z)
    netz.train()
    g = lambda t: [round(float(x), 3) for x in t]
    a = dict(regel=g(100 * (1 - f / mse(w))), har=g(100 * (1 - f / mse(d.basis[i]))), band=g(100 * (1 - pb / p0)),
             im90=g(100 * ((z >= q[:, :, 0]) & (z <= q[:, :, 4])).float().mean(0)), zahl=len(i))
    a["note"] = round((sum(a["har"]) + 2 * sum(a["band"])) / 4, 4)
    return a


@torch.no_grad()
def alle_schaetzen(netz, d, k, von=None, tagesende=False):
    """Schätzung für 20 Tage an jedem Tag einer Aktie ab von; sonst nur der letzte."""
    i = np.arange(k["n"])[-1:] if von is None else np.nonzero(k["d"] >= von)[0]
    i = i[i >= FENSTER + VORLAUF]
    if tagesende:   # Krypto: die letzte Kerze jedes Tages genügt
        i = i[k["d"][i] % JE_TAG == JE_TAG - 1]
    if not len(i):
        return i, None, None
    netz.eval()
    v, q = zip(*(vorhersage(netz, d, b) for b in torch.from_numpy(i + k["ab"]).to(G).split(4096)))
    netz.train()
    return i, torch.cat(v).cpu().numpy(), (torch.cat(q) * (d.basis[torch.from_numpy(i + k["ab"]).to(G)].exp() * d.wurzel)[:, :, None]).cpu().numpy()


def handeln(netz, d):
    """Bringt die Schätzung Geld? Ab 2024: Wird es unruhiger als im Jahr davor üblich, ist weniger im Markt. Einmal je Woche, 0,1 % Kosten."""
    def lauf(r, ziel):
        wert, spitze, tief, anteil = 1.0, 1.0, 0.0, 0.0
        for t in range(len(r)):
            if t % HORIZONTE[0] == 0 and abs(ziel[t] - anteil) > .1 or t == 0:
                wert *= 1 - .001 * abs(ziel[t] - anteil); anteil = ziel[t]
            wert *= 1 + anteil * (math.exp(r[t]) - 1)
            spitze = max(spitze, wert); tief = max(tief, 1 - wert / spitze)
        return 100 * (wert - 1), 100 * tief
    alle = [k for k in d.info if k["d"][-1] - TEST_AB > 200 * JE_TAG]
    w = np.random.default_rng(2)
    alle = [alle[j] for j in sorted(w.permutation(len(alle))[:200])]
    erg = {n: [] for n in ("ki", "regel", *(f"h{a}" for a in range(1, 11)))}
    for k in alle:
        i, v, _ = alle_schaetzen(netz, d, k, TEST_AB)
        i, v = i[:-1], v[:-1, 1]
        if len(i) < 100:
            continue
        r = k["r"][i + 1]
        ueblich = np.array([np.median(k["v20"][max(0, t - 250 * JE_TAG):t + 1:JE_TAG]) for t in i])
        # Beide sollen im Mittel gleich viel im Markt haben können: gemessen am selben „üblich“, der Versatz der KI kommt aus den Lernjahren
        for n, x in (("ki", v - VERSATZ[0]), ("regel", k["v20"][i])):
            erg[n].append(lauf(r, np.clip(np.exp(ueblich - x), .1, 1)))
        for a in range(1, 11):
            erg[f"h{a}"].append(lauf(r, np.full(len(r), a / 10)))
    e = {n: np.array(x).mean(0) for n, x in erg.items()}
    h = np.array([e[f"h{a}"] for a in range(1, 11)])
    gleich = lambda n: float(np.interp(e[n][1], h[:, 1], h[:, 0]))   # Halten mit so viel Geld, dass der Einbruch gleich groß ist
    aus = {n: dict(ertrag=round(float(e[n][0]), 2), einbruch=round(float(e[n][1]), 2)) for n in ("ki", "regel", "h10", "h5")}
    aus["ki"]["halten_gleich"], aus["regel"]["halten_gleich"] = round(gleich("ki"), 2), round(gleich("regel"), 2)
    ki, hh = np.array(erg["ki"]), np.stack([np.array(erg[f"h{a}"]) for a in range(1, 11)])
    aus["besser"] = round(100 * float(np.mean([ki[j, 0] > np.interp(ki[j, 1], hh[:, j, 1], hh[:, j, 0]) for j in range(len(ki))])), 1)
    aus["zahl"] = len(ki)
    return aus


VERSATZ = [0.0]


def tagesschaetzungen(netz, d, kennung):
    """Was der Meister an jedem Tag seit Mitte 2023 geschätzt hätte, für „Auf Zeitspanne prüfen“ (KiPruefung.cs). Je Aktie Zeilen aus
    Tag, Lage (1 = so unruhig wie im Jahr davor üblich) und Schwankung im Jahr. Bricht bei „halt“ ab, der nächste Start holt es nach."""
    ziel = f"{STAND}/schaetzung"
    os.makedirs(ziel, exist_ok=True)
    for k in d.info:
        if soll_halten():
            return False
        i, v, _ = alle_schaetzen(netz, d, k, tag(2023, 7), KRYPTO)
        if not len(i):
            continue
        ueb = np.array([np.median(k["v20"][max(0, t - 250 * JE_TAG):t + 1:JE_TAG]) for t in i])
        np.stack([k["d"][i] // JE_TAG, np.exp(v[:, 1] - VERSATZ[0] - ueb), np.exp(v[:, 1]) * math.sqrt(JAHR) * 100], 1).astype(np.float64).tofile(f"{ziel}/{k['symbol']}.neu")
        os.replace(f"{ziel}/{k['symbol']}.neu", f"{ziel}/{k['symbol']}.f64")
    schreiben("schaetzung.json", kennung)
    return True


def prognosen(netz, d, namen):
    aus, neu = [], max(k["d"][-1] for k in d.info)
    for k in d.info:
        if neu - k["d"][-1] > 10 * JE_TAG:
            continue
        i, v, q = alle_schaetzen(netz, d, k)
        if not len(i):
            continue
        jahr = lambda x: round(100 * float(np.exp(x)) * math.sqrt(JAHR), 1)
        ueb = float(np.median(k["v20"][-250 * JE_TAG:]))
        aus.append(dict(s=k["symbol"], n=namen.get(k["symbol"], k["symbol"]), k=round(float(k["c"][-1]), 4), d=int(k["d"][-1]) // JE_TAG, w5=jahr(v[0, 0]), w20=jahr(v[0, 1]),
                        zuletzt=jahr(k["v20"][-1]), ueblich=jahr(ueb), lage=round(float(np.exp(v[0, 1] - VERSATZ[0] - ueb)), 3),
                        b5=[round(100 * (math.exp(x) - 1), 2) for x in q[0, 0]], b20=[round(100 * (math.exp(x) - 1), 2) for x in q[0, 1]], fremd=k["fremd"]))
    schreiben("prognosen.json", dict(ts=time.time(), liste=aus))


def kursstempel():
    try:
        return json.load(open(f"{KURSE}/kurse.json"))["ts"]
    except (OSError, ValueError, KeyError):
        return 0


def aufbau(nr):
    """Der erste ist der Sieger aus 75 gemessenen Verfahren (27.12.2026, zwei Runden, je zwei Zeiträume), danach wird um ihn herum gewürfelt.

    Ohne „kurz“ und „misch“ merkt sich ein Netz einzelne Börsentage statt Regeln: Nach 250 Schritten wurde es nur noch schlechter.
    kurz = so viele Stücke zu je stueck Tagen sieht es, misch = zwei Beispiele werden beim Lernen überblendet."""
    if KRYPTO:   # Sieger aus 14 Verfahren auf 549 Münzen (27.12.2026): eine einzige Lage genügt
        if nr == 1:
            return dict(breite=128, lagen=1, stueck=8, kurz=4, misch=1., ausfall=.2, tempo=1e-4, bremse=.1, los=1024, wurf=1)
        w = random.Random(nr * 7919)
        stueck, kurz = w.choice([(8, 4), (8, 4), (8, 2), (8, 8), (4, 4)])
        return dict(breite=w.choice([64, 128, 128, 192]), lagen=w.choice([1, 1, 2]), stueck=stueck, kurz=kurz, misch=w.choice([.5, 1., 1., 2.]), ausfall=w.choice([.15, .2, .35]),
                    tempo=w.choice([7e-5, 1e-4, 2e-4]), bremse=w.choice([.01, .05, .2]), los=w.choice([1024, 2048]), wurf=nr)
    if nr == 1:
        return dict(breite=192, lagen=2, stueck=8, kurz=2, misch=1., ausfall=.2, tempo=1e-4, bremse=.1, los=1024, wurf=1)
    w = random.Random(nr * 7919)
    stueck, kurz = w.choice([(8, 2), (8, 2), (8, 2), (8, 3), (4, 4)])
    return dict(breite=w.choice([64, 96, 128, 192]), lagen=w.choice([1, 2, 2, 3]), stueck=stueck, kurz=kurz, misch=w.choice([1., 1., 2., 4.]), ausfall=w.choice([.15, .2, .35]),
                tempo=w.choice([7e-5, 1e-4, 2e-4]), bremse=w.choice([.01, .05, .2]), los=w.choice([512, 1024, 2048]), wurf=nr)


class Lauf:
    def __init__(s, d):
        s.d = d
        s.st = dict(nr=0, schritte=0, sekunden=0.0, beispiele=0, meister=None, verlauf=[])
        s.netz = None
        s.eingaben = f"{d.F}:{d.H.shape[1]}:{','.join(EXTRA)}"
        for f in ("stand.pt", "stand.vorher.pt"):
            try:
                g = torch.load(f"{STAND}/{f}", map_location=G, weights_only=True)   # nur Zahlen, nie Programmcode (der Stand kann von einem gemieteten Rechner kommen)
                if g.get("eingaben", "") != s.eingaben:   # andere Eingaben: Die Gewichte passen nicht mehr. Aufheben, neu lernen.
                    os.replace(f"{STAND}/{f}", f"{STAND}/{f}.alt-{int(time.time())}")
                    print(f"{f} hatte andere Eingaben, aufgehoben. Es geht neu los.", flush=True)
                    continue
                s.st = g["st"]
                s.bauen(g["netz"], g["opt"], g["ruhig"])
                print(f"Weiter mit {f}: Herausforderer {s.st['nr']}, Schritt {s.st['lauf']['schritt']}", flush=True)
                break
            except FileNotFoundError:
                continue
            except Exception as e:   # beschädigt: die Fassung davor nehmen, die kaputte aber aufheben
                print(f"{f} unlesbar: {e}", flush=True)
                os.replace(f"{STAND}/{f}", f"{STAND}/{f}.kaputt")
        if s.netz is None:
            s.neu()

    def bauen(s, netz=None, opt=None, ruhig=None):
        a = s.st["lauf"]["aufbau"]
        torch.manual_seed(a["wurf"])
        s.netz = Netz(s.d.F, s.d.H.shape[1], a).to(G)
        s.ruhig = {k: v.detach().clone() for k, v in s.netz.state_dict().items()}   # geglätteter Mittelwert der Gewichte, der wird gemessen
        s.opt = torch.optim.AdamW(s.netz.parameters(), a["tempo"], weight_decay=a["bremse"], betas=(.9, .98))
        if netz:
            s.netz.load_state_dict(netz)
            s.opt.load_state_dict(opt)
            s.ruhig = ruhig

    def neu(s):
        s.st["nr"] += 1
        nr, m, a, vor = s.st["nr"], s.st["meister"], aufbau(s.st["nr"]), None
        gut = [x for x in m["mitglieder"] if x["aufbau"].get("misch")] if m else []   # Netze nach dem alten Verfahren werden beim Weiterlernen nur schlechter
        if gut and nr % 3 == 0:   # weiterlernen statt neu anfangen, mit jedem Mal kleineren Schritten
            vor = random.Random(nr).choice(gut)
            tiefe = vor.get("tiefe", 0) + 1
            a = {**vor["aufbau"], "wurf": nr, "tempo": vor["aufbau"]["tempo"] * .5, "ausfall": min(.4, vor["aufbau"]["ausfall"] + .05)}
        s.st["lauf"] = dict(aufbau=a, von=vor and vor["nr"], tiefe=vor and tiefe or 0, schritt=0, beste=None, gewichte=None, ohne=0, kurve=[], beginn=time.time())
        s.bauen()
        if vor:
            s.netz.load_state_dict(vor["gewichte"])
            s.ruhig = {k: v.clone() for k, v in vor["gewichte"].items()}

    def sichern(s):
        torch.save(dict(st=s.st, netz=s.netz.state_dict(), opt=s.opt.state_dict(), ruhig=s.ruhig, eingaben=s.eingaben), f"{STAND}/stand.pt.neu")
        with open(f"{STAND}/stand.pt.neu", "rb+") as f:
            os.fsync(f.fileno())
        if os.path.exists(f"{STAND}/stand.pt"):
            os.replace(f"{STAND}/stand.pt", f"{STAND}/stand.vorher.pt")
        os.replace(f"{STAND}/stand.pt.neu", f"{STAND}/stand.pt")

    def netz_aus(s, x):
        n = Netz(s.d.F, s.d.H.shape[1], x["aufbau"]).to(G)
        n.load_state_dict(x["gewichte"])
        return n

    def meisternetz(s):
        n = Mannschaft([s.netz_aus(x) for x in s.st["meister"]["mitglieder"]])
        with torch.no_grad():   # wie weit log-Schätzung und spätere Schwankung im Mittel auseinanderliegen, nur aus den Lernjahren
            i = s.d.lern_g[torch.randperm(len(s.d.lern_g), device=G)[:20000]]
            n.eval()
            v = torch.cat([vorhersage(n, s.d, b)[0][:, 1] for b in i.split(4096)])
            VERSATZ[0] = float((v - (s.d.H[i, 2] - 4.2)).mean())
        return n

    def meister_zeigen(s, messung=True):
        n, m = s.meisternetz(), s.st["meister"]
        if messung or "handel" not in m:   # dauert auf dem Prozessor lange und ändert sich von Tag zu Tag kaum
            m["test"], m["fremd"], m["handel"] = messen(n, s.d, "test"), messen(n, s.d, "fremd"), handeln(n, s.d)
        m["kurse"] = s.d.stempel
        namen = {}
        try:
            namen = json.load(open(f"{KURSE}/kurse.json")).get("namen", {})
        except (OSError, ValueError):
            pass
        prognosen(n, s.d, namen)
        m["tage"] = tagesschaetzungen(n, s.d, dict(nr=m["nr"], ts=time.time(), kurse=s.d.stempel, netze=len(m["mitglieder"])))

    def anzeigen(s, phase, tempo=0.0):
        l, m = s.st["lauf"], s.st["meister"]
        ohne = lambda x: {k: [ohne(y) for y in v] if k == "mitglieder" else v for k, v in x.items() if k != "gewichte"}
        schreiben("anzeige.json", dict(ts=time.time(), phase=phase, nr=s.st["nr"], schritte=s.st["schritte"], sekunden=round(s.st["sekunden"]), beispiele=s.st["beispiele"],
                                       tempo=round(tempo), geduld=GEDULD, lauf=ohne(l), gewichte=sum(p.numel() for p in s.netz.parameters()), meister=m and ohne(m),
                                       verlauf=s.st["verlauf"][-200:], aktien=len(s.d.info), fremde=sum(k["fremd"] for k in s.d.info), lernbeispiele=len(s.d.lern), extra=EXTRA, kurse=s.d.stempel))

    def abschluss(s):
        """Der Herausforderer lernt nichts mehr dazu: gegen den Meister."""
        l, m = s.st["lauf"], s.st["meister"]
        neu = dict(nr=s.st["nr"], aufbau=l["aufbau"], gewichte=l["gewichte"], tiefe=l.get("tiefe", 0))
        alt = m["mitglieder"] if m else []
        wege = [[neu]] + ([alt + [neu]] if alt and len(alt) < 8 else []) + ([[*alt[:j], *alt[j + 1:], neu] for j in range(len(alt))] if len(alt) > 1 else [])
        netze = {x["nr"]: s.netz_aus(x) for x in alt + [neu]}
        beste, wahl = max(((messen(Mannschaft([netze[x["nr"]] for x in w]), s.d, "pruef"), w) for w in wege), key=lambda z: z[0]["note"])
        sieg = m is None or beste["note"] > m["pruef"]["note"]
        z = dict(nr=s.st["nr"], ts=time.time(), aufbau=l["aufbau"], von=l.get("von"), schritte=l["schritt"], note=l["beste"]["note"], sieg=sieg, meister=beste["note"] if sieg else m["pruef"]["note"])
        if sieg:
            s.st["meister"] = dict(nr=(m["nr"] if m else 0) + 1, ts=time.time(), pruef=beste, mitglieder=wahl)
            s.meister_zeigen()
        s.st["verlauf"].append(z)
        print(f"Herausforderer {z['nr']}: Note {z['note']}, Meister {z['meister']}{f' neu mit {len(wahl)} Netzen' if sieg else ''}", flush=True)
        s.neu()
        s.sichern()

    def rechnen(s):
        if s.st["meister"] and (s.st["meister"].get("kurse") != s.d.stempel or not s.st["meister"].get("tage")):
            s.anzeigen("Der Meister schätzt neu")
            s.meister_zeigen()
        gesichert = gezeigt = uhr = time.time()
        n = 0
        while not soll_halten():
            l = s.st["lauf"]
            a = l["aufbau"]
            for g in s.opt.param_groups:   # anwärmen, dann langsam kleiner
                g["lr"] = a["tempo"] * min(1, (l["schritt"] + 1) / 500) * .5 ** (l["schritt"] / 12000)
            i = s.d.lern_g[torch.randint(len(s.d.lern_g), (a["los"],), device=G)]
            w = verlust(s.netz, s.d, i, a.get("misch", 0.))
            s.opt.zero_grad(set_to_none=True)
            w.backward()
            norm = nn.utils.clip_grad_norm_(s.netz.parameters(), 1.0)
            if l["schritt"] % 20 == 0 and not math.isfinite(float(norm)):
                raise RuntimeError("Das Lernen ist entgleist (Wert nicht endlich)")
            s.opt.step()
            with torch.no_grad():
                torch._foreach_lerp_(list(s.ruhig.values()), list(s.netz.state_dict().values()), 1 - min(.998, (l["schritt"] + 1) / (l["schritt"] + 10)))
            l["schritt"] += 1; s.st["schritte"] += 1; s.st["beispiele"] += a["los"]; n += a["los"]
            t = time.time()
            if l["schritt"] % MESSEN == 0:
                eigen = {k: v.clone() for k, v in s.netz.state_dict().items()}
                s.netz.load_state_dict(s.ruhig)
                p = messen(s.netz, s.d, "pruef")
                s.netz.load_state_dict(eigen)
                l["kurve"].append([l["schritt"], p["note"]])
                if l["beste"] is None or p["note"] > l["beste"]["note"]:
                    l.update(beste=p, ohne=0, gewichte={k: v.clone() for k, v in s.ruhig.items()})
                else:
                    l["ohne"] += 1
                if l["ohne"] >= GEDULD:
                    s.abschluss()
                    if kursstempel() != s.d.stempel:
                        return "kurse"
            if t - gezeigt > 3 or n == a["los"]:
                float(w.detach())   # auf die Karte warten, sonst stimmt das Tempo nicht
                t = time.time()
                s.st["sekunden"] += t - gezeigt
                s.anzeigen("Lernt", n / max(.1, t - uhr))
                gezeigt = t
                if t - uhr > 30:
                    uhr, n = t, 0
            if t - gesichert > 60:
                s.sichern()
                gesichert = time.time()
        s.anzeigen("Wird gesichert")
        s.sichern()
        s.anzeigen("Pause")
        return "halt"


MESSEN, GEDULD = 100, int(os.environ.get("KI_GEDULD", "12"))

if __name__ == "__main__":
    signal.signal(signal.SIGTERM, anhalten)
    torch.set_num_threads(4)
    while True:
        t = time.time()
        d = Daten()
        print(f"{len(d.info)} Aktien, {len(d.lern)} Lernbeispiele, vorbereitet in {time.time() - t:.0f} s auf {G}", flush=True)
        if not len(d.lern):
            sys.exit("Keine brauchbaren Kurse")
        if "--nur-schaetzen" in sys.argv:   # krypto_taeglich.sh: Der fertige Meister schätzt mit frischen Kursen neu, gelernt wird nichts
            l = Lauf(d)
            if not l.st["meister"]:
                sys.exit("Kein Meister da")
            l.meister_zeigen(messung=False)
            l.anzeigen("Pause")
            l.sichern()
            print(f"Meister {l.st['meister']['nr']} hat neu geschätzt, {time.time() - t:.0f} s", flush=True)
            sys.exit(0 if l.st["meister"]["tage"] else 1)
        if Lauf(d).rechnen() == "halt":
            break
        del d
        torch.cuda.empty_cache()
    print("Gesichert und angehalten", flush=True)
