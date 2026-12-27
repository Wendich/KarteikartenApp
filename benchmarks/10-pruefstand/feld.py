#!/usr/bin/env python3
"""Prüfstand: rechnet jede Variante für viele Aktien und Körbe in vier Prüfzeiträumen, die sich nicht überschneiden.

  python3 feld.py <entwicklung|bestaetigung> <ausgabe.jsonl> [--tief] [--takt 1d] [--nur korb|aktie] [--erste N] Variante [Variante …]

Beispiel:  python3 feld.py entwicklung a.jsonl ohne:BoersenVersuch.Trend=0 halten:BoersenVersuch.Trend=3
Vorher:    dotnet build -c Release      Danach:  python3 auswerten.py a.jsonl

Regel: Auf „entwicklung“ darf ausprobiert werden. „bestaetigung“ bekommt nur, was dort gewonnen hat, und zwar einmal.
Rechnet nur auf CPU 1 mit niedrigster Priorität; CPU 2 gehört dem Tiefentraining. Fertige Fälle werden übersprungen.
"""
import argparse, json, os, queue, subprocess, threading
from concurrent.futures import ThreadPoolExecutor
ORT = os.path.dirname(os.path.abspath(__file__))
DLL = os.environ.get('PRUEFSTAND', ORT + '/bin/Release/net10.0/pruefstand.dll')   # ein anderer Bauordner, während hier noch einer läuft
# Fünf Jahre im Tagestakt, davon das letzte Drittel Prüfteil: je rund 20 Monate, lückenlos hintereinander
ENDEN = {'1d': (5, ['2026-12-24', '2025-04-24', '2023-08-24', '2021-12-24']), '12h': (1.5, ['2026-12-24'])}
p = argparse.ArgumentParser(); p.add_argument('liste'); p.add_argument('aus'); p.add_argument('varianten', nargs='+')
p.add_argument('--tief', action='store_true'); p.add_argument('--takt', default='1d'); p.add_argument('--nur'); p.add_argument('--erste', type=int)
a = p.parse_args()
faelle = json.load(open(ORT + '/aktien.json'))[a.liste]
faelle = [f for f in faelle if not a.nur or ('/' in f) == (a.nur == 'korb')][:a.erste]
faelle.sort(key=lambda f: '/' not in f)          # Körbe zuerst, sie dauern am längsten
jahre, enden = ENDEN[a.takt]
namen = {v.split(':')[0] for v in a.varianten}
fertig = {}
if os.path.exists(a.aus):
    for z in open(a.aus):
        z = json.loads(z)
        if 'Kursdienst' in z.get('fehler', ''): continue      # war nur vorübergehend, noch einmal versuchen
        fertig.setdefault((z['fall'], z['takt'], z['ende'], z['tief']), set()).add(z['variante'])
auftraege = [(f, e, [v for v in a.varianten if v.split(':')[0] not in fertig.get((f, a.takt, e, a.tief), ())]) for f in faelle for e in enden]
auftraege = [x for x in auftraege if x[2]]
frei, schloss = queue.Queue(), threading.Lock()
for i in range(11): frei.put(i)
def rechnen(x):
    fall, ende, varianten = x; i = frei.get()
    try:
        kerne = f'{4 + i * 4}-{7 + i * 4},{100 + i * 4}-{103 + i * 4}'
        r = subprocess.run(['nice', '-n', '19', 'taskset', '-c', kerne, 'timeout', '4000', 'dotnet', DLL,
            fall, a.takt, str(jahre), ende, '1' if a.tief else '0', '3', *varianten], capture_output=True, text=True)
        zeilen = [z for z in r.stdout.splitlines() if z.startswith('{')]
        with schloss, open(a.aus, 'a') as f: f.write(''.join(z + '\n' for z in zeilen))
        if len(zeilen) < len(varianten): print('ABGEBROCHEN', fall, ende, len(zeilen), 'von', len(varianten), r.stderr[:120].replace('\n', ' '), flush=True)
    finally: frei.put(i)
with ThreadPoolExecutor(11) as t: list(t.map(rechnen, auftraege))
print('fertig', len(auftraege), 'Aufträge')
