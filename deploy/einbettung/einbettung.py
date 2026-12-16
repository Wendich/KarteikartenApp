#!/usr/bin/env python3
"""Rechnet Einbettungen (Vektoren) für die semantische Suche der Website.

Eine Einbettung ist eine Liste von Zahlen, die die *Bedeutung* eines Textes beschreibt. Zwei
Texte, die dasselbe meinen, bekommen ähnliche Zahlenlisten – auch wenn kein Wort übereinstimmt.
Genau davon lebt die Suche: „Zellteilung“ findet dann auch „Mitose“.

Modell: multilingual-e5-small (118 Mio. Parameter, 384 Zahlen je Text, über 100 Sprachen), als
ONNX-Datei. Gerechnet wird mit ONNX Runtime auf der CPU – die Grafikkarte bleibt für das große
Sprachmodell frei. Gemessen auf diesem Server: etwa 25 ms je kurzem Text.

Das Modell erwartet zwei feste Vorsilben, sonst wird es spürbar schlechter:
    "query: …"    für eine Suchanfrage
    "passage: …"  für einen gespeicherten Inhalt
Deshalb sagt jede Anfrage dazu, worum es sich handelt ("art": "frage" oder "inhalt").

Betrieb als kleiner HTTP-Dienst, damit das Modell nur einmal geladen wird (das dauert rund eine
Sekunde und wäre bei jeder Suche spürbar):

    python einbettung.py --modelle <ordner> [--port 8099] [--faeden 4]

    GET  /gesund      -> {"modell": "...", "groesse": 384}
    POST /einbetten   <- {"texte": ["..."], "art": "frage"|"inhalt"}
                      -> {"vektoren": [[...]], "groesse": 384}

Selbsttest ohne Server (für deploy/einbettung/einrichten.sh):

    python einbettung.py --modelle <ordner> --selbsttest
"""
import argparse
import json
import os
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import numpy as np
import onnxruntime as ort
from tokenizers import Tokenizer

# Grenzen. Sie schützen den Dienst davor, von einer einzigen Anfrage lahmgelegt zu werden.
HOECHST_TEXTE = 64
HOECHST_ZEICHEN = 2000
HOECHST_TOKENS = 512          # Fassungsvermögen des Modells
HOECHST_ANFRAGE_BYTES = 2 * 1024 * 1024


class Einbetter:
    """Lädt Modell und Wortzerleger einmal und rechnet danach Texte zu Vektoren."""

    def __init__(self, ordner, faeden=4):
        modell = os.path.join(ordner, "model.onnx")
        zerleger = os.path.join(ordner, "tokenizer.json")
        for pfad in (modell, zerleger):
            if not os.path.isfile(pfad):
                raise SystemExit(f"Datei fehlt: {pfad} (deploy/einbettung/einrichten.sh ausführen)")

        einstellungen = ort.SessionOptions()
        einstellungen.intra_op_num_threads = faeden
        einstellungen.inter_op_num_threads = 1
        # Keine Protokollflut auf der Fehlerausgabe, nur echte Fehler.
        einstellungen.log_severity_level = 3
        self.sitzung = ort.InferenceSession(modell, einstellungen, providers=["CPUExecutionProvider"])
        self.eingaben = [e.name for e in self.sitzung.get_inputs()]

        self.zerleger = Tokenizer.from_file(zerleger)
        self.zerleger.enable_truncation(max_length=HOECHST_TOKENS)
        self.zerleger.enable_padding(pad_id=1, pad_token="<pad>")

        self.name = os.path.basename(os.path.normpath(ordner))
        # Die Größe steht in der Ausgabeform des Modells; zur Sicherheit einmal nachrechnen.
        self.groesse = int(self.rechnen(["Probe"], "inhalt").shape[1])

    def rechnen(self, texte, art):
        """Liefert ein Feld der Form (Anzahl Texte, Größe) mit Länge 1 je Zeile."""
        vorsilbe = "query: " if art == "frage" else "passage: "
        vorbereitet = [vorsilbe + (t or "")[:HOECHST_ZEICHEN] for t in texte]

        kodiert = self.zerleger.encode_batch(vorbereitet)
        ids = np.array([k.ids for k in kodiert], dtype=np.int64)
        maske = np.array([k.attention_mask for k in kodiert], dtype=np.int64)

        futter = {}
        for name in self.eingaben:
            if name == "input_ids":
                futter[name] = ids
            elif name == "attention_mask":
                futter[name] = maske
            elif name == "token_type_ids":
                # XLM-RoBERTa benutzt das Feld nicht; manche ONNX-Ausfuhren führen es trotzdem.
                futter[name] = np.zeros_like(ids)

        ausgaben = self.sitzung.run(None, futter)
        # Gesucht ist die Ausgabe je Token (Anzahl, Tokens, Größe) – nicht ein fertiger Vektor.
        zustand = next((a for a in ausgaben if getattr(a, "ndim", 0) == 3), None)
        if zustand is None:
            raise RuntimeError("Das Modell liefert keine Tokenausgabe, mit der sich mitteln ließe.")

        # Mittelwert über die echten Tokens (Auffüllzeichen zählen nicht mit) …
        gewicht = maske[:, :, None].astype(np.float32)
        summe = (zustand * gewicht).sum(axis=1)
        anzahl = np.clip(gewicht.sum(axis=1), 1e-9, None)
        mittel = summe / anzahl

        # … und auf Länge 1 bringen. Dann ist das Skalarprodukt zweier Vektoren genau ihre
        # Kosinus-Ähnlichkeit, und die Website muss nicht mehr normieren.
        laenge = np.clip(np.linalg.norm(mittel, axis=1, keepdims=True), 1e-9, None)
        return (mittel / laenge).astype(np.float32)


def dienst(einbetter, port):
    class Griff(BaseHTTPRequestHandler):
        # Kein Zugriffsprotokoll: Der Dienst läuft hinter der WebApp, das Journal reicht.
        def log_message(self, format, *args):
            pass

        def antworte(self, code, nutzlast):
            roh = json.dumps(nutzlast, ensure_ascii=False).encode("utf-8")
            self.send_response(code)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(roh)))
            self.end_headers()
            self.wfile.write(roh)

        def do_GET(self):
            if self.path.rstrip("/") == "/gesund":
                self.antworte(200, {"modell": einbetter.name, "groesse": einbetter.groesse})
            else:
                self.antworte(404, {"fehler": "Unbekannte Adresse."})

        def do_POST(self):
            if self.path.rstrip("/") != "/einbetten":
                self.antworte(404, {"fehler": "Unbekannte Adresse."})
                return
            try:
                laenge = int(self.headers.get("Content-Length") or 0)
            except ValueError:
                self.antworte(400, {"fehler": "Ungültige Länge."})
                return
            # Ohne Laenge koennen wir den Rumpf nicht lesen: http.server beherrscht keine
            # zerstueckelten Anfragen ("Transfer-Encoding: chunked"). Das ist etwas anderes
            # als eine zu grosse Anfrage und bekommt deshalb eine eigene, ehrliche Antwort -
            # sonst sucht man den Fehler jahrelang an der falschen Stelle.
            if laenge <= 0:
                self.antworte(411, {"fehler": "Es fehlt die Angabe Content-Length; "
                                              "zerstueckelte Anfragen versteht der Dienst nicht."})
                return
            if laenge > HOECHST_ANFRAGE_BYTES:
                self.antworte(413, {"fehler": "Anfrage zu groß."})
                return

            try:
                anfrage = json.loads(self.rfile.read(laenge).decode("utf-8"))
                texte = anfrage["texte"]
                art = anfrage.get("art", "inhalt")
            except (ValueError, KeyError, TypeError):
                self.antworte(400, {"fehler": "Erwartet wird {\"texte\": [...], \"art\": \"frage\"|\"inhalt\"}."})
                return

            if not isinstance(texte, list) or not all(isinstance(t, str) for t in texte):
                self.antworte(400, {"fehler": "\"texte\" muss eine Liste von Zeichenketten sein."})
                return
            if len(texte) == 0 or len(texte) > HOECHST_TEXTE:
                self.antworte(400, {"fehler": f"Zwischen 1 und {HOECHST_TEXTE} Texten je Anfrage."})
                return
            if art not in ("frage", "inhalt"):
                self.antworte(400, {"fehler": "\"art\" muss \"frage\" oder \"inhalt\" sein."})
                return

            try:
                vektoren = einbetter.rechnen(texte, art)
            except Exception as fehler:            # noqa: BLE001 – der Dienst soll weiterlaufen
                print(f"Fehler beim Rechnen: {fehler}", file=sys.stderr, flush=True)
                self.antworte(500, {"fehler": "Das Rechnen ist schiefgegangen."})
                return

            self.antworte(200, {"vektoren": vektoren.tolist(), "groesse": einbetter.groesse})

    # Nur auf dem eigenen Rechner lauschen – der Dienst hat keine eigene Anmeldung.
    server = ThreadingHTTPServer(("127.0.0.1", port), Griff)
    print(f"Einbettungsdienst bereit auf 127.0.0.1:{port} "
          f"(Modell {einbetter.name}, {einbetter.groesse} Zahlen je Text)", flush=True)
    server.serve_forever()


def selbsttest(einbetter):
    """
    Prüft, ob das Modell richtig rechnet: Eine Suchanfrage muss dem passenden Inhalt deutlich
    näher kommen als einem fremden.

    Gemessen wird mit Beispielen, wie sie auf der Website wirklich vorkommen – eine Frage gegen
    den Text einer Karte. Zwei einzelne Wörter gegeneinander (etwa „Zellteilung“ gegen „Mitose“)
    taugen dafür NICHT: Bei nackten Wörtern liegen alle Werte dieses Modells eng beieinander,
    gemessen 0,77 für das richtige und 0,80 für ein unsinniges Paar. Die Suche sortiert deshalb
    nach Rangfolge und nicht nach festen Schwellen – siehe Pages/Suche.
    """
    frage = "Wie teilt sich eine Zelle?"
    passend = "Zellteilung\nMitose"
    fremd = "Hauptstadt von Frankreich\nParis"

    f = einbetter.rechnen([frage], "frage")[0]
    inhalte = einbetter.rechnen([passend, fremd], "inhalt")
    nah = float(np.dot(f, inhalte[0]))
    weit = float(np.dot(f, inhalte[1]))

    print(f"  {nah:5.3f}  „{frage}“ ~ „{passend.splitlines()[0]} / {passend.splitlines()[1]}“  (passend)")
    print(f"  {weit:5.3f}  „{frage}“ ~ „{fremd.splitlines()[0]} / {fremd.splitlines()[1]}“  (fremd)")

    # Gemessen auf diesem Server: 0,849 gegen 0,751. Ein Abstand von 0,04 ist also reichlich
    # Sicherheitsabstand und schlägt trotzdem an, wenn Bündelung oder Vorsilben kaputtgehen.
    if nah - weit < 0.04:
        raise SystemExit("Selbsttest fehlgeschlagen: Der passende Inhalt liegt nicht deutlich näher.")
    print("  Selbsttest bestanden.")


def main():
    zerteiler = argparse.ArgumentParser(description="Einbettungsdienst für die semantische Suche")
    zerteiler.add_argument("--modelle", required=True, help="Ordner mit model.onnx und tokenizer.json")
    zerteiler.add_argument("--port", type=int, default=8099)
    zerteiler.add_argument("--faeden", type=int, default=4)
    zerteiler.add_argument("--selbsttest", action="store_true", help="einmal rechnen und beenden")
    werte = zerteiler.parse_args()

    einbetter = Einbetter(werte.modelle, werte.faeden)
    if werte.selbsttest:
        selbsttest(einbetter)
        return
    dienst(einbetter, werte.port)


if __name__ == "__main__":
    main()
