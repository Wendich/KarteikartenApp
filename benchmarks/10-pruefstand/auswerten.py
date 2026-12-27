#!/usr/bin/env python3
"""Wertet feld.py aus:  python3 auswerten.py a.jsonl [b.jsonl …]

1. Jede Variante gegen vier Gegner im selben Prüfteil: Halten, halb Halten/halb bar, 200-Tage-Regel, Zufall mit gleicher Marktzeit.
2. Jede Variante gegen die erste, Fall für Fall. Die Streuung (±) wird nach Aktien geklumpt gerechnet: Vier Zeiträume
   derselben Aktie sind keine vier unabhängigen Beweise. „gekappt“ begrenzt jeden Fall auf ±15 Punkte gegen Ausreißer.
Bestätigt heißt: gekappter Vorsprung über zwei ± UND in mindestens drei von vier Zeiträumen vorn.
"""
import collections, json, statistics as st, sys
Z = {}
fehler = collections.Counter()
for d in sys.argv[1:]:
    for z in map(json.loads, open(d)):
        if 'fehler' in z: fehler[z['fehler'][:70]] += 1
        else: Z[(z['fall'], z['takt'], z['tief'], z['ende']), z['variante']] = z
varianten = list(dict.fromkeys(v for _, v in Z))
def streu(paare):
    """Mittel und Standardfehler, nach Aktien geklumpt."""
    m = st.mean(w for _, w in paare); g = collections.defaultdict(float)
    for k, w in paare: g[k] += w - m
    n = len(g); return m, (n / max(1, n - 1) * sum(x * x for x in g.values())) ** .5 / len(paare)
kappen = lambda x: max(-15, min(15, x))
print('Fälle ohne Ergebnis:', dict(fehler) or 'keine')
for tief in sorted({k[2] for k, _ in Z}):
  for art, korb in (('Aktien', False), ('Körbe', True)):
    K = [k for k in {k for k, _ in Z} if k[2] == tief and ('/' in k[0]) == korb and all((k, v) in Z for v in varianten)]
    if len(K) < 3: continue
    print(f"\n=== {'Tiefentraining' if tief else 'Kauftraining'}, {art}: {len(K)} Fälle, {len({k[0] for k in K})} verschiedene ===")
    e = [Z[k, varianten[0]] for k in K]; r = [x for x in e if 'regel200' in x]
    print(f"{'Halten':14s} Prüf {st.mean(x['halten'] for x in e):+6.1f}  im Minus {sum(x['halten'] < 0 for x in e) / len(e):4.0%}  Rückschlag {st.mean(x['haltenRueck'] for x in r):4.1f}")
    print(f"{'halb Halten':14s} Prüf {st.mean(x['halten'] / 2 for x in e):+6.1f}")
    print(f"{'200-Tage-Regel':14s} Prüf {st.mean(x['regel200'] for x in r):+6.1f}  im Minus {sum(x['regel200'] < 0 for x in r) / len(r):4.0%}  Rückschlag {st.mean(x['regel200Rueck'] for x in r):4.1f}")
    for v in varianten:
        x = [Z[k, v] for k in K]; u = [y for y in x if 'zufall' in y]
        print(f"{v:14s} Prüf {st.mean(y['pruef'] for y in x):+6.1f}  im Minus {sum(y['pruef'] < 0 for y in x) / len(x):4.0%}  Rückschlag {st.mean(y['rueck'] for y in x):4.1f}"
              f"  besser als Halten {sum(y['pruef'] > y['halten'] for y in x) / len(x):4.0%}, als 200-Tage {sum(y['pruef'] > y.get('regel200', 0) for y in x) / len(x):4.0%}"
              + (f", gegen Zufall {'%+.1f ±%.1f' % streu([(y['fall'], y['pruef'] - y['zufall']) for y in u])}" if u else '')
              + f"  ({st.mean(y['sek'] for y in x):.0f} s)")
    for v in varianten[1:]:
        d = [(k, Z[k, v]['pruef'] - Z[k, varianten[0]]['pruef']) for k in K]
        m, s = streu([(k[0], w) for k, w in d]); mk, sk = streu([(k[0], kappen(w)) for k, w in d])
        zeit = {e: st.mean(kappen(w) for k, w in d if k[3] == e) for e in sorted({k[3] for k in K})}
        ja = mk > 2 * sk and sum(w > 0 for w in zeit.values()) >= max(1, round(.75 * len(zeit)))
        print(f"  {v} gegen {varianten[0]}: {m:+.1f} ±{s:.1f}, gekappt {mk:+.1f} ±{sk:.1f}, Median {st.median(w for _, w in d):+.1f}, besser {sum(w > .05 for _, w in d)} / schlechter {sum(w < -.05 for _, w in d)}"
              f" | je Zeitraum {'  '.join(f'{e[:7]} {w:+.1f}' for e, w in zeit.items())} | {'BESTÄTIGT' if ja else 'nicht bestätigt'}")
