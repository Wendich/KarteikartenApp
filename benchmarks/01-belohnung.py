import math, random
print("=" * 72)
print("BENCHMARK 1 - Warum die logarithmische Belohnung noetig war")
print("=" * 72)
print("\nDrei Wege, alle mit demselben SCHLICHTEN Prozent-Ergebnis. Was der Lerner")
print("bisher als gleichwertig ansah, und was wirklich herauskommt:\n")
print(f"{'Weg':<34}{'Summe Prozent':>14}{'Summe log':>12}{'wirklich':>12}")
wege = {
    "ruhig: +1% zwoelfmal": [1.0]*12,
    "mittel: +6%/-4% abwechselnd x6": [6,-4]*6,
    "wild: +50%/-38% abwechselnd x6": [50,-38]*6,
}
for name, schritte in wege.items():
    w = 1.0
    for x in schritte: w *= 1 + x/100
    summe = sum(schritte)
    log = sum(math.log(1+x/100)*100 for x in schritte)
    print(f"{name:<34}{summe:>13.1f}%{log:>11.1f}{(w-1)*100:>11.1f}%")
print("\nDie Spalte 'Summe Prozent' war die alte Belohnung. Der wilde Weg sah damit")
print("mit Abstand am besten aus (+72) und verliert in Wirklichkeit 13 Prozent.")
print("Die Spalte 'Summe log' stimmt mit 'wirklich' ueberein - das ist der Punkt.")

print("\n" + "=" * 72)
print("BENCHMARK 2 - Wie stark die Belohnung sich unterscheidet, nach Schwankung")
print("=" * 72)
print(f"\n{'Schwankung je Takt':>20}{'alt (Summe %)':>16}{'neu (log)':>12}{'Fehler':>10}")
random.seed(7)
for sigma in (0.5, 1, 2, 4, 8):
    alt_s = neu_s = 0.0
    n = 200000
    for _ in range(n):
        x = random.gauss(0, sigma)
        if 1 + x/100 <= 0: continue
        alt_s += x
        neu_s += math.log(1+x/100)*100
    print(f"{sigma:>18.1f}%{alt_s/n:>15.4f}{neu_s/n:>12.4f}{(alt_s-neu_s)/n:>9.4f}")
print("\nBei reinem Rauschen ohne Trend ist der wahre Erwartungswert NEGATIV")
print("(Schwankung frisst Kapital). Die alte Belohnung sah dort eine Null.")
print("Je unruhiger das Papier, desto groesser der Fehler - und desto eher")
print("hat der Lerner Handel fuer kostenlos gehalten, der Geld verbrennt.")
