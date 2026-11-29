#!/usr/bin/env python3
"""Websuche für LibreChat: SearXNG-Suche plus eigenes Lesen der Trefferseiten, als MCP-Server.

Der Aufwand (Stufe 1–10) bestimmt, wie viele Seiten gelesen werden. Stufe 3 entspricht dem,
was LibreChat mit Tavily standardmäßig macht (8 Treffer, 5 Seiten gelesen).
Quelle der Stufe: Werkzeugparameter „aufwand“ > Kopfzeile X-Websuche-Aufwand > 3.

Nur Standardbibliothek. Läuft im Container, siehe compose.yaml.
"""
import http.client
import ipaddress
import json
import os
import re
import socket
import ssl
import sys
import time
import zlib
from concurrent.futures import ThreadPoolExecutor, as_completed
from html.parser import HTMLParser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlencode, urljoin, urlsplit

SEARXNG_URL = os.environ.get("SEARXNG_URL", "http://searxng:8080").rstrip("/")
PORT = int(os.environ.get("PORT", "8000"))
STANDARD_STUFE = 3

# Stufe: (gelesene Seiten, gesammelte Suchtreffer, Zeichenbudget der Antwort, Gesamtfrist in s)
STUFEN = {
    1: (2, 4, 6000, 15),
    2: (3, 6, 9000, 18),
    3: (5, 8, 15000, 20),   # = LibreChat/Tavily-Standard
    4: (8, 12, 20000, 25),
    5: (12, 18, 26000, 30),
    6: (18, 26, 32000, 40),
    7: (25, 36, 38000, 50),
    8: (35, 50, 44000, 60),
    9: (50, 70, 52000, 75),
    10: (80, 110, 60000, 90),  # sehr, sehr übertrieben
}

MAX_BYTES = 1_500_000
SEITEN_TIMEOUT = 8
MAX_WEITERLEITUNGEN = 5
USER_AGENT = "Mozilla/5.0 (X11; Linux x86_64) Websuche/1.0"
PROTOKOLLE = ("2025-06-18", "2025-03-26", "2024-11-05")


def stufe_lesen(*werte):
    """Erste gültige Ganzzahl 1–10 aus den Werten, sonst die Standardstufe."""
    for wert in werte:
        try:
            zahl = int(str(wert).strip())
        except (TypeError, ValueError):
            continue
        if 1 <= zahl <= 10:
            return zahl
    return STANDARD_STUFE


# ---------- Sicheres Abrufen (nur öffentliche Adressen) ----------

class Gesperrt(Exception):
    pass


def oeffentliche_ip(host, port):
    """Löst den Host auf; alle Adressen müssen öffentlich sein. Gibt die erste zurück."""
    try:
        infos = socket.getaddrinfo(host, port, type=socket.SOCK_STREAM)
    except socket.gaierror as e:
        raise Gesperrt(f"DNS: {e}")
    adressen = []
    for info in infos:
        ip = ipaddress.ip_address(info[4][0].split("%")[0])
        if ip.version == 6 and ip.ipv4_mapped:
            ip = ip.ipv4_mapped
        if not ip.is_global or ip.is_multicast:
            raise Gesperrt(f"nicht öffentliche Adresse {ip}")
        adressen.append((info[0], info[4]))
    if not adressen:
        raise Gesperrt("keine Adresse")
    return adressen[0]


class _Verbindung(http.client.HTTPConnection):
    def __init__(self, host, port, ziel, timeout):
        super().__init__(host, port, timeout=timeout)
        self._ziel = ziel

    def connect(self):
        familie, adresse = self._ziel
        self.sock = socket.socket(familie, socket.SOCK_STREAM)
        self.sock.settimeout(self.timeout)
        self.sock.connect(adresse)


class _TlsVerbindung(_Verbindung):
    _kontext = ssl.create_default_context()

    def connect(self):
        super().connect()
        self.sock = self._kontext.wrap_socket(self.sock, server_hostname=self.host)


def seite_holen(url, timeout=SEITEN_TIMEOUT):
    """Holt eine Seite über eine geprüfte öffentliche IP. Gibt (endgültige URL, Text-HTML) zurück."""
    for _ in range(MAX_WEITERLEITUNGEN + 1):
        teile = urlsplit(url)
        if teile.scheme not in ("http", "https") or not teile.hostname:
            raise Gesperrt("nur http/https")
        if teile.username or teile.password:
            raise Gesperrt("Zugangsdaten in URL")
        tls = teile.scheme == "https"
        port = teile.port or (443 if tls else 80)
        ziel = oeffentliche_ip(teile.hostname, port)
        klasse = _TlsVerbindung if tls else _Verbindung
        verbindung = klasse(teile.hostname, port, ziel, timeout)
        pfad = (teile.path or "/") + (f"?{teile.query}" if teile.query else "")
        try:
            verbindung.request("GET", pfad, headers={
                "Host": teile.netloc.rsplit("@", 1)[-1],
                "User-Agent": USER_AGENT,
                "Accept": "text/html,application/xhtml+xml,text/plain;q=0.8",
                "Accept-Language": "de,en;q=0.7",
                "Accept-Encoding": "gzip, deflate",
                "Connection": "close",
            })
            antwort = verbindung.getresponse()
            if antwort.status in (301, 302, 303, 307, 308):
                ort = antwort.getheader("Location")
                if not ort:
                    raise Gesperrt("Weiterleitung ohne Ziel")
                url = urljoin(url, ort)
                continue
            if antwort.status != 200:
                raise Gesperrt(f"HTTP {antwort.status}")
            art = (antwort.getheader("Content-Type") or "").lower()
            if not any(t in art for t in ("text/html", "application/xhtml", "text/plain")):
                raise Gesperrt(f"Inhaltstyp {art or 'unbekannt'}")
            daten = antwort.read(MAX_BYTES + 1)[:MAX_BYTES]
            kodierung = (antwort.getheader("Content-Encoding") or "").lower()
            if kodierung in ("gzip", "deflate"):
                fenster = 16 + zlib.MAX_WBITS if kodierung == "gzip" else zlib.MAX_WBITS
                daten = zlib.decompressobj(fenster).decompress(daten, MAX_BYTES * 4)
            zeichensatz = re.search(r"charset=([\w-]+)", art)
            if not zeichensatz:
                zeichensatz = re.search(rb'<meta[^>]+charset=["\']?([\w-]+)', daten[:4096], re.I)
                name = zeichensatz.group(1).decode("ascii", "ignore") if zeichensatz else "utf-8"
            else:
                name = zeichensatz.group(1)
            try:
                text = daten.decode(name, errors="replace")
            except LookupError:
                text = daten.decode("utf-8", errors="replace")
            return url, text, "text/plain" in art
        finally:
            verbindung.close()
    raise Gesperrt("zu viele Weiterleitungen")


# ---------- Text aus HTML ----------

class _Textsammler(HTMLParser):
    UEBERSPRINGEN = {"script", "style", "noscript", "svg", "nav", "header", "footer", "aside",
                     "form", "button", "select", "template", "iframe", "canvas"}
    BLOECKE = {"p", "div", "section", "article", "main", "li", "ul", "ol", "br", "tr", "table",
               "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "dd", "dt", "td", "th"}

    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.tiefe = 0
        self.titel = ""
        self._im_titel = False
        self.teile = []

    def handle_starttag(self, tag, attrs):
        if tag in self.UEBERSPRINGEN:
            self.tiefe += 1
        elif tag == "title":
            self._im_titel = True
        if tag in self.BLOECKE:
            self.teile.append("\n")

    def handle_startendtag(self, tag, attrs):
        if tag in self.BLOECKE:
            self.teile.append("\n")

    def handle_endtag(self, tag):
        if tag in self.UEBERSPRINGEN and self.tiefe:
            self.tiefe -= 1
        elif tag == "title":
            self._im_titel = False
        if tag in self.BLOECKE:
            self.teile.append("\n")

    def handle_data(self, data):
        if self._im_titel:
            self.titel += data
        elif not self.tiefe:
            self.teile.append(data)


def absaetze(html, ist_text=False):
    if ist_text:
        roh, titel = html, ""
    else:
        sammler = _Textsammler()
        try:
            sammler.feed(html)
            sammler.close()
        except Exception:
            pass
        roh, titel = "".join(sammler.teile), sammler.titel
    liste = []
    for block in re.split(r"\n\s*\n|\n", roh):
        block = re.sub(r"\s+", " ", block).strip()
        if len(block) >= 40:
            liste.append(block)
    return re.sub(r"\s+", " ", titel).strip(), liste


def woerter(text):
    return {w for w in re.findall(r"\w+", text.lower()) if len(w) >= 3}


def auszug(liste, anfrage, budget):
    """Wählt die zur Anfrage passendsten Absätze bis zum Budget, in Originalreihenfolge."""
    begriffe = woerter(anfrage)
    bewertet = []
    for i, block in enumerate(liste):
        treffer = len(begriffe & woerter(block))
        bewertet.append((treffer, -i, i, block))
    bewertet.sort(reverse=True)
    gewaehlt, laenge = [], 0
    for treffer, _, i, block in bewertet:
        if laenge >= budget:
            break
        if treffer == 0 and gewaehlt:
            break
        rest = budget - laenge
        stueck = block if len(block) <= rest else block[:rest].rsplit(" ", 1)[0] + " …"
        gewaehlt.append((i, stueck))
        laenge += len(stueck) + 1
    gewaehlt.sort()
    return "\n".join(s for _, s in gewaehlt)


# ---------- SearXNG ----------

def searxng_suchen(anfrage, anzahl, zeitraum=None, frist=None):
    ergebnisse, gesehen = [], set()
    for seite in range(1, 8):
        if len(ergebnisse) >= anzahl or (frist and time.monotonic() > frist):
            break
        parameter = {"q": anfrage, "format": "json", "pageno": seite, "language": "auto", "safesearch": 1}
        if zeitraum in ("day", "week", "month", "year"):
            parameter["time_range"] = zeitraum
        teile = urlsplit(SEARXNG_URL)
        verbindung = http.client.HTTPConnection(teile.hostname, teile.port or 80, timeout=12)
        try:
            verbindung.request("GET", "/search?" + urlencode(parameter), headers={"Accept": "application/json"})
            antwort = verbindung.getresponse()
            if antwort.status != 200:
                raise RuntimeError(f"SearXNG antwortet mit HTTP {antwort.status}")
            daten = json.loads(antwort.read())
        finally:
            verbindung.close()
        neu = 0
        for r in daten.get("results", []):
            url = r.get("url")
            if not url or url in gesehen:
                continue
            gesehen.add(url)
            ergebnisse.append({"url": url, "titel": r.get("title") or url, "schnipsel": r.get("content") or ""})
            neu += 1
        if neu == 0:
            break
    return ergebnisse[:anzahl]


# ---------- Suche gesamt ----------

def websuche(anfrage, stufe, zeitraum=None):
    seiten, treffer, budget, frist_s = STUFEN[stufe]
    beginn = time.monotonic()
    frist = beginn + frist_s
    kandidaten = searxng_suchen(anfrage, treffer, zeitraum, frist)
    if not kandidaten:
        return f"Keine Treffer für „{anfrage}“ (Aufwand {stufe})."

    gelesen = {}
    pool = ThreadPoolExecutor(max_workers=min(16, len(kandidaten)))
    auftraege = {pool.submit(seite_holen, k["url"]): i for i, k in enumerate(kandidaten)}
    try:
        for fertig in as_completed(auftraege, timeout=max(1, frist - time.monotonic())):
            i = auftraege[fertig]
            try:
                _, html, ist_text = fertig.result()
                titel, liste = absaetze(html, ist_text)
                if liste:
                    gelesen[i] = (titel, liste)
            except Exception:
                pass
            if len(gelesen) >= seiten and all(j in gelesen for j in range(min(seiten, len(kandidaten)))):
                break  # die besten Treffer sind schon gelesen
    except Exception:
        pass  # Frist abgelaufen: mit dem arbeiten, was da ist
    finally:
        pool.shutdown(wait=False, cancel_futures=True)

    nutzen = sorted(gelesen)[:seiten]
    je_seite = max(400, budget // max(1, len(nutzen)))
    zeilen = [f"Websuche „{anfrage}“ – Aufwand {stufe}/10: {len(nutzen)} von {len(kandidaten)} Treffern gelesen "
              f"({time.monotonic() - beginn:.1f} s). Zitiere Quellen mit [Nummer] und nenne die URL."]
    nummer = 0
    for i, k in enumerate(kandidaten):
        nummer += 1
        if i in nutzen:
            titel, liste = gelesen[i]
            text = auszug(liste, anfrage, je_seite)
            zeilen.append(f"\n[{nummer}] {k['titel'] or titel}\nURL: {k['url']}\n{text}")
        elif k["schnipsel"]:
            zeilen.append(f"\n[{nummer}] {k['titel']} (nicht gelesen)\nURL: {k['url']}\n{k['schnipsel'][:300]}")
    text = "\n".join(zeilen)
    grenze = int(budget * 1.25)  # Titel/URLs kommen zum Auszugsbudget hinzu, aber nie unbegrenzt
    return text if len(text) <= grenze else text[:grenze].rsplit("\n", 1)[0] + "\n[… gekürzt]"


# ---------- MCP (Streamable HTTP, nur JSON-Antworten) ----------

WERKZEUG = {
    "name": "websuche",
    "description": ("Durchsucht das Internet (SearXNG) und liest die besten Trefferseiten. "
                    "Liefert Auszüge mit nummerierten Quellen. Für aktuelle Fakten, Preise, Nachrichten, Dokumentation."),
    "inputSchema": {
        "type": "object",
        "properties": {
            "anfrage": {"type": "string", "description": "Suchanfrage, knapp und präzise."},
            "aufwand": {"type": "integer", "minimum": 1, "maximum": 10,
                        "description": ("Nur setzen, wenn der Nutzer ausdrücklich einen Aufwand oder eine Stufe nennt. "
                                        "Sonst weglassen, dann gilt seine Einstellung.")},
            "zeitraum": {"type": "string", "enum": ["day", "week", "month", "year"],
                         "description": "Optional: nur Ergebnisse aus diesem Zeitraum."},
        },
        "required": ["anfrage"],
    },
}


def rpc(nachricht, kopf_stufe):
    methode, kennung = nachricht.get("method"), nachricht.get("id")
    parameter = nachricht.get("params") or {}
    if kennung is None:
        return None  # Benachrichtigung
    if methode == "initialize":
        gewuenscht = parameter.get("protocolVersion")
        ergebnis = {"protocolVersion": gewuenscht if gewuenscht in PROTOKOLLE else PROTOKOLLE[0],
                    "capabilities": {"tools": {}},
                    "serverInfo": {"name": "blueprinthub-websuche", "version": "1.0.0"},
                    "instructions": "Werkzeug websuche: Internetsuche mit einstellbarem Aufwand 1–10."}
    elif methode == "ping":
        ergebnis = {}
    elif methode == "tools/list":
        ergebnis = {"tools": [WERKZEUG]}
    elif methode == "tools/call":
        if parameter.get("name") != "websuche":
            return {"jsonrpc": "2.0", "id": kennung, "error": {"code": -32602, "message": "Unbekanntes Werkzeug"}}
        argumente = parameter.get("arguments") or {}
        anfrage = str(argumente.get("anfrage") or "").strip()[:400]
        if not anfrage:
            ergebnis = {"content": [{"type": "text", "text": "Leere Anfrage."}], "isError": True}
        else:
            stufe = stufe_lesen(argumente.get("aufwand"), kopf_stufe)
            try:
                text = websuche(anfrage, stufe, argumente.get("zeitraum"))
                ergebnis = {"content": [{"type": "text", "text": text}]}
            except Exception as e:
                ergebnis = {"content": [{"type": "text", "text": f"Websuche fehlgeschlagen: {e}"}], "isError": True}
    else:
        return {"jsonrpc": "2.0", "id": kennung, "error": {"code": -32601, "message": f"Unbekannte Methode {methode}"}}
    return {"jsonrpc": "2.0", "id": kennung, "result": ergebnis}


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def _senden(self, status, koerper=None):
        daten = json.dumps(koerper, ensure_ascii=False).encode() if koerper is not None else b""
        self.send_response(status)
        if koerper is not None:
            self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(daten)))
        self.end_headers()
        self.wfile.write(daten)

    def do_GET(self):
        if self.path == "/gesund":
            return self._senden(200, {"ok": True})
        self._senden(405, {"error": "GET wird nicht unterstützt"})

    def do_DELETE(self):
        self._senden(405, {"error": "keine Sitzungen"})

    def do_POST(self):
        if self.path.split("?")[0] != "/mcp":
            return self._senden(404, {"error": "nicht gefunden"})
        laenge = int(self.headers.get("Content-Length") or 0)
        if laenge > 1_000_000:
            return self._senden(413, {"error": "zu groß"})
        try:
            nachricht = json.loads(self.rfile.read(laenge) or b"null")
        except json.JSONDecodeError:
            return self._senden(400, {"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": "Parse error"}})
        kopf = self.headers.get("X-Websuche-Aufwand")
        if isinstance(nachricht, list):
            antworten = [a for a in (rpc(n, kopf) for n in nachricht if isinstance(n, dict)) if a]
            return self._senden(200, antworten) if antworten else self._senden(202)
        if not isinstance(nachricht, dict):
            return self._senden(400, {"error": "ungültig"})
        antwort = rpc(nachricht, kopf)
        return self._senden(200, antwort) if antwort else self._senden(202)

    def log_message(self, fmt, *args):
        sys.stderr.write("%s %s\n" % (self.log_date_time_string(), fmt % args))


if __name__ == "__main__":
    print(f"Websuche-MCP auf Port {PORT}, SearXNG {SEARXNG_URL}", flush=True)
    ThreadingHTTPServer(("0.0.0.0", PORT), Handler).serve_forever()
