"""Das lernende Team im Reiter „KI-Team“: Jede Nacht lernt ein neues Netz auf dem Prozessor mit allen Kursen seit 1990 bis heute und ersetzt das älteste (Start: team_taeglich.sh lernen).

Gelernt wird wie bei der festen Mannschaft (handeln_gross.lernen), nur mit mitwandernden Grenzen: lernen bis vor zwei Jahren, aufhören nach dem Ergebnis der letzten zwei Jahre.
Ein Netz, das in diesen zwei Jahren nie vor dem Halten lag, kommt nicht hinein. Das ist nur eine Einlasskontrolle und kein Beweis: Ob das Lernen hilft,
zeigt der Vergleich mit der festen Mannschaft an neuen Tagen. team/lernen.json führt Buch, jedes Netz bleibt in team/gelernt liegen.
"""
import json, os, shutil, signal, sys, time
from concurrent.futures import ThreadPoolExecutor
import numpy as np

STAND = os.environ.get("KI_STAND", "/stand")
O, TEAM = f"{STAND}/team", ("stark-64-klein", "stark-128-klein")


def kurse(nach):
    """Alte Jahre aus kurse-lang, ab 2005 die täglich frischen. Nach einem Aktiensplit passen die alten Kurse nicht mehr, deshalb am ersten gemeinsamen Tag angleichen."""
    os.makedirs(nach)

    def eine(f):
        neu = np.fromfile(f"{STAND}/kurse/{f}").reshape(-1, 6)
        if os.path.exists(f"{STAND}/kurse-lang/{f}") and len(neu):
            alt = np.fromfile(f"{STAND}/kurse-lang/{f}").reshape(-1, 6)
            gleich = np.nonzero(alt[:, 0] == neu[0, 0])[0]
            if len(gleich) and alt[gleich[0], 4] > 0:
                x = alt[:gleich[0]].copy()
                if f[0] != "^" and "=" not in f:
                    x[:, 1:5] *= neu[0, 4] / alt[gleich[0], 4]
                neu = np.concatenate([x, neu])
        neu.tofile(f"{nach}/{f}")
    with ThreadPoolExecutor(8) as p:
        list(p.map(eine, [f for f in os.listdir(f"{STAND}/kurse") if f.endswith(".v6")]))


def main():
    uhr = time.time()
    if not os.path.isdir(f"{O}/netze-lernend"):
        shutil.copytree(f"{O}/netze", f"{O}/netze-lernend.neu"); os.rename(f"{O}/netze-lernend.neu", f"{O}/netze-lernend")
    os.makedirs(f"{O}/gelernt", exist_ok=True)
    buch = json.load(open(f"{O}/lernen.json")) if os.path.exists(f"{O}/lernen.json") else []
    nr = len(buch) + 1
    genommen = sum(b["genommen"] for b in buch)          # nur ein angenommenes Netz rückt den Platz weiter
    name, platz = TEAM[genommen % 2], genommen // 2 % 12 + 1
    kurse("/tmp/kurse-lang"); os.environ["KI_KURSE"] = "/tmp/kurse"
    import torch, reihe
    m, _, t, g = reihe.welt("gross12-lang-geduld")
    signal.signal(signal.SIGTERM, t.anhalten)
    letzter = int(m.d.tage.max())
    print(f"Netz {nr}, {name} auf Platz {platz}, Kurse bis Tag {letzter}, geladen in {time.time() - uhr:.0f} s", flush=True)
    e = g.lernen(m, name, 2027, 100 + nr, (letzter - 767, letzter - 730, letzter + 1))
    if e is None:
        print("Angehalten"); return
    gewichte, (schritt, note) = e
    if gewichte is not None:
        datei = f"{O}/gelernt/{nr:04d}-{name}.pt"
        torch.save(dict(gewichte=gewichte, note=[schritt, note]), datei)
        ziel = f"{O}/netze-lernend/{name}-2027-{platz}.pt"
        shutil.copy(datei, ziel + ".neu"); os.replace(ziel + ".neu", ziel)
    buch.append(dict(nr=nr, ts=time.time(), name=name, platz=platz, kurse=letzter, schritt=schritt, note=note, genommen=gewichte is not None, sekunden=round(time.time() - uhr)))
    t.schreiben("team/lernen.json", buch)
    print(f"Schritt {schritt}, Note {note}, {'genommen' if gewichte is not None else 'verworfen'}, {time.time() - uhr:.0f} s")


if __name__ == "__main__":
    main()
