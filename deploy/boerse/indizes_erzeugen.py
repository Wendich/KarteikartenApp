#!/usr/bin/env python3
"""Erzeugt die Index-Listen für das Börsenspiel (Reiter „Indizes“).

Liest die Mitglieder der Indizes aus Wikipedia-Tabellen, wandelt sie in Yahoo-Symbole um
und prüft jedes Symbol beim Kursdienst (Yahoo). Ergebnis:
    Karteikarten WebApp/wwwroot/boerse/spiel/indizes.json

Aufruf (dauert einige Minuten, nur Python-Standardbibliothek):
    python3 deploy/boerse/indizes_erzeugen.py
Indizes ändern sich nur ein paar Mal im Jahr – alle paar Monate neu laufen lassen reicht.
"""
import html.parser
import json
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

ZIEL = Path(__file__).resolve().parents[2] / "Karteikarten WebApp/wwwroot/boerse/spiel/indizes.json"
UA = {"User-Agent": "Mozilla/5.0 (X11; Linux x86_64) Indexliste/1.0"}
YAHOO = "https://query1.finance.yahoo.com"
EN = "https://en.wikipedia.org/wiki/"
DE = "https://de.wikipedia.org/wiki/"


def holen(url, versuche=3):
    for i in range(versuche):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=60) as r:
                return r.read().decode("utf-8", "replace")
        except Exception:
            if i == versuche - 1:
                raise
            time.sleep(5 * (i + 1))


# ───────── Wikipedia-Tabellen lesen ─────────
class _Tabellen(html.parser.HTMLParser):
    def __init__(self):
        super().__init__()
        self.tabellen, self.stapel, self.zelle, self.weg = [], [], None, 0

    def handle_starttag(self, tag, attrs):
        if tag == "table":
            t = []
            self.stapel.append(t)
            self.tabellen.append(t)
        elif not self.stapel:
            return
        elif tag == "tr":
            self.stapel[-1].append([])
        elif tag in ("td", "th"):
            self.zelle = []
            if self.stapel[-1]:
                self.stapel[-1][-1].append(self.zelle)
        elif tag in ("sup", "style"):
            self.weg += 1
        elif tag == "br" and self.zelle is not None:
            self.zelle.append(" ")

    def handle_endtag(self, tag):
        if tag == "table" and self.stapel:
            self.stapel.pop()
        elif tag in ("sup", "style") and self.weg:
            self.weg -= 1

    def handle_data(self, d):
        if self.zelle is not None and not self.weg and self.stapel:
            self.zelle.append(d)


def tabelle(url, *spalten, mindestens=15):
    """Erste Tabelle, deren Kopfzeile alle genannten Spalten enthält → Liste von dicts."""
    p = _Tabellen()
    p.feed(holen(url))
    for t in p.tabellen:
        zeilen = [[re.sub(r"\s+", " ", "".join(z)).strip() for z in r] for r in t if r]
        if len(zeilen) < mindestens:
            continue
        kopf = zeilen[0]
        if all(s in kopf for s in spalten):
            return [dict(zip(kopf, r)) for r in zeilen[1:] if len(r) >= len(kopf) - 1]
    raise RuntimeError(f"Keine Tabelle mit {spalten} in {url}")


# ───────── Yahoo ─────────
_letzter = [0.0]


def yahoo(pfad):
    warte = 0.6 - (time.time() - _letzter[0])
    if warte > 0:
        time.sleep(warte)
    _letzter[0] = time.time()
    for i in range(4):
        try:
            return json.loads(holen(YAHOO + pfad, versuche=1))
        except Exception:
            time.sleep(10 * (i + 1))
    return {}


_gueltig = {}


def pruefen(symbole):
    """Welche Symbole liefern beim Kursdienst einen Kurs?"""
    offen = [s for s in dict.fromkeys(symbole) if s not in _gueltig]
    for i in range(0, len(offen), 20):
        teil = offen[i:i + 20]
        d = yahoo("/v8/finance/spark?range=1d&interval=1d&symbols=" + ",".join(urllib.parse.quote(s) for s in teil))
        for s in teil:
            v = d.get(s) if isinstance(d, dict) else None
            _gueltig[s] = bool(v and (v.get("fulldayPrice") or any(x is not None for x in v.get("close") or [])))
    return {s for s in symbole if _gueltig.get(s)}


def suchen(begriff, endungen):
    """Yahoo-Suche (Name oder ISIN) → erstes Aktien-Symbol mit passender Börsen-Endung."""
    d = yahoo("/v1/finance/search?newsCount=0&quotesCount=10&q=" + urllib.parse.quote(begriff))
    for q in d.get("quotes", []):
        s = q.get("symbol", "")
        if q.get("quoteType") == "EQUITY" and any(s.endswith(e) if e else "." not in s for e in endungen):
            return s
    return None


# ───────── Umwandlung Kürzel → Yahoo-Symbol ─────────
def punkt_zu_strich(t):  # „BBD.B“ → „BBD-B“, „VOLV B“ → „VOLV-B“
    return re.sub(r"[.\s]+", "-", t.strip().rstrip("."))


ISIN_LAND = {"FR": ".PA", "NL": ".AS", "BE": ".BR", "PT": ".LS", "IE": ".IR", "NO": ".OL", "IT": ".MI",
             "LU": ".AS", "GB": ".L", "DE": ".DE", "CH": ".SW", "ES": ".MC", "AT": ".VI", "FI": ".HE",
             "SE": ".ST", "DK": ".CO", "PL": ".WA", "GR": ".AT"}
BOERSE = {"London Stock Exchange": ".L", "Frankfurt Stock Exchange": ".DE", "SIX Swiss Exchange": ".SW",
          "Nasdaq Stockholm": ".ST", "Borsa Italiana": ".MI", "Bolsa de Madrid": ".MC",
          "Nasdaq Copenhagen": ".CO", "Warsaw Stock Exchange": ".WA", "Nasdaq Helsinki": ".HE",
          "Euronext Athens": ".AT", "Wiener Börse": ".VI"}


def namen_kurz(name):
    """„Südzucker AG“ → „Suedzucker“, „Ströer SE & Co. KGaA“ → „Stroeer“ (für die Suche)."""
    n = re.sub(r"\[.*?\]", "", name)
    n = re.sub(r"\b(AG|SE|S\.A\.|N\.V\.|plc|Inc\.?|Ltd\.?|GmbH|KGaA|& Co\.?|Group|Holding)\b", " ", n)
    for a, b in (("ä", "ae"), ("ö", "oe"), ("ü", "ue"), ("Ä", "Ae"), ("Ö", "Oe"), ("Ü", "Ue"), ("ß", "ss")):
        n = n.replace(a, b)
    return re.sub(r"\s+", " ", n).strip(" ,&")


# Namen, die die Yahoo-Suche nicht findet → fest hinterlegt
VON_HAND = {"K+S AG": "SDF.DE", "Ströer SE & Co. KGaA": "SAX.DE", "Aroundtown S.A.": "AT1.DE",
            "Drägerwerk AG & Co. KGaA": "DRW3.DE", "Eckert & Ziegler Strahlen- und Medizintechnik AG": "EUZ.DE",
            "Do & Co": "DOC.VI", "Block, Inc.": "XYZ.AX"}


def mitglieder_aufloesen(eintraege, endungen):
    """eintraege: Liste von (name, [kandidaten], isin_oder_None). Gibt [[symbol, name], …] zurück."""
    pruefen([k for _, ks, _ in eintraege for k in ks])
    aus, fehlt = [], []
    for name, kandidaten, isin in eintraege:
        sym = next((k for k in kandidaten if _gueltig.get(k)), None) or VON_HAND.get(name)
        if not sym and isin:
            sym = suchen(isin, endungen)
        if not sym and name:
            sym = suchen(name, endungen)
        if not sym and name and namen_kurz(name) != name:
            sym = suchen(namen_kurz(name), endungen)
        if sym and pruefen([sym]):
            aus.append([sym, re.sub(r"\s*\[[^\]]*\]", "", name).strip()])
        else:
            fehlt.append(name)
    if fehlt:
        print(f"    nicht gefunden ({len(fehlt)}): {', '.join(fehlt)}")
    # doppelte Symbole (z. B. zwei Aktiengattungen über Namenssuche) nur einmal
    gesehen, eindeutig = set(), []
    for s, n in aus:
        if s not in gesehen:
            gesehen.add(s)
            eindeutig.append([s, n])
    return sorted(eindeutig, key=lambda x: x[1].casefold())


def einfach(url, sp_kuerzel, sp_name, umwandeln, endungen, *, isin=None):
    zeilen = tabelle(url, sp_kuerzel, sp_name)
    eintraege = []
    for z in zeilen:
        k = z.get(sp_kuerzel, "").strip()
        if not k:
            continue
        kand = umwandeln(k)
        eintraege.append((z[sp_name], kand if isinstance(kand, list) else [kand], z.get(isin) if isin else None))
    return mitglieder_aufloesen(eintraege, endungen)


def nur_namen(url, sp_name, endungen):
    return mitglieder_aufloesen([(z[sp_name], [], None) for z in tabelle(url, sp_name) if z.get(sp_name)], endungen)


def mit_endung(e):
    return lambda k: punkt_zu_strich(k.split(":")[-1]) + e


def stoxx600():
    eintraege = []
    for z in tabelle(EN + "STOXX_Europe_600", "Ticker", "Company", "ISIN", "Main listing"):
        t, isin, b = z["Ticker"], z["ISIN"], z["Main listing"]
        endung = BOERSE.get(b) or ISIN_LAND.get(isin[:2], "")
        kand = [punkt_zu_strich(t) + endung]
        if b == "Euronext":
            kand += [punkt_zu_strich(t) + e for e in (".PA", ".AS", ".BR", ".LS", ".IR", ".OL", ".MI") if e != endung]
        eintraege.append((z["Company"], kand, isin))
    return mitglieder_aufloesen(eintraege, [".L", ".PA", ".AS", ".BR", ".LS", ".IR", ".OL", ".DE", ".SW", ".ST",
                                            ".MI", ".MC", ".CO", ".WA", ".HE", ".AT", ".VI"])


# ───────── Die Indizes ─────────
# (id, Anzeigename, Stufe, Yahoo-Symbol des Index, Funktion für die Mitglieder, Hinweis)
INDIZES = [
    ("dax", "DAX 40", 1, "^GDAXI", lambda: einfach(EN + "DAX", "Ticker", "Company", lambda k: k, [".DE"]), ""),
    ("sp500", "S&P 500", 1, "^GSPC",
     lambda: einfach(EN + "List_of_S%26P_500_companies", "Symbol", "Security", punkt_zu_strich, [""]), ""),
    ("ndx", "Nasdaq 100", 1, "^NDX",
     lambda: einfach(DE + "NASDAQ-100", "Symbol", "Name (A–Z)", punkt_zu_strich, [""]), ""),
    ("dji", "Dow Jones 30", 1, "^DJI", lambda: nur_namen(DE + "Dow_Jones_Industrial_Average", "Name", [""]), ""),
    ("sx5e", "Euro Stoxx 50", 1, "^STOXX50E",
     lambda: einfach(EN + "EURO_STOXX_50", "Ticker", "Name", lambda k: k, [".DE", ".PA", ".AS", ".MI", ".MC", ".BR", ".HE", ".IR"]), ""),

    ("mdax", "MDAX 50", 2, "^MDAXI", lambda: nur_namen(DE + "MDAX", "Name", [".DE"]), ""),
    ("tecdax", "TecDAX 30", 2, "^TECDAX",
     lambda: einfach(DE + "TecDAX", "Symbol", "Name", lambda k: [k + ".DE", k + ".F"], [".DE"]), ""),
    ("sdax", "SDAX 70", 2, "^SDAXI", lambda: nur_namen(DE + "SDAX", "Name", [".DE"]), ""),
    ("n225", "Nikkei 225", 2, "^N225", lambda: einfach(DE + "Nikkei_225", "Code", "Name", lambda k: k + ".T", [".T"]), ""),
    ("ftse", "FTSE 100", 2, "^FTSE",
     lambda: einfach(EN + "FTSE_100_Index", "Ticker", "Company", mit_endung(".L"), [".L"], isin="ISIN"), ""),
    ("smi", "SMI 20", 2, "^SSMI", lambda: einfach(EN + "Swiss_Market_Index", "Ticker", "Name", mit_endung(".SW"), [".SW"]), ""),
    ("atx", "ATX", 2, "^ATX", lambda: nur_namen(DE + "Austrian_Traded_Index", "Name", [".VI"]), ""),
    ("stoxx600", "Stoxx Europe 600", 2, "^STOXX", stoxx600, ""),

    ("cac", "CAC 40", 3, "^FCHI", lambda: einfach(EN + "CAC_40", "Ticker", "Company", lambda k: k, [".PA", ".AS"]), ""),
    ("ibex", "IBEX 35", 3, "^IBEX", lambda: einfach(EN + "IBEX_35", "Ticker", "Company", lambda k: k, [".MC"]), ""),
    ("mib", "FTSE MIB", 3, "FTSEMIB.MI", lambda: einfach(EN + "FTSE_MIB", "Ticker", "Company", lambda k: k, [".MI"], isin="ISIN"), ""),
    ("aex", "AEX", 3, "^AEX", lambda: einfach(EN + "AEX_index", "Ticker", "Company", lambda k: k, [".AS"]), ""),
    ("hsi", "Hang Seng", 3, "^HSI",
     lambda: einfach(EN + "Hang_Seng_Index", "Ticker", "Name", lambda k: re.sub(r"\D", "", k).zfill(4) + ".HK", [".HK"]), ""),
    ("kospi", "KOSPI 200", 3, "^KS200",
     lambda: einfach(EN + "KOSPI_200", "Symbol", "Company", lambda k: [k + ".KS", k + ".KQ"], [".KS", ".KQ"]),
     "Die 200 größten Werte des KOSPI"),
    ("nifty", "Nifty 50", 3, "^NSEI", lambda: einfach(EN + "NIFTY_50", "Symbol", "Company name", mit_endung(".NS"), [".NS"]), ""),
    ("tsx", "S&P/TSX", 3, "^GSPTSE",
     lambda: einfach(EN + "S%26P/TSX_Composite_Index", "Ticker", "Company", mit_endung(".TO"), [".TO"]), ""),
    ("asx", "ASX 200", 3, "^AXJO", lambda: einfach(EN + "S%26P/ASX_200", "Code", "Company", mit_endung(".AX"), [".AX"]), ""),
    ("bvsp", "Bovespa", 3, "^BVSP",
     lambda: einfach(EN + "List_of_companies_listed_on_B3", "Ticker", "Company", mit_endung(".SA"), [".SA"]), ""),
    ("rut", "Russell 2000", 3, "^RUT",
     lambda: [["IWM", "iShares Russell 2000 ETF"], ["VTWO", "Vanguard Russell 2000 ETF"],
              ["XRS2.DE", "Xtrackers Russell 2000 UCITS ETF"]],
     "Die 2000 Einzelwerte gibt es nicht als freie Liste – handelbar über ETFs oder einzeln über die Suche"),
]


def main():
    nur = set(sys.argv[1:])
    alt = {i["id"]: i for i in json.loads(ZIEL.read_text())["indizes"]} if ZIEL.exists() else {}
    aus = []
    for iid, name, stufe, symbol, holen_fn, hinweis in INDIZES:
        if nur and iid not in nur and iid in alt:
            aus.append(alt[iid])
            continue
        print(f"{name} …", flush=True)
        try:
            mitglieder = holen_fn()
        except Exception as e:
            print(f"    FEHLER: {e}")
            if iid in alt:
                print("    → alte Liste bleibt")
                aus.append(alt[iid])
            continue
        print(f"    {len(mitglieder)} Werte")
        eintrag = {"id": iid, "name": name, "stufe": stufe, "symbol": symbol, "werte": mitglieder}
        if hinweis:
            eintrag["hinweis"] = hinweis
        aus.append(eintrag)
    ZIEL.write_text(json.dumps({"stand": time.strftime("%Y-%m-%d"), "indizes": aus}, ensure_ascii=False,
                               separators=(",", ":")) + "\n")
    print(f"geschrieben: {ZIEL} ({ZIEL.stat().st_size // 1024} KB)")


if __name__ == "__main__":
    main()
