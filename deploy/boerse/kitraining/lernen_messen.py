"""Welches Lernverfahren hält länger durch? Je Verfahren drei Netze (Aufruf: lernen_messen.py NAME oder „tempo=2e-5,markt=0“;
mehrere mit lernen_runde.py). Ausgewählt wird nur nach den Auswahljahren.

„frueher“ sind nie gesehene Aktien in den Lernjahren: Wird die KI dort besser, in den Auswahljahren aber schlechter, dann lernt sie keine
Aktien auswendig, sondern Eigenheiten der Zeit bis 2021."""
import json, os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
name, sys.argv = sys.argv[1], ["x"]
import numpy as np, torch
import trainieren as t

if os.environ.get("KI_ZEIT") == "alt":   # zweiter, früherer Zeitraum: Was nur in 2022/23 passt, fällt hier auf
    if t.KRYPTO:   # Kurse gibt es erst seit 2017
        t.LERN_BIS, t.PRUEF_AB, t.PRUEF_BIS, t.TEST_AB = t.tag(2020, 11, 25), t.tag(2021), t.tag(2021, 11, 25), t.tag(2022)
    else:
        t.LERN_BIS, t.PRUEF_AB, t.PRUEF_BIS, t.TEST_AB = t.tag(2017, 11, 25), t.tag(2018), t.tag(2019, 11, 25), t.tag(2020)
torch.set_num_threads(3)
torch.set_float32_matmul_precision("high")

G = t.G
A = dict(wurf=0, breite=128, lagen=3, stueck=8, ausfall=.2, tempo=1e-4, bremse=.1, los=1024, schritte=2000, warm=500, spalten=0., rauschen=0., klein=0., jung=0., markt=1, marktrauschen=0., tagfest=0., kurz=0, misch=0., tageanteil=0., netze=3, geduld=700)
V = dict(heute={}, langsam=dict(tempo=2e-5, schritte=4000), schleich=dict(tempo=5e-6, schritte=6000), winzig=dict(breite=32, lagen=1), ausfall=dict(ausfall=.5),
         bremse=dict(bremse=2.), spalten=dict(spalten=.3), rauschen=dict(rauschen=.5), klein=dict(klein=3.), jung=dict(jung=5.), grosslos=dict(los=8192, schritte=1000),
         # Runde 2: Das Netz soll den Kalendertag nicht wiedererkennen
         ohnemarkt=dict(markt=0), marktrausch=dict(marktrauschen=1.5), tagfest=dict(tagfest=3.), tagohne=dict(tagfest=3., markt=0), tagganz=dict(tagfest=30., markt=0),
         kurz=dict(kurz=5, markt=0), taglang=dict(tagfest=3., markt=0, tempo=3e-5, schritte=5000), tagspalten=dict(tagfest=3., markt=0, spalten=.2),
         tagwinzig=dict(tagfest=3., markt=0, breite=48, lagen=2), tagkurz=dict(tagfest=3., markt=0, kurz=5), tagstark=dict(tagfest=3., markt=0, ausfall=.4, bremse=1., spalten=.2), tagmarkt=dict(tagfest=30.),
         misch=dict(tempo=2e-5, schritte=4000, spalten=.3, ausfall=.4, klein=1.))
a = {**A, **(V[name] if name in V else {k: type(A[k])(float(v)) for k, v in (x.split("=") for x in name.split(","))})}
d = t.Daten()
tage = torch.from_numpy(np.asarray(d.tage)).to(G)
nie = torch.from_numpy(np.concatenate([np.full(i["n"], i["fremd"]) for i in d.info])).to(G)
pos = torch.from_numpy(np.concatenate([np.arange(i["n"]) for i in d.info])).to(G)
# Spalten mit der Lage des ganzen Marktes: Sie sind für alle Aktien eines Tages gleich und verraten ihn. Die einfache Rechnung behält sie.
vix = 5 if "vix" in t.EXTRA else 0
MX, MH = list(range(18, 24 + vix)), list(range(17, 19 + vix))
assert d.X.shape[1] == 24 + vix + 3 * ("volumen" in t.EXTRA) + 6 * ("termine" in t.EXTRA) + 5 * ("btc" in t.EXTRA) + 4 * ("uhr" in t.EXTRA)
if not a["markt"]:
    d.X[:, MX] = 0
    netz_h = d.H.clone(); netz_h[:, MH] = 0
    d.H = netz_h        # basis ist schon ausgerechnet
if a["kurz"]:          # nur die letzten Stücke des Fensters
    alt = t.Netz.forward
    def forward(s, x, h):
        x = x.clone(); x[:, :-a["kurz"] * a["stueck"]] = 0
        return alt(s, x, h)
    t.Netz.forward = forward
ordnung = d.lern_g[tage[d.lern_g].argsort(stable=True)]
sortiert = tage[ordnung].contiguous()
f = torch.nonzero(nie & (tage <= t.LERN_BIS) & (pos >= t.VORLAUF + t.FENSTER) & ~torch.isnan(d.Y).any(1)).ravel()
torch.manual_seed(0)
d.teile["frueher"] = f[torch.randperm(len(f), device=G)[:60000]].sort().values
gew = torch.exp((tage[d.lern_g] - t.LERN_BIS).double() / 365 / t.JE_TAG / a["jung"]) if a["jung"] else None
summe = gew.cumsum(0) if gew is not None else None
def paar(q, z):
    u = z[:, :, None] - q
    return torch.maximum(t.QT * u, (t.QT - 1) * u).mean(2)


netze, spitze, beginn = [], [], time.time()
alle_tage = torch.unique(tage[d.lern_g])
for wurf in range(a["netze"]):
    torch.manual_seed(a["wurf"] + wurf)   # „wurf=100“: dieselben Verfahren mit frischen Netzen nachmessen
    if a["tageanteil"]:   # jedes Netz sieht nur einen Teil der Tage (in Blöcken von 60), zusammen gleichen sie sich aus
        an = torch.rand(t.TAFEL // 60 + 1, device=G) < a["tageanteil"]
        meine = d.lern_g[an[tage[d.lern_g] // 60]]
    else:
        meine = d.lern_g
    n = t.Netz(d.F, d.H.shape[1], a).to(G)
    o = torch.optim.AdamW(n.parameters(), a["tempo"], weight_decay=a["bremse"], betas=(.9, .98))
    r, best, kurve = {k: v.clone() for k, v in n.state_dict().items()}, (-9, None, 0), []
    for s in range(1, a["schritte"] + 1):
        for g in o.param_groups:
            g["lr"] = a["tempo"] * min(1, s / a["warm"])
        w = torch.searchsorted(summe, torch.rand(a["los"], device=G, dtype=torch.double) * summe[-1]).clamp(max=len(d.lern_g) - 1) if gew is not None else torch.randint(len(meine), (a["los"],), device=G)
        i = d.lern_g[w] if gew is not None else meine[w]
        if a["tagfest"]:   # 32 Tage mit je 32 Aktien
            wann = tage[i[:a["los"] // 32]]
            von, bis = torch.searchsorted(sortiert, wann), torch.searchsorted(sortiert, wann, right=True)
            i = ordnung[(von[:, None] + (torch.rand(len(wann), 32, device=G) * (bis - von)[:, None]).long()).ravel()]
        x, h = d.X[i[:, None] + t.RUECK], d.H[i]
        if a["spalten"]:   # ganze Eingaben weglassen, damit sich das Netz auf keine einzelne verlässt
            x = x * (torch.rand(len(x), 1, x.shape[2], device=G) > a["spalten"]) / (1 - a["spalten"])
            h = h * (torch.rand(len(h), h.shape[1], device=G) > a["spalten"]) / (1 - a["spalten"])
        if a["rauschen"]:
            x = x + torch.randn_like(x) * a["rauschen"]
        if a["marktrauschen"]:
            x = x.clone(); x[:, :, MX] += torch.randn(len(x), 1, len(MX), device=G) * a["marktrauschen"]
            h = h.clone(); h[:, MH] += torch.randn(len(h), len(MH), device=G) * a["marktrauschen"]
        b, y1, y2 = d.basis[i], d.Y[i, :2], d.ziel[i].clamp(-12, 12)
        if a["misch"]:     # je zwei Beispiele überblenden: Einen Tag, den es nie gab, kann es nicht wiedererkennen
            la = torch.distributions.Beta(a["misch"], a["misch"]).sample((len(x), 1)).to(G)
            p2 = torch.randperm(len(x), device=G)
            x, h, b, y1 = la[:, :, None] * x + (1 - la[:, :, None]) * x[p2], la * h + (1 - la) * h[p2], la * b + (1 - la) * b[p2], la * y1 + (1 - la) * y1[p2]
        with torch.autocast("cuda", torch.bfloat16):
            dv, dq = n(x, h)
        dv, dq = dv.float(), dq.float()
        v, q = b + dv, (d.q0 + dq) * dv.exp()[:, :, None]
        band = t.pinball(q, y2).sum() if not a["misch"] else (la * paar(q, y2) + (1 - la) * paar(q, y2[p2])).mean(0).sum()
        l = (((v - y1) ** 2).mean(0) / d.streu).sum() + 4 * band
        if a["tagfest"]:   # Was alle Aktien eines Tages gemeinsam traf, ist kein Wissen: nur Unterschiede zwischen den Aktien zählen
            tg = lambda z: z.reshape(-1, 32, 2)
            fehl, mit = tg(v - d.Y[i, :2]), tg(dv).mean(1)
            l = ((fehl - fehl.mean(1, keepdim=True)) ** 2).mean((0, 1)).div(d.streu).sum() + a["tagfest"] * (mit ** 2).mean(0).div(d.streu).sum() \
                + 4 * t.pinball((d.q0 + dq) * dv.detach().exp()[:, :, None], d.ziel[i].clamp(-12, 12)).sum()
        if a["klein"]:     # große Abweichungen von der einfachen Rechnung kosten extra
            l = l + a["klein"] * ((dv ** 2).mean(0) / d.streu).sum()
        o.zero_grad(set_to_none=True); l.backward()
        torch.nn.utils.clip_grad_norm_(n.parameters(), 1.); o.step()
        with torch.no_grad():
            torch._foreach_lerp_(list(r.values()), list(n.state_dict().values()), 1 - min(.998, s / (s + 9)))
        if s % 100 == 0:
            e = {k: v.clone() for k, v in n.state_dict().items()}
            n.load_state_dict(r)
            p, u = t.messen(n, d, "pruef")["note"], t.messen(n, d, "frueher")["note"] if s % 500 == 0 or s == 100 else float("nan")
            kurve.append((s, round(p, 2), round(u, 2)))
            if p > best[0]:
                best = (p, {k: v.clone() for k, v in r.items()}, s)
            n.load_state_dict(e)
            if s - best[2] >= a["geduld"]:
                break
    n.load_state_dict(best[1]); netze.append(n); spitze.append(best[2])
    if wurf == 0:
        print("KURVE", name, kurve[:3] + kurve[3::max(1, len(kurve) // 8)], flush=True)
M = t.Mannschaft(netze).eval()
e = {k: t.messen(M, d, k) for k in ("pruef", "test", "fremd", "frueher")}
print("ERGEBNIS " + json.dumps(dict(name=name, zeit=os.environ.get("KI_ZEIT", "neu"), spitze=spitze, sekunden=round(time.time() - beginn),
      **{k: e[k]["note"] for k in e}, har_fremd=e["fremd"]["har"], har_pruef=e["pruef"]["har"])), flush=True)
