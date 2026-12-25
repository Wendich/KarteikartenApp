import math, random, statistics
random.seed(42)

# Nachbau der Auswahl, wie sie im Spiel steht.
def marge(bester, n):
    f = math.sqrt(2*math.log(max(math.e, n)))
    return max(0.5, abs(bester) * 0.02 * f / math.sqrt(2*math.log(30)))

def mittlerer(d): return sorted(d)[1]

def lauf(n_kand, koennen_sd, rausch_sd, zahm_vorteil=0.0):
    """Jede Einstellung hat ein wahres Koennen und wird verrauscht gemessen.
       Das wahre Koennen ist, was der Pruefteil zeigen wuerde."""
    kand = []
    for i in range(n_kand):
        wahr = random.gauss(0, koennen_sd)
        # Abweichung von der Vorgabe: Kandidat 0 ist der zahmste.
        abw = i / n_kand * 2
        # Der ganze Lernteil: wahr + Rauschen
        ganz = wahr + random.gauss(0, rausch_sd)
        # Drei Drittel: je ein Drittel so lang, also Wurzel(3)-mal mehr Rauschen
        dr = [wahr + random.gauss(0, rausch_sd*math.sqrt(3)) for _ in range(3)]
        kand.append((wahr, ganz, dr, abw))
    return kand

def waehle_naiv(k):           return max(k, key=lambda x: x[1])
def waehle_halb(k):
    # alt: min(ganz, zweite Haelfte) ~ min(ganz, ein Abschnitt), feste Marge 2%
    def streng(x): return min(x[1], x[2][2])
    bester = max(streng(x) for x in k)
    schwelle = bester - max(0.5, abs(bester)*0.02)
    nah = [x for x in k if streng(x) >= schwelle]
    return min(nah, key=lambda x: (x[3], -streng(x)))
def waehle_neu(k):
    # neu: min(ganz, mittleres Drittel), Marge waechst mit N
    def streng(x): return min(x[1], mittlerer(x[2]))
    bester = max(streng(x) for x in k)
    schwelle = bester - marge(bester, len(k))
    nah = [x for x in k if streng(x) >= schwelle]
    return min(nah, key=lambda x: (x[3], -streng(x)))

print("="*78)
print("BENCHMARK 3 - Was die Auswahlregeln im Pruefteil wirklich bringen")
print("="*78)
print("\n1000 Durchgaenge je Zeile. 'Pruefteil' ist das WAHRE Koennen der gewaehlten")
print("Einstellung - also das, was spaeter wirklich herauskommt. 'Lernteil' ist,")
print("was sie vorher angezeigt hat. Die Luecke dazwischen ist die Selbsttaeuschung.\n")
print(f"{'Kandidaten':>11} {'Regel':<22}{'Lernteil':>10}{'Pruefteil':>11}{'Luecke':>9}{'neg.':>7}")
for n in (30, 300, 1500):
    for name, f in (("naiv: bester Ertrag", waehle_naiv),
                    ("alt: Haelfte + 2%", waehle_halb),
                    ("neu: Drittel + V(2lnN)", waehle_neu)):
        lern, pruef, neg = [], [], 0
        for _ in range(1000):
            k = lauf(n, koennen_sd=3.0, rausch_sd=12.0)
            w = f(k)
            lern.append(w[1]); pruef.append(w[0])
            if w[0] < 0: neg += 1
        print(f"{n:>11} {name:<22}{statistics.mean(lern):>9.2f}{statistics.mean(pruef):>10.2f}"
              f"{statistics.mean(lern)-statistics.mean(pruef):>9.2f}{neg/10:>6.0f}%")
    print()
