#!/usr/bin/env python3
"""Erzeugt die Krypto-Indizes für das Börsenspiel: Zehnerpäckchen nach Marktwert, das größte zuerst.

Rangliste von CoinGecko, Kurse von Yahoo (KÜRZEL-EUR). Weggelassen werden Stablecoins und verpackte Münzen (sie bilden nur etwas anderes ab),
Münzen mit weniger als zweieinhalb Jahren Kursen und solche, bei denen Yahoo unter dem Kürzel eine andere Münze führt (Preis weicht ab).
Ergebnis: Karteikarten WebApp/wwwroot/boerse/spiel/krypto-indizes.json

Aufruf (rund drei Minuten, nur Standardbibliothek): python3 deploy/boerse/krypto_indizes.py
Die Reihenfolge ändert sich mit der Zeit; alle paar Monate neu laufen lassen reicht.
"""
import json
import re
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

ZIEL = Path(__file__).resolve().parents[2] / "Karteikarten WebApp/wwwroot/boerse/spiel/krypto-indizes.json"
MUENZEN = "https://api.coingecko.com/api/v3/coins/markets?vs_currency=eur&order=market_cap_desc&per_page=250&page=1"
PAKETE, JE, MINDEST_TAGE = 5, 10, 900


def holen(url):
    for i in range(4):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0 (X11; Linux x86_64) Indexliste/1.0"}), timeout=15) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            if e.code == 404:
                return None
            if i == 3:
                raise
        except OSError:
            if i == 3:
                raise
        time.sleep(8 * (i + 1))


def pruefen(kuerzel, preis):
    """Yahoo-Kürzel, wenn dort dieselbe Münze mit genug Verlauf liegt, sonst der Grund dagegen."""
    d = holen(f"https://query1.finance.yahoo.com/v8/finance/chart/{kuerzel}?range=5y&interval=1d")
    time.sleep(.4)
    try:
        r = d["chart"]["result"][0]
        tage, dort, alt = sum(x is not None for x in r["indicators"]["quote"][0]["close"]), r["meta"]["regularMarketPrice"], time.time() - r["meta"]["regularMarketTime"]
    except (TypeError, KeyError, IndexError):
        return False, "keine Kurse"
    if tage < MINDEST_TAGE or alt > 86400 or abs(dort / preis - 1) > .05:
        return False, f"{tage} Tage, Preis {dort:.6g} statt {preis:.6g}"
    return True, kuerzel


def finden(k, name, preis):
    ok, was = pruefen(k + "-EUR", preis)
    if ok:
        return ok, was
    # Gibt es das Kürzel mehrfach, hängt Yahoo eine Nummer an (UNI7083-EUR). Die steht nur in der Suche.
    d = holen("https://query1.finance.yahoo.com/v1/finance/search?newsCount=0&quotesCount=10&q=" + urllib.parse.quote(name)) or {}
    time.sleep(.4)
    for q in d.get("quotes", []):
        m = re.fullmatch(re.escape(k) + r"(\d+)-(USD|EUR)", q.get("symbol", ""))
        if m:
            ok, neu = pruefen(f"{k}{m[1]}-EUR", preis)
            if ok:
                return ok, neu
            was += "; " + neu
    return False, was


weg = set()
for art in ("stablecoins", "wrapped-tokens", "liquid-staking-tokens"):
    weg |= {x["id"] for x in holen(MUENZEN + "&category=" + art)}
    time.sleep(3)
gut = []
for m in holen(MUENZEN):
    k = m["symbol"].upper()
    if m["id"] in weg or not (k.isascii() and k.isalnum()) or any(w in m["name"].lower() for w in ("wrapped", "staked", "bridged")) or not m["current_price"]:
        continue
    ok, was = finden(k, m["name"], m["current_price"])
    if not ok or any(z[0] == was for z in gut):
        print(m["market_cap_rank"], k, m["name"], "- weg:", was if not ok else "doppelt", flush=True)
        continue
    gut.append([was, m["name"]])
    print(m["market_cap_rank"], was, m["name"], "OK", len(gut), flush=True)
    if len(gut) == PAKETE * JE:
        break
if len(gut) < PAKETE * JE:
    raise SystemExit(f"Nur {len(gut)} Münzen gefunden, Datei bleibt, wie sie ist")
listen = [dict(id=f"krypto-{i + 1}", name=f"Krypto Platz {i * JE + 1} bis {(i + 1) * JE}", stufe=4, werte=gut[i * JE:(i + 1) * JE]) for i in range(PAKETE)]
listen.append(dict(id="krypto-alle", name=f"Krypto, alle {len(gut)}", stufe=4, werte=gut))
ZIEL.write_text(json.dumps(dict(stand=time.strftime("%Y-%m-%d"), indizes=listen), ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
print("geschrieben:", ZIEL)
