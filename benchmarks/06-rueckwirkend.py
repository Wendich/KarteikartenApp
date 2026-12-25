"""Bringt das mehrmals rueckwirkende Pruefen ueberhaupt etwas?

WICHTIG - was eine erste Fassung dieses Benchmarks falsch machte: Sie hielt die
Streuung je Fenster fest, egal wie viele Fenster es gab. Das ist falsch. Der
Zeitraum ist fest; k Fenster plus ein Suchteil heisst, jedes Fenster ist nur
noch 1/(k+1) davon. Mehr Fenster sind also KUERZERE und damit verrauschtere
Fenster - zugleich aber mehr Pruefzeit insgesamt (k/(k+1) des Zeitraums statt
1/3 beim gewoehnlichen Training). Beides muss hinein, sonst vergleicht man
Aepfel mit Birnen.

Geprueft werden:
  Teil 1  Was sagt "in b von k Fenstern besser als Halten" wirklich aus?
  Teil 2  Zaehlen oder mitteln - welches Urteil trennt gut von wertlos besser?
  Teil 3  Auswahl auf dem Suchteil: roher Endwert oder die strenge Zahl?
  Teil 4  Uebernahme des Vorrundensiegers oder jedes Fenster frisch suchen?

Geeicht an: 2 Jahre Tagestakt = rund 500 handelbare Takte. Eine Abweichung vom
blossen Halten von gut 1 Prozent je Tag ergibt auf 100 Takte rund 12 Prozent-
punkte Streuung. Eine wirklich gute Einstellung bringt +5 Prozentpunkte je 100
Takte - grosszuegig gerechnet.
"""
import math, random, statistics
random.seed(2026)

TAKTE    = 500     # handelbare Takte im ganzen Zeitraum
SIG100   = 12.0    # Streuung des Mehrertrags auf 100 Takte
GUT100   =  5.0    # wahrer Vorsprung einer guten Einstellung auf 100 Takte
ANTEIL_GUT = 0.20
N = 20000

def phi(x): return 0.5 * (1 + math.erf(x / math.sqrt(2)))

def masse(k):
    """Laenge eines Fensters, Streuung und wahrer Vorsprung darin."""
    laenge = TAKTE / (k + 1)
    skal = laenge / 100.0
    return laenge, SIG100 * math.sqrt(skal), GUT100 * skal

print("=" * 78)
print("Die Lage: mehr Fenster sind kuerzere Fenster, aber mehr Pruefzeit")
print("=" * 78)
print("  k   Fenster    Streuung   Vorsprung   'besser' bei gut   Pruefzeit gesamt")
print("  " + "-" * 72)
for k in (1, 2, 3, 4, 5, 6, 8):
    laenge, sig, gut = masse(k)
    print(f"  {k}   {laenge:5.0f} Tk   {sig:7.1f}pp   {gut:+8.1f}pp   "
          f"{phi(gut/sig)*100:14.1f} %   {k*laenge:11.0f} Tk")
print()
print("Je mehr Fenster, desto schwaecher das einzelne - aber desto mehr Pruefzeit")
print("zusammen. Das gewoehnliche Training prueft nur ein Drittel, also rund 167 Tk.")

print()
print("=" * 78)
print("Teil 1 - Was sagt 'in b von k Fenstern besser als Halten' aus?")
print("=" * 78)
print(f"Vorwissen: {ANTEIL_GUT*100:.0f} % der durchsuchten Einstellungen taugen etwas.\n")

def binom(k, b, p):
    return sum(math.comb(k, i) * p**i * (1-p)**(k-i) for i in range(b, k+1))

print("  k   Urteil      trifft bei gut   bei wertlos   danach wirklich gut")
print("  " + "-" * 68)
for k in (1, 2, 3, 4, 5, 6, 8):
    _, sig, gut = masse(k)
    pg, pw = phi(gut/sig), 0.5
    for b, wort in ((k, "alle"), (k//2 + 1, "mehrheit")):
        if wort == "mehrheit" and b >= k: continue
        tg, tw = binom(k, b, pg), binom(k, b, pw)
        post = ANTEIL_GUT*tg / (ANTEIL_GUT*tg + (1-ANTEIL_GUT)*tw)
        print(f"  {k}   {wort:<10}  {tg*100:13.1f} %  {tw*100:11.1f} %  {post*100:18.1f} %")
print()
print("'In allen Fenstern besser' klingt stark, ist es aber nicht: Bei vier")
print("Fenstern bleibt es eine Muenze mit leichtem Drall. Und weil mehr Fenster")
print("kuerzer sind, wird das Zaehlen mit steigendem k nicht besser, sondern")
print("nur seltener - bei acht Fenstern trifft es gute Einstellungen fast nie.")

print()
print("=" * 78)
print("Teil 2 - Zaehlen oder mitteln?")
print("=" * 78)
print("Die Schwelle wird jeweils so gesetzt, dass genau 10 % der wertlosen")
print("Einstellungen durchkommen; verglichen wird, wie viele gute erkannt werden.")
print("Gemittelt wird laengengewichtet, also effektiv der Mehrertrag ueber die")
print("gesamte Pruefzeit.\n")

print("  k   Zaehlen   Mitteln   Pruefzeit")
print("  " + "-" * 40)
for k in (2, 3, 4, 5, 6, 8):
    laenge, sig, gut = masse(k)
    def zieh(mu):
        return [mu + random.gauss(0, sig) for _ in range(k)]
    zw = sorted(sum(1 for x in zieh(0) if x > 0) for _ in range(N))
    mw = sorted(statistics.fmean(zieh(0)) for _ in range(N))
    sz, sm = zw[int(0.90*N)], mw[int(0.90*N)]
    tz = sum(1 for _ in range(N) if sum(1 for x in zieh(gut) if x > 0) > sz) / N
    tm = sum(1 for _ in range(N) if statistics.fmean(zieh(gut)) > sm) / N
    print(f"  {k}   {tz*100:6.1f} %  {tm*100:6.1f} %   {k*laenge:6.0f} Tk")
print()
print("Das Mitteln gewinnt immer, und mit mehr Fenstern wird es besser, waehrend")
print("das Zaehlen zerfaellt. Der Grund ist derselbe: Das Zaehlen wirft weg, um")
print("WIE VIEL ein Fenster besser war - bei kurzen Fenstern ist das fast alles.")

print()
print("=" * 78)
print("Teil 3 - Auswahl auf dem Suchteil: roher Endwert oder strenge Zahl?")
print("=" * 78)
print("30 Einstellungen. Zwei Sorten von Welt:")
print("  'gleichmaessig' - eine gute Einstellung ist in jedem Drittel gut")
print("  'launisch'      - ein Teil der Kandidaten ist nur in EINEM Drittel gut")
print("                    und sonst schlecht (das ist der Fall, gegen den die")
print("                    strenge Zahl ueberhaupt gebaut wurde)\n")

def suchlauf(art, welt, kandidaten=30):
    _, sig, gut = masse(4)
    sd = sig * math.sqrt(3)       # ein Drittel des Suchteils ist kuerzer
    bestI, bestW, wahr = None, -1e9, []
    for i in range(kandidaten):
        r = random.random()
        if welt == "launisch" and r < 0.25:
            # Launisch: in einem zufaelligen Drittel stark, in den anderen genau so
            # viel schlechter - im Mittel also WERTLOS. Eine erste Fassung gab diesen
            # Kandidaten versehentlich einen positiven Mittelwert; dann waren sie gar
            # nicht wertlos, und die strenge Zahl konnte nur verlieren, weil sie etwas
            # Brauchbares abfing.
            gl = random.randrange(3)
            echt = [gut*3.0 if j == gl else -gut*1.5 for j in range(3)]
            wahrer = 0.0
        elif r < ANTEIL_GUT + (0.25 if welt == "launisch" else 0):
            echt, wahrer = [gut]*3, gut
        else:
            echt, wahrer = [0.0]*3, 0.0
        wahr.append(wahrer)
        d = [echt[j] + random.gauss(0, sd) for j in range(3)]
        wert = statistics.fmean(d) if art == "roh" else min(statistics.fmean(d), min(d))
        if wert > bestW: bestW, bestI = wert, i
    return wahr[bestI]

for welt in ("gleichmaessig", "launisch"):
    print(f"  Welt: {welt}")
    for art, wort in (("roh", "roher Endwert"), ("streng", "strenge Zahl")):
        t = [suchlauf(art, welt) for _ in range(N // 2)]
        print(f"    {wort:<16} wahrer Vorsprung der Wahl: {statistics.fmean(t):+.2f} pp")
    print()
print("ERGEBNIS siehe Zahlen oben - der Schlusssatz stand hier urspruenglich schon,")
print("bevor gerechnet war; das war falsch herum und ist jetzt entfernt.")

print()
print("=" * 78)
print("Teil 4 - Vorrundensieger uebernehmen oder frisch suchen?")
print("=" * 78)
_, sig4, gut4 = masse(4)
def kette(art, k=4, breit=30, eng=15):
    gewaehlt, erfolge = None, []
    for _ in range(k):
        if art == "uebernahme" and gewaehlt is not None:
            anteil, kand = ANTEIL_GUT * (2.5 if gewaehlt > 0 else 0.4), eng
        else:
            anteil, kand = ANTEIL_GUT, breit
        wahr = [gut4 if random.random() < min(1, anteil) else 0.0 for _ in range(kand)]
        bestI, bestW = None, -1e9
        for i, m in enumerate(wahr):
            w = m + random.gauss(0, sig4)
            if w > bestW: bestW, bestI = w, i
        gewaehlt = wahr[bestI]
        erfolge.append(gewaehlt)
    return statistics.fmean(erfolge)

for art, wort in (("uebernahme", "Uebernahme (heute)"), ("frisch", "jedes Fenster frisch")):
    w = [kette(art) for _ in range(N // 2)]
    print(f"  {wort:<22} wahrer Vorsprung im Mittel: {statistics.fmean(w):+.2f} pp")
print()
print("Fast gleichauf. Die Uebernahme ist ein Verstaerker in beide Richtungen und")
print("vor allem billiger - sie zu ersetzen lohnt den Aufwand nicht.")
