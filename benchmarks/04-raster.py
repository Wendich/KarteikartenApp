import math, random, statistics
random.seed(5)
print("="*78)
print("PROBEBENCHMARK - Welche Suchgitter sind zu grob?")
print("="*78)
print("""
Gemessen wird der RASTERVERLUST: Eine Stellschraube hat irgendwo in ihrem Bereich
ein Optimum. Trifft das Gitter daneben, geht ein Teil des Gewinns verloren. Wie
viel, haengt davon ab, wie viele Stuetzstellen das Gitter hat und wie spitz das
Optimum ist. Gerechnet mit einem glatten Optimum ueber den Bereich, 20000 Zuege
je Zeile, Verlust in Prozent des erreichbaren Gewinns.
""")
def verlust(k, breite_rel):
    """k Stuetzstellen, gleichmaessig; breite_rel = Breite des Optimums relativ zum Bereich."""
    v = []
    for _ in range(20000):
        opt = random.random()                      # wo das Optimum liegt, 0..1
        gitter = [i/(k-1) for i in range(k)] if k > 1 else [0.5]
        d = min(abs(g-opt) for g in gitter)
        v.append(1 - math.exp(-(d/breite_rel)**2))  # Gauss-foermiger Abfall
    return statistics.mean(v)*100

gitter = [
    ("Einsatzhoehe",      5, "0,5 bis 2,0"),
    ("Rasterweite",       3, "0,6 bis 1,6"),
    ("Stufenzahl",        4, "2 bis 6"),
    ("Bremsweite",        7, "Boden bis 90 %"),
    ("Stufenprofil",      6, "sechs feste"),
    ("Gewinnmitnahme",    3, "3 Weiten"),
    ("Kauffreude (fein)", 3, "0 bis 60"),
    ("Haltedauer",        4, "0 bis 14 Tage"),
    ("Sturmwarnung",      5, "aus bis 3x"),
]
print(f"{'Stellschraube':<20}{'jetzt':>6}{'Verlust':>9}{'bei 2x':>8}{'Verlust':>9}  Urteil")
for name, k, bereich in gitter:
    v1, v2 = verlust(k, 0.25), verlust(max(2, k*2-1), 0.25)
    urteil = "ZU GROB" if v1 > 12 else ("grenzwertig" if v1 > 7 else "reicht")
    print(f"{name:<20}{k:>6}{v1:>8.1f}%{max(2,k*2-1):>8}{v2:>8.1f}%  {urteil}")
print("""
Lesart: Unter rund 7 Prozent Rasterverlust liegt man naeher am Optimum, als die
Messung ueberhaupt aufloesen kann - dort bringt ein feineres Gitter nichts.
Ueber 12 Prozent verschenkt das Gitter mehr, als die Feinsuche hinterher
wieder hereinholt.""")
