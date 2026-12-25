import math, random, statistics
random.seed(11)
def marge(b, n):
    f = math.sqrt(2*math.log(max(math.e, n)))
    return max(0.5, abs(b)*0.02*f/math.sqrt(2*math.log(30)))
def waehle(k):
    def streng(x): return min(x[1], sorted(x[2])[1])
    b = max(streng(x) for x in k); sch = b - marge(b, len(k))
    return min([x for x in k if streng(x) >= sch], key=lambda x: (x[3], -streng(x)))

def durchgang(n_kand, laenge):
    """laenge = 1 ist der heutige Lernteil. Rauschen faellt mit Wurzel(Laenge)."""
    r = 12.0 / math.sqrt(laenge)
    k = []
    for i in range(n_kand):
        wahr = random.gauss(0, 3.0)
        k.append((wahr, wahr + random.gauss(0, r),
                  [wahr + random.gauss(0, r*math.sqrt(3)) for _ in range(3)], i/n_kand*2))
    return waehle(k)[0]

print("="*76)
print("BENCHMARK 4 - Wohin die Rechenzeit gehen soll")
print("="*76)
print("\nDie Frage war: mehr Rechenschritte muessten doch helfen. Sie helfen -")
print("aber nur in EINE der beiden Richtungen. Beide Zeilen kosten gleich viel.\n")
print(f"{'Rechenaufwand':>14}  {'A: mehr Kandidaten':<30}{'B: laengerer Lernteil':<28}")
basis_k, basis_l = 400, 1.0
for mult in (1, 2, 4, 8, 16):
    a = [durchgang(basis_k*mult, basis_l) for _ in range(800)]
    b = [durchgang(basis_k, basis_l*mult) for _ in range(800)]
    na = sum(1 for x in a if x < 0)/8; nb = sum(1 for x in b if x < 0)/8
    print(f"{mult:>13}x  {statistics.mean(a):>6.2f} Pruefteil, {na:>3.0f}% neg   "
          f"{statistics.mean(b):>6.2f} Pruefteil, {nb:>3.0f}% neg")
print("\nA (mehr Einstellungen durchprobieren) bringt fast nichts und macht es")
print("teils schlechter. B (mehr Kurse je Einstellung) bringt es wirklich.")
print("\nUebersetzt: Ein laengerer Zeitraum oder ein feinerer Takt - also MEHR")
print("TAKTE im Lernteil - ist die Stellschraube. Noch eine Suchrichtung ist es nicht.")
