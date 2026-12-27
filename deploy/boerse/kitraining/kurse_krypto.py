#!/usr/bin/env python3
"""Vier-Stunden-Kurse aller Kryptowährungen für die zweite KI (trainieren.py mit KI_ART=krypto): kurse_krypto.py ORDNER

Quelle ist Binance (öffentlich, ohne Anmeldung), alle Paare gegen USDT seit 2017, auch solche, die es dort nicht mehr gibt: Nähme man nur die
heutigen, lernte die KI nur an Überlebenden. Nicht dabei sind Münzen mit festem Kurs, nachgebildete Aktien, verpackte Doppelgänger und gehebelte Papiere.
Je Münze eine Datei KÜRZEL.v6: Nummer der Kerze (Sekunden / 14400), Eröffnung, Hoch, Tief, Schluss, Umsatz in USDT. Nur geschlossene Kerzen.
Ein zweiter Aufruf holt nur, was fehlt."""
import json, os, re, sys, time, urllib.error, urllib.request
from array import array
from concurrent.futures import ThreadPoolExecutor

O, BASIS, SEK = sys.argv[1], "https://data-api.binance.vision/api/v3/", 14400
FEST = set("USDC TUSD BUSD FDUSD DAI USDP PAX USDS USDSB SUSD UST USTC USD1 USDE BFUSD XUSD RLUSD EURI AEUR EUR GBP AUD TRY BRL RUB UAH NGN ZAR IDRT BIDR BVND BKRW PAXG XAUT WBTC WBETH BNSOL BETH".split())

# Ein B am Ende heißt dort meist: nachgebildete Aktie (NVDAB, TSLAB). Diese hier sind wirklich Münzen.
MIT_B = set("BNB DGB TRB CKB SHIB MOB PHB VIB AMB ARB BB YB".split())


def holen(pfad):
    for n in range(6):
        try:
            with urllib.request.urlopen(BASIS + pfad, timeout=30) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            if e.code == 400:
                return []
            time.sleep(int(e.headers.get("Retry-After") or 20) if e.code in (418, 429) else 3)
        except OSError:
            time.sleep(3)
    raise RuntimeError("Binance antwortet nicht: " + pfad)


def muenze(s):
    datei = f"{O}/{s}.v6"
    alt = array("d", open(datei, "rb").read() if os.path.exists(datei) else b"")
    ab, neu, jetzt = int(alt[-6] + 1) * SEK if len(alt) else 1502928000, {}, time.time()
    while ab + SEK <= jetzt:
        k = holen(f"klines?symbol={s}USDT&interval=4h&limit=1000&startTime={ab * 1000}")
        neu.update({x[0] // 1000 // SEK: [*map(float, x[1:5]), float(x[7])] for x in k if x[0] / 1000 + SEK <= jetzt})
        if len(k) < 1000:
            break
        ab = k[-1][0] // 1000 + SEK
    if neu:
        for t in sorted(neu):
            alt.extend([t, *neu[t]])
        with open(datei + ".neu", "wb") as f:
            alt.tofile(f)
        os.replace(datei + ".neu", datei)
    return s, len(alt) // 6


os.makedirs(O, exist_ok=True)
paare = sorted({x["baseAsset"] for x in holen("exchangeInfo")["symbols"] if x["quoteAsset"] == "USDT"})
paare = [s for s in paare if s not in FEST and re.fullmatch(r"[A-Z0-9]{2,12}", s) and not re.search(r".{2}(UP|DOWN|BULL|BEAR)$", s) and (s[-1] != "B" or s in MIT_B) or s in ("JUP", "SYRUP")]
for f in os.listdir(O):   # von einer früheren Fassung geholt, gehört aber nicht dazu
    if f.endswith(".v6") and f[:-3] not in paare:
        os.remove(f"{O}/{f}")
with ThreadPoolExecutor(40) as e:
    r = dict(e.map(muenze, paare))
with open(f"{O}/kurse.json", "w") as f:
    json.dump(dict(ts=time.time(), zahl=sum(v > 0 for v in r.values()), namen={k: k for k, v in r.items() if v}), f)
print(len(paare), "Paare,", sum(v > 0 for v in r.values()), "mit Kursen,", sum(v >= 2000 for v in r.values()), "mit mindestens 2000 Kerzen,", sum(r.values()), "Kerzen")
