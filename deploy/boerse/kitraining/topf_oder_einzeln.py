"""Eine KI für alle Münzen oder je Münze eine eigene? (KI_ART=krypto, Aufruf: topf_oder_einzeln.py "kurz=4,breite=128,…" [MÜNZEN])

Vier Wege, dieselben Münzen, gemessen an Kursen ab 2024, die nie jemand gesehen hat:
  formel       die einfache Rechnung, aus allen Münzen bestimmt (Vergleichswert)
  einzeln      Formel und Netz nur aus den Kursen dieser einen Münze
  topf         ein Netz aus allen Münzen
  feinschliff  das Netz aus dem Topf, danach in kleinen Schritten nur an dieser Münze weitergelernt
Jeder Weg darf 2022/23 benutzen, um rechtzeitig aufzuhören. Fehler je Monat, damit gemeinsame Tage nicht als viele Beweise zählen."""
import json, os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
wahl = {k: float(v) for k, v in (x.split("=") for x in sys.argv[1].split(","))}
muenzen = sys.argv[2].split(",") if len(sys.argv) > 2 else "BTC ETH BNB XRP ADA TRX LTC LINK ETC XLM VET DASH ZEC ATOM ALGO DOGE HBAR IOTA NEO QTUM".split()
sys.argv = ["x"]
import numpy as np, torch
import trainieren as t

G = t.G
torch.set_num_threads(4); torch.set_float32_matmul_precision("high")
A = {**dict(breite=128, lagen=2, stueck=8, kurz=2, misch=1., ausfall=.2, tempo=1e-4, bremse=.1, los=1024), **wahl}
A = {k: v if k in ("misch", "ausfall", "tempo", "bremse") else int(v) for k, v in A.items()}
d, beginn = t.Daten(), time.time()
tage = torch.from_numpy(np.asarray(d.tage)).to(G)


def lernen(netz, lern, pruef, schritte, geduld, tempo):
    """Lernt, bis es an „pruef“ geduld Schritte lang nicht besser wird. Gemessen wird der geglättete Stand."""
    o = torch.optim.AdamW(netz.parameters(), tempo, weight_decay=A["bremse"], betas=(.9, .98))
    r = {k: v.clone() for k, v in netz.state_dict().items()}
    def note():
        e = {k: v.clone() for k, v in netz.state_dict().items()}
        netz.load_state_dict(r); netz.eval()
        x = float(sum(t.verlust(netz, d, b) * len(b) for b in pruef.split(4096)) / len(pruef))
        netz.load_state_dict(e); netz.train()
        return x
    with torch.no_grad():
        best = (note(), {k: v.clone() for k, v in r.items()}, 0)
    for s in range(1, schritte + 1):
        for g in o.param_groups:
            g["lr"] = tempo * min(1, s / 300)
        l = t.verlust(netz, d, lern[torch.randint(len(lern), (A["los"],), device=G)], A["misch"])
        o.zero_grad(set_to_none=True); l.backward()
        torch.nn.utils.clip_grad_norm_(netz.parameters(), 1.); o.step()
        with torch.no_grad():
            torch._foreach_lerp_(list(r.values()), list(netz.state_dict().values()), 1 - min(.998, s / (s + 9)))
            if s % 50 == 0:
                x = note()
                if x < best[0]:
                    best = (x, {k: v.clone() for k, v in r.items()}, s)
                if s - best[2] >= geduld:
                    break
    netz.load_state_dict(best[1]); netz.eval()
    return best[2]


@torch.no_grad()
def fehler(netze, i):
    v = torch.stack([torch.cat([t.vorhersage(n, d, b)[0] for b in i.split(4096)]) for n in netze]).mean(0) if netze else d.basis[i]
    return ((v - d.Y[i, :2]) ** 2 / d.streu).mean(1).cpu().numpy()


neu = lambda w: (torch.manual_seed(w), t.Netz(d.F, d.H.shape[1], A).to(G))[1]
topf = []
for w in range(3):
    n = neu(w); s = lernen(n, d.lern_g, d.teile["pruef"], 5000, 1000, A["tempo"]); topf.append(n)
    print(f"Topf {w}: {s} Schritte, {time.time() - beginn:.0f} s", flush=True)
allg = (d.basis, d.ziel, d.q0)
gut, E = ~torch.isnan(d.Y).any(1), {}
for k in d.info:
    if k["symbol"] not in muenzen:
        continue
    alle = torch.arange(k["ab"] + t.VORLAUF + t.FENSTER, k["ab"] + k["n"], device=G)
    alle = alle[gut[alle]]
    L, P, T = alle[tage[alle] <= t.LERN_BIS], alle[(tage[alle] >= t.PRUEF_AB) & (tage[alle] <= t.PRUEF_BIS)], alle[tage[alle] >= t.TEST_AB]
    if min(len(L), len(P), len(T)) < 1500:
        print(k["symbol"], "zu kurz", len(L), len(P), len(T)); continue
    z = dict(formel=fehler([], T), topf=fehler(topf, T))
    fein = []
    for n in topf:
        f = neu(0); f.load_state_dict(n.state_dict()); f.train(); lernen(f, L, P, 1000, 300, A["tempo"] * .2); fein.append(f)
    z["feinschliff"] = fehler(fein, T)
    # nur diese Münze: auch die Formel kennt keine andere
    h, y = d.H[L].double(), d.Y[L, :2].double()
    d.basis = d.H @ torch.linalg.solve(h.T @ h + 1. * torch.eye(h.shape[1], device=G, dtype=torch.double), h.T @ y).float()
    d.ziel = d.Y[:, 2:] / (d.basis.exp() * d.wurzel)
    d.q0 = torch.quantile(d.ziel[L], t.QT, dim=0).T
    eigen = []
    for w in range(3):
        n = neu(w); lernen(n, L, P, 1500, 400, A["tempo"]); eigen.append(n)
    z["einzeln"] = fehler(eigen, T)
    d.basis, d.ziel, d.q0 = allg
    m = (np.asarray(d.tage)[T.cpu().numpy()] // t.JE_TAG).astype("datetime64[D]").astype("datetime64[M]").astype(int)
    E[k["symbol"]] = ({a: 100 * (1 - x.mean() / z["formel"].mean()) for a, x in z.items()}, {a: {q: x[m == q].mean() for q in np.unique(m)} for a, x in z.items()})
    print(k["symbol"], len(L), "Lernkerzen", {a: round(x, 2) for a, x in E[k["symbol"]][0].items() if a != "formel"}, f"{time.time() - beginn:.0f} s", flush=True)
print("\nWeniger Fehler als die Formel, in Prozent, Schnitt über", len(E), "Münzen (± aus Monaten)")
for a in ("einzeln", "topf", "feinschliff"):
    mon = sorted({q for _, z in E.values() for q in z["formel"]})
    q = [100 * (1 - np.mean([z[a][x] for _, z in E.values() if x in z[a]]) / np.mean([z["formel"][x] for _, z in E.values() if x in z["formel"]])) for x in mon]
    print(f"  {a:12} {np.mean([x[a] for x, _ in E.values()]):+.2f}   je Monat {np.mean(q):+.2f} ± {2 * np.std(q) / len(q) ** .5:.2f}   besser als Topf bei {sum(x[a] > x['topf'] for x, _ in E.values())}")
