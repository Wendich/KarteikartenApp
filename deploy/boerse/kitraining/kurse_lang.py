#!/usr/bin/env python3
"""Dieselben Aktien wie im Ordner „kurse“, aber seit 1990 statt 2005: kurse_lang.py VON NACH. Gleiche Quelle und gleiches Format wie KiTraining.cs (ReiheAsync).

Nur für die Suche nach handelnden Netzen (reihe.py, Ordner mit „lang“). Die Website benutzt weiter „kurse“. Ein zweiter Aufruf holt nur, was fehlt.
Alte Jahre, in denen eine Aktie an mehr als einem Viertel der Tage denselben Kurs hatte, fallen samt allem davor weg."""
import json, math, os, sys, time, urllib.error, urllib.parse, urllib.request
from array import array
from concurrent.futures import ThreadPoolExecutor

VON, NACH = sys.argv[1:3]
os.makedirs(NACH, exist_ok=True)


def reihe(datei):
    if os.path.exists(f"{NACH}/{datei}"):
        return 1
    bis = array("d", open(f"{VON}/{datei}", "rb").read())[-6]      # nicht neuer als die kurze Fassung, damit beide zusammenpassen
    url = f"https://query1.finance.yahoo.com/v8/finance/chart/{urllib.parse.quote(datei[:-3])}?interval=1d&period1=631152000&period2={int((bis + 2) * 86400)}&includePrePost=false"
    for n in range(5):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"}), timeout=40) as r:
                d = json.load(r)["chart"]["result"][0]
            break
        except urllib.error.HTTPError as e:
            if e.code == 404:
                return 0
            time.sleep(60 if e.code == 429 else 3)
        except (OSError, ValueError):
            time.sleep(3)
    else:
        return 0
    q, z = d["indicators"]["quote"][0], []
    for i, ts in enumerate(d.get("timestamp", [])):
        w = [q[f][i] for f in ("open", "high", "low", "close")]
        tag = math.floor((ts + 10800) / 86400)
        if None not in w and tag <= bis:
            z.append([tag, *w, q["volume"][i] or 0])
    if datei[0] != "^" and "=" not in datei:
        jahre = {}
        for a, b in zip(z, z[1:]):
            jahre.setdefault(int(b[0] / 365.25), []).append(a[4] == b[4])
        ab = 0
        for j in sorted(jahre, reverse=True):
            if sum(jahre[j]) > .25 * len(jahre[j]):
                ab = j + 1
                break
        z = [x for x in z if int(x[0] / 365.25) >= ab]
    if not z:
        return 0
    with open(f"{NACH}/{datei}.neu", "wb") as f:
        array("d", [x for y in z for x in y]).tofile(f)
    os.replace(f"{NACH}/{datei}.neu", f"{NACH}/{datei}")
    time.sleep(.3)
    return 1


l = sorted(x for x in os.listdir(VON) if x.endswith(".v6"))
with ThreadPoolExecutor(4) as p:
    print(sum(p.map(reihe, l)), "von", len(l))
