#!/usr/bin/env python3
"""Übersetzt Texte mit den Sprachpaketen von Argos Open Tech (CTranslate2 + SentencePiece).

Aufruf:
    python uebersetzen.py --von de --nach en --modelle <ordner> [--faeden 4]

Eingabe auf der Standardeingabe: ein JSON-Array von Zeichenketten.
Ausgabe auf der Standardausgabe: ein JSON-Array derselben Länge, in derselben Reihenfolge.

Warum JSON und nicht Zeile für Zeile: Eine Karteikarte darf selbst Zeilenumbrüche enthalten.
Ein Array sagt eindeutig, was zusammengehört.

Nicht jede Richtung hat ein eigenes Modell – Argos liefert nur Paare mit Englisch. Deutsch nach
Französisch läuft deshalb über Englisch (zwei Durchgänge). Das ist dasselbe Vorgehen wie bei
LibreTranslate und wird in der Ausgabe nicht verschwiegen: Die Website sagt es dem Benutzer.
"""
import argparse
import json
import os
import re
import sys

# Längere Texte werden an Satzenden zerlegt: Die Modelle sind auf Sätze trainiert und liefern
# für einen ganzen Absatz am Stück schlechtere Ergebnisse (oder brechen ihn ab).
SATZ_ENDE = re.compile(r"(?<=[.!?])\s+")
HOECHST_ZEICHEN_JE_STUECK = 400


def modelle_finden(ordner):
    """{(von, nach): (modellordner, tokenizer-datei)} aus den metadata.json der Pakete."""
    gefunden = {}
    for name in sorted(os.listdir(ordner)):
        pfad = os.path.join(ordner, name)
        beschreibung = os.path.join(pfad, "metadata.json")
        if not os.path.isfile(beschreibung):
            continue
        with open(beschreibung, "r", encoding="utf-8") as datei:
            daten = json.load(datei)
        # Die Pakete heißen nicht einheitlich (translate-de_en-1_3, aber en_es), und das
        # Tokenizer-Modell heißt mal sentencepiece.model, mal bpe.model. Deshalb beides prüfen.
        zerleger = next((os.path.join(pfad, d) for d in ("sentencepiece.model", "bpe.model")
                         if os.path.isfile(os.path.join(pfad, d))), None)
        modell = os.path.join(pfad, "model")
        if zerleger and os.path.isdir(modell):
            gefunden[(daten["from_code"], daten["to_code"])] = (modell, zerleger)
    return gefunden


def weg_finden(modelle, von, nach):
    """Liste der Schritte: ein Paar direkt, sonst über Englisch. Leer = nicht möglich."""
    if von == nach:
        return []
    if (von, nach) in modelle:
        return [(von, nach)]
    if (von, "en") in modelle and ("en", nach) in modelle:
        return [(von, "en"), ("en", nach)]
    return None


def zerlegen(text):
    """Text in übersetzbare Stücke und die Bauanleitung zum Wiederzusammensetzen."""
    stuecke = []
    for zeile in text.split("\n"):
        if not zeile.strip():
            stuecke.append(None)          # leere Zeile bleibt leer
            continue
        teile = SATZ_ENDE.split(zeile) if len(zeile) > HOECHST_ZEICHEN_JE_STUECK else [zeile]
        stuecke.append([t for t in teile if t.strip()])
    return stuecke


def zusammenfuegen(teile):
    """Wortstücke wieder zu Text machen: ▁ ist bei SentencePiece das Leerzeichen.

    Absichtlich nicht SentencePieceProcessor.decode: Bei manchen Paketen (en→fr 1.9) kennt das
    mitgelieferte Tokenizer-Modell die Stücke der Zielsprache nicht und gibt sie unverändert
    zurück – im Text stand dann „Le▁crayon“. Das Zusammenfügen von Hand ist genau das, was decode
    sonst tut, und klappt bei allen Paketen gleich.
    """
    return " ".join("".join(teile).replace("\u2581", " ").split())


def main() -> int:
    p = argparse.ArgumentParser(description="Texte übersetzen")
    p.add_argument("--von", required=True)
    p.add_argument("--nach", required=True)
    p.add_argument("--modelle", required=True)
    p.add_argument("--faeden", type=int, default=4)
    a = p.parse_args()

    texte = json.load(sys.stdin)
    if not isinstance(texte, list) or any(not isinstance(t, str) for t in texte):
        print("Erwartet wird ein JSON-Array von Zeichenketten.", file=sys.stderr)
        return 2

    modelle = modelle_finden(a.modelle)
    weg = weg_finden(modelle, a.von, a.nach)
    if weg is None:
        print(f"Keine Übersetzung von {a.von} nach {a.nach} eingerichtet.", file=sys.stderr)
        return 3
    if not weg:
        json.dump(texte, sys.stdout, ensure_ascii=False)
        return 0

    import ctranslate2
    import sentencepiece

    # Alle Stücke aller Texte in einem Rutsch: CTranslate2 ist mit einem großen Stapel deutlich
    # schneller als mit vielen kleinen Aufrufen (gemessen rund 30 ms je kurzem Text).
    aufbau = [zerlegen(t) for t in texte]
    flach = [stueck for text in aufbau for zeile in text if zeile for stueck in zeile]

    for schritt, (von, nach) in enumerate(weg):
        if not flach:
            break
        modellordner, zerlegerdatei = modelle[(von, nach)]
        zerleger = sentencepiece.SentencePieceProcessor(model_file=zerlegerdatei)
        uebersetzer = ctranslate2.Translator(
            modellordner, device="cpu", inter_threads=1,
            intra_threads=max(1, a.faeden), compute_type="int8")
        ergebnis = uebersetzer.translate_batch(
            [zerleger.encode(s, out_type=str) for s in flach], beam_size=4)
        flach = [zusammenfuegen(e.hypotheses[0]) for e in ergebnis]
        del uebersetzer      # Zwischenschritt über Englisch: Speicher gleich wieder freigeben

    # Wieder zusammensetzen – gleiche Zeilen, gleiche Reihenfolge wie in der Eingabe.
    raus = []
    lauf = 0
    for text in aufbau:
        zeilen = []
        for zeile in text:
            if zeile is None:
                zeilen.append("")
                continue
            zeilen.append(" ".join(flach[lauf:lauf + len(zeile)]))
            lauf += len(zeile)
        raus.append("\n".join(zeilen))
    json.dump(raus, sys.stdout, ensure_ascii=False)
    return 0


if __name__ == "__main__":
    sys.exit(main())
