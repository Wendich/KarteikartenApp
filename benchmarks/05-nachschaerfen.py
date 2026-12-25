"""Wohin die Zeit eines 20-Sekunden-Budgets gehoert: in ein enges Fenster um den
Sieger oder in ein dichteres Gitter ueber den ganzen Bereich?

Ergebnis: in das dichtere Gitter. Das enge Fenster bleibt stehen, ganz gleich wie
viele Runden es bekommt - es glaubt seinem ersten Treffer. War der nur Rauschen,
sucht es den Rest der Zeit an der falschen Stelle weiter.
"""
import math, random, statistics
random.seed(11)
print("="*78)
print("Wohin gehoert die Rechenzeit: enges Fenster oder dichteres Gitter?")
print("="*78)

def lauf(art, runden):
    def wahr(x): return 4 * math.exp(-((x-0.62)/0.22)**2)
    def gemessen(x): return wahr(x) + random.gauss(0, 2.2)
    gem = {i/19: 0 for i in range(20)}
    for x in gem: gem[x] = gemessen(x)
    best = max(gem, key=gem.get)
    if art == "eng":
        enge = 0.3
        for _ in range(runden):
            enge /= 2
            for d in (-enge, -enge/2, enge/2, enge):
                x = min(1, max(0, best + d)); gem[x] = gemessen(x)
            best = max(gem, key=gem.get)
    elif art == "dicht":
        for r in range(1, runden+1):
            for i in range(1 << r):
                x = (i + 0.5) / (1 << r); gem[x] = gemessen(x)
            best = max(gem, key=gem.get)
    return wahr(best), len(gem)

print(f"\n{'Verfahren':<40}{'Laeufe':>8}{'erreicht':>10}{'daneben':>10}")
for art, runden, name in [
    ("roh",   0, "nur Grobraster, keine Zusatzzeit"),
    ("eng",   3, "enges Fenster um den Sieger, 3 Runden"),
    ("eng",   6, "enges Fenster um den Sieger, 6 Runden"),
    ("eng",   9, "enges Fenster um den Sieger, 9 Runden"),
    ("dicht", 3, "dichteres Gitter, 3 Runden"),
    ("dicht", 5, "dichteres Gitter, 5 Runden"),
    ("dicht", 7, "dichteres Gitter, 7 Runden"),
]:
    r = [lauf(art, runden) for _ in range(4000)]
    w = [x[0] for x in r]
    neg = sum(1 for v in w if v < 1.0)/len(w)*100
    print(f"{name:<40}{statistics.mean(x[1] for x in r):>8.0f}{statistics.mean(w):>10.2f}{neg:>9.0f}%")
print("""
Das Optimum ist 4,00. "daneben" heisst: der Treffer lag unter einem Viertel davon.

Das enge Fenster steht bei rund 3,2 und ruehrt sich nicht mehr, egal wie viele
Runden es bekommt. Das dichtere Gitter verbessert sich weiter, bis die Aufloesung
feiner ist als das Rauschen. Deshalb verdichtet das Training ueber den ganzen
Bereich, statt sich um den Sieger zusammenzuziehen.

Kein Widerspruch zu 02 und 03: Dort waren die Kandidaten unabhaengige Strategien,
und mehr Wuerfe heissen dort nur mehr Gelegenheiten, Rauschen fuer Koennen zu
halten. Hier sind es Stuetzstellen auf einer stetigen Kurve - zwischen zwei guten
Werten liegt wieder ein guter.""")
